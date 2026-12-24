# Pathflow IPC

For plugin developers who want to load and play paths from their own plugin.

Call everything on the framework thread and in the usual Dalamud way, for example:

```csharp
var play = pluginInterface.GetIpcSubscriber<bool, int>("Pathflow.Play");
var result = play.InvokeFunc(true);
```

| Name | Signature | What it does |
| --- | --- | --- |
| `Pathflow.ApiVersion` | `() -> (int breaking, int feature)` | Currently `(1, 1)` |
| `Pathflow.GetSavedPaths` | `() -> string[]` | Names of saved paths |
| `Pathflow.LoadSaved` | `(string name, bool atCharacter) -> int` | Loads a saved path |
| `Pathflow.LoadJson` | `(string json, bool atCharacter) -> int` | Loads a path from file contents |
| `Pathflow.GetPathJson` | `() -> string` | The current path, or an empty string |
| `Pathflow.GetCameras` | `() -> string[]` | Names of the cameras in the current path (since 1.1) |
| `Pathflow.Play` | `(bool lookThrough) -> int` | Plays the selected camera; `true` also moves the game camera |
| `Pathflow.PlayCamera` | `(int index, bool lookThrough) -> int` | Selects a camera and plays it (since 1.1) |
| `Pathflow.PlayShots` | `(bool lookThrough) -> int` | Plays the shot list (since 1.1) |
| `Pathflow.Pause` | `() -> int` | Pauses, keeping the camera where it is |
| `Pathflow.Stop` | `() -> int` | Stops and releases the camera |
| `Pathflow.Seek` | `(float seconds) -> int` | Jumps to a time |
| `Pathflow.GetState` | `() -> (bool hasPath, bool playing, bool lookingThrough, float time, float duration)` | Current state |

With `atCharacter`, the path is placed around the GPose target, or the player if there isn't one.

Events: `Pathflow.Initialized` and `Pathflow.Disposing` (no arguments), and `Pathflow.PlaybackChanged` (`bool playing`).

Results: `0` success, `1` not in GPose, `2` no path, `3` invalid data, `4` not found, `5` not on the framework thread,
`6` failed (see the log). From another thread, `GetPathJson` returns an empty string and `GetState` returns defaults.
