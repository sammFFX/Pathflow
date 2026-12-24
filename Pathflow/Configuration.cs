using System;
using Dalamud.Configuration;
using Pathflow.Core;

namespace Pathflow;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    /// <summary>Starts and stops playback.</summary>
    public Hotkey PlayHotkey { get; set; }

    /// <summary>Leaves the user's own camera alone when they press Play, so they can watch the path from outside.</summary>
    public bool KeepOwnCamera { get; set; }
}
