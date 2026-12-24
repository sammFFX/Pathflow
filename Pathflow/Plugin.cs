using System;
using Dalamud.Game.Command;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace Pathflow;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/pathflow";

    private readonly IDalamudPluginInterface pluginInterface;
    private readonly ICommandManager commands;
    private readonly IFramework framework;
    private readonly IClientState clientState;
    private readonly IPluginLog log;

    private readonly CameraDriver driver;
    private readonly PathEditor editor;
    private readonly HotkeyService hotkeys;
    private readonly PathStore store;
    private readonly PathflowIpc ipc;
    private readonly EditorWindow window;
    private readonly WorldOverlay overlay;

    private bool overridden;
    private string? error;

    public Plugin(IDalamudPluginInterface pluginInterface, ICommandManager commands, IFramework framework,
        IClientState clientState, ITargetManager targets, IObjectTable objects, IKeyState keys, IGameInteropProvider interop, IPluginLog log)
    {
        this.pluginInterface = pluginInterface;
        this.commands = commands;
        this.framework = framework;
        this.clientState = clientState;
        this.log = log;
        var configuration = pluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        void Save() => pluginInterface.SavePluginConfig(configuration);

        Ui.Initialize(() => pluginInterface.UiBuilder.IconFontHandle.Push());
        editor = new PathEditor(configuration);
        hotkeys = new HotkeyService(keys, configuration, Save);
        driver = new CameraDriver(interop, log);
        store = new PathStore(editor, pluginInterface.GetPluginConfigDirectory(), clientState, targets, objects, log);
        window = new EditorWindow(editor, store, new SavedPathsPanel(editor, store, log), new ShotsPanel(editor),
            new SettingsPanel(configuration, hotkeys, Save));
        overlay = new WorldOverlay(editor);

        commands.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open the path editor. \"/pathflow play\" plays the selected camera, \"/pathflow shots\" plays the shot list, \"/pathflow stop\" stops.",
        });
        framework.Update += OnUpdate;
        pluginInterface.UiBuilder.Draw += Draw;
        pluginInterface.UiBuilder.OpenMainUi += window.Toggle;
        pluginInterface.UiBuilder.OpenConfigUi += window.OpenSettings;
        pluginInterface.UiBuilder.DisableGposeUiHide = true;
        ipc = new PathflowIpc(pluginInterface, framework, clientState, log, editor, store);
    }

    public void Dispose()
    {
        pluginInterface.UiBuilder.Draw -= Draw;
        pluginInterface.UiBuilder.OpenMainUi -= window.Toggle;
        pluginInterface.UiBuilder.OpenConfigUi -= window.OpenSettings;
        framework.Update -= OnUpdate;
        commands.RemoveHandler(Command);
        ipc.Dispose();
        store.Autosave();
        driver.Dispose();
    }

    private void OnCommand(string command, string arguments)
    {
        switch (arguments.Trim().ToLowerInvariant())
        {
            case "play":
                PlayThrough(PlayMode.Camera);
                break;
            case "shots":
                PlayThrough(PlayMode.Shots);
                break;
            case "stop":
                editor.Stop();
                break;
            default:
                window.Toggle();
                break;
        }
    }

    private void PlayThrough(PlayMode mode)
    {
        if (!clientState.IsGPosing || editor.DurationOf(mode) <= 0)
            return;
        editor.Play(mode);
        editor.Riding = true;
    }

    private void OnUpdate(IFramework _)
    {
        try
        {
            if (hotkeys.Update() && clientState.IsGPosing)
                editor.Toggle();
        }
        catch (Exception exception)
        {
            log.Error(exception, "Hotkey failed");
        }

        UpdateCamera();

        try
        {
            store.Update();
            ipc.Update();
        }
        catch (Exception exception)
        {
            log.Error(exception, "Update failed");
        }
    }

    private void UpdateCamera()
    {
        try
        {
            if (!clientState.IsGPosing)
                editor.Stop();

            editor.Playback.Advance((float)framework.UpdateDelta.TotalSeconds, editor.Duration);

            // The controls are hidden when there is nothing to play, so never hold the camera then.
            if (editor.Duration <= 0)
                editor.Riding = false;

            if (!editor.Riding || editor.Live() is not { } live)
            {
                ReleaseCamera();
                return;
            }

            overridden = driver.IsOverridden();
            if (driver.TrySetPose(live.Pose))
            {
                error = null;
                return;
            }

            error = "There is no active camera to drive.";
            editor.Stop();
        }
        catch (Exception exception)
        {
            log.Error(exception, "Camera playback failed");
            error = "Playback failed. See /xllog for details.";
            editor.Stop();
            ReleaseCamera();
        }
    }

    private void ReleaseCamera()
    {
        overridden = false;
        if (driver.IsActive)
            driver.Release();
    }

    private void Draw()
    {
        // The overlay belongs to the editor, and would only get in the way when looking through the path camera.
        if (window.IsOpen && clientState.IsGPosing && editor is { ShowOverlay: true, Riding: false })
            overlay.Draw();
        if (window.IsOpen)
            window.Draw(clientState.IsGPosing, overridden, error);
    }
}
