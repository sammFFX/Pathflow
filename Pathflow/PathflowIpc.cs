using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using Pathflow.Core;

namespace Pathflow;

/// <summary>Results returned over IPC. The numbers are part of the public API, so never reuse one.</summary>
public enum IpcResult
{
    Success = 0,
    NotInGPose = 1,
    NoPath = 2,
    InvalidData = 3,
    NotFound = 4,
    WrongThread = 5,
    Failed = 6,
}

/// <summary>Lets other plugins load and play paths. Documented in docs/IPC.md.</summary>
public sealed class PathflowIpc : IDisposable
{
    private const string Prefix = "Pathflow.";
    private const int BreakingVersion = 1;
    private const int FeatureVersion = 1;

    private readonly IFramework framework;
    private readonly IClientState clientState;
    private readonly IPluginLog log;
    private readonly PathEditor editor;
    private readonly PathStore store;
    private readonly List<Action> unregister = [];
    private readonly ICallGateProvider<bool, object> playbackChanged;
    private readonly ICallGateProvider<object> initialized;
    private readonly ICallGateProvider<object> disposing;
    private bool wasPlaying;

    public PathflowIpc(IDalamudPluginInterface pluginInterface, IFramework framework, IClientState clientState,
        IPluginLog log, PathEditor editor, PathStore store)
    {
        this.framework = framework;
        this.clientState = clientState;
        this.log = log;
        this.editor = editor;
        this.store = store;

        void Func0<T>(string name, Func<T> body)
        {
            var gate = pluginInterface.GetIpcProvider<T>(Prefix + name);
            gate.RegisterFunc(body);
            unregister.Add(gate.UnregisterFunc);
        }

        void Func1<T>(string name, Func<T, int> body)
        {
            var gate = pluginInterface.GetIpcProvider<T, int>(Prefix + name);
            gate.RegisterFunc(body);
            unregister.Add(gate.UnregisterFunc);
        }

        void Func2<T1, T2>(string name, Func<T1, T2, int> body)
        {
            var gate = pluginInterface.GetIpcProvider<T1, T2, int>(Prefix + name);
            gate.RegisterFunc(body);
            unregister.Add(gate.UnregisterFunc);
        }

        Func0("ApiVersion", () => (BreakingVersion, FeatureVersion));
        Func0("GetSavedPaths", () => store.Library.List().ToArray());
        Func0("GetPathJson", () => OnFrameworkThread ? store.ToJson() ?? string.Empty : string.Empty);
        Func0("GetState", GetState);
        Func2<string, bool>("LoadSaved", LoadSaved);
        Func2<string, bool>("LoadJson", (json, atCharacter) => Run(() => store.LoadJson(json, atCharacter)));
        Func0("GetCameras", () => OnFrameworkThread ? editor.Project.Cameras.Select(c => c.Name).ToArray() : []);
        Func1<bool>("Play", lookThrough => Play(PlayMode.Camera, lookThrough));
        Func1<bool>("PlayShots", lookThrough => Play(PlayMode.Shots, lookThrough));
        Func2<int, bool>("PlayCamera", PlayCamera);
        Func0("Pause", () => Run(editor.Playback.Pause));
        Func0("Stop", () => Run(editor.Stop));
        Func1<float>("Seek", Seek);

        playbackChanged = pluginInterface.GetIpcProvider<bool, object>(Prefix + "PlaybackChanged");
        initialized = pluginInterface.GetIpcProvider<object>(Prefix + "Initialized");
        disposing = pluginInterface.GetIpcProvider<object>(Prefix + "Disposing");
        initialized.SendMessage();
    }

    private bool OnFrameworkThread => framework.IsInFrameworkUpdateThread;

    /// <summary>Tells subscribers when playback starts or stops. Call once a frame.</summary>
    public void Update()
    {
        if (editor.Playback.Playing == wasPlaying)
            return;
        wasPlaying = editor.Playback.Playing;
        playbackChanged.SendMessage(wasPlaying);
    }

    public void Dispose()
    {
        disposing.SendMessage();
        foreach (var action in unregister)
            action();
    }

    private (bool HasPath, bool Playing, bool LookingThrough, float Time, float Duration) GetState()
        => !OnFrameworkThread ? default
            : (editor.Project.HasContent, editor.Playback.Playing, editor.Riding, editor.Playback.Time, editor.Duration);

    private int LoadSaved(string name, bool atCharacter)
        => OnFrameworkThread && !store.Library.Exists(name ?? string.Empty) ? (int)IpcResult.NotFound
            : Run(() => store.LoadSaved(name!, atCharacter));

    private int PlayCamera(int index, bool lookThrough)
    {
        if (!OnFrameworkThread)
            return (int)IpcResult.WrongThread;
        if (index < 0 || index >= editor.Project.Cameras.Count)
            return (int)IpcResult.NotFound;
        editor.SelectCamera(editor.Project.Cameras[index]);
        return Play(PlayMode.Camera, lookThrough);
    }

    private int Play(PlayMode mode, bool lookThrough)
    {
        if (OnFrameworkThread && !clientState.IsGPosing)
            return (int)IpcResult.NotInGPose;
        if (OnFrameworkThread && editor.DurationOf(mode) <= 0)
            return (int)IpcResult.NoPath;

        return Run(() =>
        {
            editor.Riding = lookThrough;
            editor.Play(mode);
        });
    }

    private int Seek(float seconds)
    {
        if (!float.IsFinite(seconds))
            return (int)IpcResult.InvalidData;
        if (OnFrameworkThread && editor.Duration <= 0)
            return (int)IpcResult.NoPath;
        return Run(() => editor.Playback.Time = Math.Clamp(seconds, 0f, editor.Duration));
    }

    /// <summary>Callers get a result code, never one of our exceptions.</summary>
    private int Run(Action action)
    {
        if (!OnFrameworkThread)
            return (int)IpcResult.WrongThread;

        try
        {
            action();
            return (int)IpcResult.Success;
        }
        catch (PathDataException exception)
        {
            log.Warning("IPC request refused: {Reason}", exception.Message);
            return (int)IpcResult.InvalidData;
        }
        catch (Exception exception)
        {
            log.Error(exception, "IPC request failed");
            return (int)IpcResult.Failed;
        }
    }
}
