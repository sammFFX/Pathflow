using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using Pathflow.Core;

namespace Pathflow;

/// <summary>Watches for the play hotkey, and lets the user choose it by pressing it. Framework thread only.</summary>
public sealed class HotkeyService(IKeyState keys, Configuration configuration, Action save)
{
    private static readonly HashSet<VirtualKey> NotAllowed =
    [
        VirtualKey.NO_KEY, VirtualKey.LBUTTON, VirtualKey.RBUTTON, VirtualKey.MBUTTON, VirtualKey.XBUTTON1, VirtualKey.XBUTTON2,
        VirtualKey.CONTROL, VirtualKey.LCONTROL, VirtualKey.RCONTROL, VirtualKey.SHIFT, VirtualKey.LSHIFT, VirtualKey.RSHIFT,
        VirtualKey.MENU, VirtualKey.LMENU, VirtualKey.RMENU, VirtualKey.LWIN, VirtualKey.RWIN,
    ];

    private readonly VirtualKey[] choices = keys.GetValidVirtualKeys().Where(k => !NotAllowed.Contains(k)).ToArray();
    private readonly HotkeyWatcher watcher = new();

    private int framesUnseen;

    /// <summary>True while waiting for the user to press the key they want.</summary>
    public bool Choosing { get; private set; }

    public void StartChoosing()
    {
        Choosing = true;
        framesUnseen = 0;
    }

    /// <summary>
    /// Call whenever the "press a key" prompt is drawn. Once it is out of sight, choosing is cancelled, so a key pressed
    /// for something else is never taken as the hotkey.
    /// </summary>
    public void PromptSeen() => framesUnseen = 0;

    public static string Describe(Hotkey hotkey) => !hotkey.IsSet ? "Not set"
        : (hotkey.Ctrl ? "Ctrl + " : "") + (hotkey.Shift ? "Shift + " : "") + (hotkey.Alt ? "Alt + " : "")
            + ((VirtualKey)hotkey.Key).GetFancyName();

    public void Set(Hotkey hotkey)
    {
        configuration.PlayHotkey = hotkey;
        Choosing = false;
        watcher.Reset();
        save();
    }

    /// <summary>Call once a frame. Returns true when the hotkey is pressed.</summary>
    public bool Update()
    {
        var (ctrl, shift, alt) = (keys[VirtualKey.CONTROL], keys[VirtualKey.SHIFT], keys[VirtualKey.MENU]);
        if (Choosing && ++framesUnseen > 5)
            Choosing = false;
        if (Choosing)
        {
            Choose(ctrl, shift, alt);
            return false;
        }

        var hotkey = configuration.PlayHotkey;
        var down = hotkey.IsSet && keys.IsVirtualKeyValid(hotkey.Key) && keys[(VirtualKey)hotkey.Key];
        return watcher.Update(hotkey, down, ctrl, shift, alt, IsTyping());
    }

    private void Choose(bool ctrl, bool shift, bool alt)
    {
        var pressed = choices.FirstOrDefault(k => keys[k]);
        if (pressed == VirtualKey.ESCAPE)
            Choosing = false;
        else if (pressed != VirtualKey.NO_KEY)
            Set(new((int)pressed, ctrl, shift, alt));
    }

    private static unsafe bool IsTyping()
    {
        var module = RaptureAtkModule.Instance();
        return ImGui.GetIO().WantTextInput || (module != null && module->AtkModule.IsTextInputActive());
    }
}
