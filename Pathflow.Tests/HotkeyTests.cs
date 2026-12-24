using Pathflow.Core;
using Xunit;

namespace Pathflow.Tests;

public class HotkeyTests
{
    private static readonly Hotkey CtrlP = new(0x50, Ctrl: true);

    private static HotkeyWatcher Ready()
    {
        var watcher = new HotkeyWatcher();
        watcher.Update(CtrlP, false, false, false, false, false);
        return watcher;
    }

    [Fact]
    public void Holding_the_key_counts_once_until_it_is_let_go()
    {
        var watcher = Ready();
        Assert.True(watcher.Update(CtrlP, true, true, false, false, false));
        Assert.False(watcher.Update(CtrlP, true, true, false, false, false));
        Assert.False(watcher.Update(CtrlP, false, true, false, false, false));
        Assert.True(watcher.Update(CtrlP, true, true, false, false, false));
    }

    [Fact]
    public void Modifiers_must_match_when_the_key_goes_down()
    {
        Assert.False(Ready().Update(CtrlP, true, true, true, false, false)); // extra Shift

        var watcher = Ready();
        Assert.False(watcher.Update(CtrlP, true, false, false, false, false));
        Assert.False(watcher.Update(CtrlP, true, true, false, false, false)); // Ctrl added too late
    }

    [Fact]
    public void Typing_never_triggers_it_even_if_typing_ends_with_the_key_held()
    {
        var watcher = Ready();
        Assert.False(watcher.Update(CtrlP, true, true, false, false, blocked: true));
        Assert.False(watcher.Update(CtrlP, true, true, false, false, blocked: false));
    }

    [Fact]
    public void A_newly_chosen_key_must_be_let_go_first()
    {
        var watcher = new HotkeyWatcher();
        Assert.False(watcher.Update(CtrlP, true, true, false, false, false));
        watcher.Update(CtrlP, false, false, false, false, false);
        Assert.True(watcher.Update(CtrlP, true, true, false, false, false));
    }

    [Fact]
    public void No_key_set_does_nothing() => Assert.False(Ready().Update(default, true, false, false, false, false));
}
