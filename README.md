<img src="images/icon.png" alt="Pathflow icon" width="128">

# Pathflow

Make smooth, moving camera shots in Final Fantasy XIV's Group Pose (GPose). Drop a few points, and your camera glides
between them.

<img src="images/flow.png" alt="A Pathflow path in a house: numbered points joined by a curved blue line" width="800">

Each numbered dot is a point you dropped, and the blue line is the route your camera takes through them. The small white
frames show which way it faces at each point. Click a dot to select it, then drag the arrows to move it. Its green dots
bend the curve.

> This is a vibe coded project I built with Claude for myself. If you want to use it, please feel free, but do so knowing
> that AI has limitations.

## See it in action

**One smooth move through a whole room**

<img src="images/full.webp" alt="The camera gliding through a house along a Pathflow path, up to a character and back" width="800">

**A second camera, played from the Shots tab**

<img src="images/second_cam.webp" alt="A second Pathflow camera moving in an arc around a seated character" width="800">

## Circle around a character

To keep someone in the middle of the shot, pick **Orbit a character** at the top of the Edit tab instead of dropping
points. Target them, click **Orbit my target**, then set the radius. You can go all the way round or only part of it.

## Before you start

You need to start the game with [XIVLauncher](https://goatcorp.github.io/), which is what makes plugins work. If you
already use plugins, you're ready.

You don't need Brio, but Pathflow works alongside it.

## Install

You only need to do this once.

**1. Copy this link:**

```
https://raw.githubusercontent.com/sammFFX/Pathflow/main/repo.json
```

**2. Add it to your plugin settings**

- In game, type `/xlsettings` in chat and press Enter.
- Open the **Experimental** tab.
- Scroll down to **Custom Plugin Repositories**.
- Paste the link into the empty box and click the **+** button next to it.
- Click the **save** button at the bottom of the window.

**3. Install Pathflow**

- Type `/xlplugins` in chat and press Enter.
- Search for **Pathflow**.
- Click it, then click **Install**.

**4. Open it**

- Type `/gpose` to enter Group Pose.
- Type `/pathflow`. The window that opens walks you through your first shot.

## Updating

New versions show up in `/xlplugins`, the same as your other plugins.

## Something not working?

- **Pathflow isn't in the list:** check that you copied the whole link, clicked **+** and saved. Then close and reopen
  `/xlplugins`.
- **It says to enter GPose:** Pathflow only works in Group Pose. Type `/gpose` first.
- **The camera won't follow the path:** if you use Brio, select its default camera and stop any cutscene.

Still stuck? [Open an issue](https://github.com/sammFFX/Pathflow/issues) and say what you tried.

Only install Pathflow using the link on this page. Copies from anywhere else may not be safe.
