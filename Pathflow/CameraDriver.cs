using System;
using System.Numerics;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using Pathflow.Core;
using SceneCamera = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Camera;

namespace Pathflow;

/// <summary>
/// Overrides the active camera while a pose is set.
/// <para>
/// Scene.Camera.UpdateRender builds the view matrix from the scene camera's fields and loads it, with the
/// field of view, into the render camera. We swap in our placement for the length of that call and put the
/// game's back straight after.
/// </para>
/// <para>
/// Field of view is different: the game reads it again later in the frame, so ours has to stay in place and
/// is put back in <see cref="Release"/>.
/// </para>
/// </summary>
public sealed unsafe class CameraDriver : IDisposable
{
    // Not named in FFXIVClientStructs; found by disassembling UpdateRender (checked December 2026).
    private const uint LookAtFlag = 1;    // view comes from Position/LookAt/Up rather than Rotation
    private const int RollOffsetA = 0xE8; // UpdateRender adds these two together as extra roll
    private const int RollOffsetB = 0xEC;

    private delegate void UpdateRenderDelegate(SceneCamera* camera);

    private readonly IGameInteropProvider interop;
    private readonly IPluginLog log;
    private Hook<UpdateRenderDelegate>? hook;

    // Immutable, so the hook always sees a complete pose whichever thread it runs on.
    private volatile CameraPose? pose;
    private volatile CameraPose? lastApplied;

    // The game's own field of view, kept while ours is in place.
    private SceneCamera* fovCamera;
    private (float FoV, float FoV2) gameFov;
    private float writtenFov;

    public CameraDriver(IGameInteropProvider interop, IPluginLog log)
    {
        this.interop = interop;
        this.log = log;
    }

    public bool IsActive => pose != null;

    /// <summary>Sets the pose to use from the next camera update. Call on the framework thread.</summary>
    public bool TrySetPose(CameraPose next)
    {
        if (!EnsureHook())
            return false;

        if (pose == null)
            lastApplied = null;

        pose = next;
        if (!hook!.IsEnabled)
            hook.Enable();
        return true;
    }

    /// <summary>Hands the camera back to the game. Call on the framework thread.</summary>
    public void Release()
    {
        pose = null;
        lastApplied = null;
        if (hook is { IsEnabled: true })
            hook.Disable();

        // Only if it is still the live camera and still holds our value; otherwise the game has moved on.
        if (fovCamera != null && fovCamera == ActiveSceneCamera() && fovCamera->RenderCamera != null
            && fovCamera->RenderCamera->FoV == writtenFov)
            (fovCamera->RenderCamera->FoV, fovCamera->RenderCamera->FoV_2) = gameFov;
        fovCamera = null;
    }

    /// <summary>
    /// True if the camera did not end up where we last put it, meaning something else (such as a Brio free
    /// camera) wrote to it as well. Call on the framework thread, before setting the next pose.
    /// </summary>
    public bool IsOverridden()
    {
        var applied = lastApplied;
        var camera = ActiveSceneCamera();
        return applied != null && camera != null && !applied.Matches(camera->ViewMatrix);
    }

    /// <summary>Reads what the camera is showing now, whoever put it there.</summary>
    public static CameraPose? ReadPose()
    {
        var camera = ActiveSceneCamera();
        if (camera == null || camera->RenderCamera == null)
            return null;

        // Taken from the projection, not the FoV field, so it includes any zoom.
        return CameraPose.FromViewMatrix(camera->ViewMatrix, ScreenProjector.FovOf(camera->RenderCamera->ProjectionMatrix));
    }

    public static ScreenProjector? ReadProjector(Vector2 origin, Vector2 size)
    {
        var camera = ActiveSceneCamera();
        return camera == null || camera->RenderCamera == null ? null
            : new ScreenProjector(camera->ViewMatrix, camera->RenderCamera->ProjectionMatrix, origin, size);
    }

    public void Dispose()
    {
        Release();
        hook?.Dispose();
        hook = null;
    }

    private static SceneCamera* ActiveSceneCamera()
    {
        var manager = CameraManager.Instance();
        if (manager == null)
            return null;

        var camera = manager->GetActiveCamera();
        return camera == null ? null : &camera->SceneCamera;
    }

    private bool EnsureHook()
    {
        if (hook != null)
            return true;

        var camera = ActiveSceneCamera();
        if (camera == null)
            return false;

        var address = (nint)camera->VirtualTable->UpdateRender;
        hook = interop.HookFromAddress<UpdateRenderDelegate>(address, UpdateRenderDetour);
        log.Information("Hooked Scene.Camera.UpdateRender at 0x{Address:X}", address);
        return true;
    }

    private void UpdateRenderDetour(SceneCamera* camera)
    {
        var current = pose;
        if (current == null || camera != ActiveSceneCamera() || camera->RenderCamera == null)
        {
            hook!.Original(camera);
            return;
        }

        var render = camera->RenderCamera;
        ref var rollA = ref *(float*)((byte*)camera + RollOffsetA);
        ref var rollB = ref *(float*)((byte*)camera + RollOffsetB);

        var saved = (Position: camera->Position, LookAtVector: camera->LookAtVector, Up: camera->Vector_1, Flags: camera->Flags, rollA, rollB);

        // Anything other than our own value came from the game, so that is what to put back later.
        if (fovCamera != camera || render->FoV != writtenFov)
            gameFov = (render->FoV, render->FoV_2);
        fovCamera = camera;
        writtenFov = current.Fov;

        try
        {
            camera->Position = current.Position;
            camera->LookAtVector = current.Position + current.Forward;
            camera->Vector_1 = current.Up;
            camera->Flags |= LookAtFlag;
            rollA = rollB = 0;
            render->FoV = render->FoV_2 = current.Fov;

            hook!.Original(camera);
        }
        finally
        {
            camera->Position = saved.Position;
            camera->LookAtVector = saved.LookAtVector;
            camera->Vector_1 = saved.Up;
            camera->Flags = saved.Flags;
            rollA = saved.rollA;
            rollB = saved.rollB;
        }

        lastApplied = current;
    }
}
