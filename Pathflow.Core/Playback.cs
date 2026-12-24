using System;

namespace Pathflow.Core;

public sealed class Playback
{
    public float Time { get; set; }
    public bool Playing { get; private set; }
    public bool Loop { get; set; }

    /// <summary>Starts playing, from the beginning if it had already reached the end.</summary>
    public void Play(float duration)
    {
        if (Time >= duration)
            Time = 0;
        Playing = true;
    }

    public void Pause() => Playing = false;

    public void Stop()
    {
        Playing = false;
        Time = 0;
    }

    /// <summary>Moves on by a frame. Also keeps the time in range after an edit shortens the path.</summary>
    public void Advance(float seconds, float duration)
    {
        if (Playing)
            Time += seconds;

        if (Time < duration)
            return;

        if (Playing && Loop && duration > 0)
        {
            Time %= duration;
            return;
        }

        Time = duration;
        Playing = false;
    }
}
