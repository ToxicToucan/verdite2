# CRT 240p

A mod for playing on a 15 kHz CRT at 240 lines. Made for Verdite2 v0.8.0 on Windows.

- In exclusive fullscreen on a 240-line desktop, switches the CRT to its 320x240 60 Hz mode, so one game pixel is one screen pixel. The desktop mode comes back when the game closes. It only uses a mode the driver already lists.
- On a screen of 300 lines or fewer, gives the F1 menu a small one-bit font and narrows the Settings list so the windows fit, with a horizontal scroll bar for what does not.
- On any screen, F1 pauses the world and frees the mouse.
- On any screen, a Blur menu in the F1 bar softens the picture along the lines only, like a composite (NTSC) signal: Off, Light, Medium, Strong, or two sliders for blur and colour bleed. It starts on Light.

The mode switch only runs on the monitor named by `CrtMonitorId` in `Crt240.cs` (`VMMC74E`). Change that for another CRT.

To install, copy this folder into `data/mods` and turn it on under Mods > Manage Mods. The released v0.8.0 may also need `mods/textureslotfix` if the game world is black; a build of this branch does not.
