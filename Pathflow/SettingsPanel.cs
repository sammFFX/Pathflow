using System;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace Pathflow;

/// <summary>The "Settings" tab.</summary>
public sealed class SettingsPanel(Configuration configuration, HotkeyService hotkeys, Action save)
{
    public void Draw()
    {
        DrawHotkey();
        using (Ui.Card("When you press Play"))
        {
            var look = !configuration.KeepOwnCamera;
            if (Ui.Toggle("See through the path camera", ref look))
            {
                configuration.KeepOwnCamera = !look;
                save();
            }
            Ui.Note("Turn this off to stay on your own camera and watch the path from outside.");
        }
    }

    private void DrawHotkey()
    {
        using var card = Ui.Card("Play and stop hotkey");
        if (hotkeys.Choosing)
        {
            hotkeys.PromptSeen();
            ImGui.TextColored(Ui.Accent, "Press the key you want, or Esc to cancel.");
            Ui.Note("You can hold Ctrl, Shift or Alt with it.");
            return;
        }

        var isSet = configuration.PlayHotkey.IsSet;
        if (Ui.Button(isSet ? HotkeyService.Describe(configuration.PlayHotkey) : "Choose a key", FontAwesomeIcon.Keyboard,
            isSet ? ButtonKind.Normal : ButtonKind.Primary, id: "choose", tip: isSet ? "Click to change it." : null))
            hotkeys.StartChoosing();
        if (isSet)
        {
            ImGui.SameLine();
            if (Ui.Button("Remove", kind: ButtonKind.Quiet))
                hotkeys.Set(default);
        }

        Ui.Note("Works in GPose, even with this window closed. Press it to play, and again to go back to your own camera. "
            + "It plays whichever you used last: your camera's path or your shots.");
        Ui.Note("Pick a key you don't use in game, because the game will still react to it too.");
    }
}
