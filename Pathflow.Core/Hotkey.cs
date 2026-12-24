namespace Pathflow.Core;

/// <summary>A key with the modifiers that must be held. The key is a Windows virtual key code.</summary>
public readonly record struct Hotkey(int Key, bool Ctrl = false, bool Shift = false, bool Alt = false)
{
    public bool IsSet => Key != 0;
}

/// <summary>Turns a key being held down into a single press.</summary>
public sealed class HotkeyWatcher
{
    // Starts as if held, so a key already down (such as the one just chosen) has to be let go first.
    private bool wasDown = true;

    public void Reset() => wasDown = true;

    /// <summary>
    /// Call every frame, even while <paramref name="blocked"/> (such as when typing). Returns true on the frame the key
    /// goes down with exactly the right modifiers.
    /// </summary>
    public bool Update(Hotkey hotkey, bool keyDown, bool ctrl, bool shift, bool alt, bool blocked)
    {
        var pressed = keyDown && !wasDown;
        wasDown = keyDown;
        return pressed && !blocked && hotkey.IsSet && (ctrl, shift, alt) == (hotkey.Ctrl, hotkey.Shift, hotkey.Alt);
    }
}
