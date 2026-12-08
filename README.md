# TrueFrame

TrueFrame is a SteamVR overlay for looking at your VRChat photos without leaving VR.

Photos viewed inside a VRChat world are tinted by the world's lighting and post-processing, so it is hard
to judge how a shot really turned out. Checking on the desktop means taking the headset off. TrueFrame
draws your photos on SteamVR overlays, which SteamVR composites on top of the game, so you see each
picture with its true colors.

## Requirements

- Windows 10/11 (x64)
- SteamVR
- [.NET 10 SDK](https://dotnet.microsoft.com/download) to build, or the .NET 10 runtime to run a build
  somebody else made. A package (`build package`, see below) needs neither: unpack it, start SteamVR
  and continue with step 3 of "Getting started", in the unpacked folder instead of `publish`

## Getting started

1. Build TrueFrame. This fills the `publish` folder:

   ```powershell
   .\build.cmd
   ```

2. Start SteamVR.
3. Run `publish\register.cmd` once. From then on SteamVR starts TrueFrame together with itself.
   Run it again after moving the folder. `publish\unregister.cmd` undoes it.
4. To use it right away without restarting SteamVR, start `publish\TrueFrame.exe`.

TrueFrame has no desktop window and exits when SteamVR closes. Started without SteamVR, it waits up to
ten minutes for SteamVR and then exits; it never launches SteamVR itself.

## Using it in VR

**Showing the gallery.** The gallery is hidden when TrueFrame starts. Turn your left wrist over and
look at it, as if looking at the inside of your wrist: a soft light appears on it. Bring the right
controller to the light (it swells and the controller buzzes) and pull the trigger. The gallery
appears in front of you; the same gesture hides it again.

**Pointing.** Point a controller at the gallery: a short beam leaves the controller and a dot shows
where it points. Pull the trigger to click and tilt the thumbstick of that hand up or down to scroll.
This is TrueFrame's own pointer, not the laser of SteamVR, which makes VRChat mark you as away (AFK)
while it is out. A trigger pulled on a panel and a thumbstick tilted on one go to TrueFrame only,
from the moment they start to move until they are let go: the game does not see the click, and the
thumbstick does not move you. A hand that merely points, and everything else on the controllers,
keeps reaching the game. The same holds for the trigger of the right hand on the wrist light.

The trigger and the thumbstick are bound for Touch, Index, Vive, Vive Cosmos, HP Reverb G2 and
Windows Mixed Reality controllers. For another controller, or to change them, open the controller
bindings of TrueFrame in the SteamVR settings. A controller without a binding still clicks and
scrolls, but the game receives its input as well.

**The gallery.** Three panels float in the room:

- on the left the list of days; click a day to see its photos,
- in the middle the photos of that day; scroll with the thumbstick, click a photo to enlarge it,
- at the bottom a bar with **Latest** (jump to the newest photo), **Recenter** (bring the gallery in
  front of you again) and **Settings**.

New photos show up as soon as VRChat saves them.

**An enlarged photo.** The photo floats in front of the gallery at its full resolution. The bar
below it has **Older** and **Newer** to step through the photos, three buttons that turn the photo
a quarter turn clockwise, mirror it left to right and mirror it top to bottom (it stays that way
until TrueFrame is closed), **Photo** for the settings of the
enlarged photo, and **Close**. The bar stays in place from photo to photo; the photo stands on it,
so portrait photos reach further up.

### Settings

**Settings** in the bar of the gallery:

| Setting | What it does |
| --- | --- |
| Height | How high the gallery floats, relative to your eyes |
| Panel brightness | The glass of the panels, from black to white; darker glass keeps text readable in very bright worlds |
| Wrist angle | How far the left wrist has to be turned over for the light to show: 0° is the top of the controller towards your eyes, 90° edge-on |
| Allowed range | How far from that angle the wrist may be, either way |
| Brightness | How bright the wrist light is |
| Position X / Y / Z | Where the light sits, along the controller's own axes |
| Open new photos automatically | Enlarges a photo as soon as VRChat saves it |
| Folders | Which subfolders of the photo folder are shown. The folders VRChat names after a month (`2026-12`) or a day (`2026-12-06`) are not listed; their photos are always shown |
| Rescan | Reads the photo folder again |

**Photo** in the bar below an enlarged photo:

| Setting | What it does |
| --- | --- |
| Size | The longest edge of the photo |
| Distance | How far in front of the gallery the photo floats |
| Height | The height of the photo, kept apart from the gallery's |
| Soft dark frame | How far a soft dark frame reaches around the photo |
| Darkness | How dark that frame, or the darkened view, is |
| Darken the whole view | Darkens everything behind the photo instead of only a frame |

Everything is kept in `%APPDATA%\TrueFrame\settings.json`. Deleting that file brings all settings
back to their defaults.

### With WristRig

TrueFrame also comes as an app of WristRig, a wrist launcher for SteamVR: WristRig starts it, and
a button there shows and hides the gallery in place of the wrist light.
[TrueFrame as an app of WristRig](docs/wristrig.md) tells how to set it up.

### Photo folder

The VRChat photo folder is detected automatically (`Pictures\VRChat`, or `picture_output_folder` from
VRChat's `config.json`). The `Emoji`, `Stickers` and `Prints` subfolders are skipped at first, since
VRChat fills them with images that are not your own camera photos. To use another folder, set
`PhotoFolder` in `settings.json`.

The time, size and world of a photo come from the metadata VRChat embeds in the image file. Edited
copies that lost this metadata fall back to the time in the file name, then to the file time.

Photos that a cloud drive such as OneDrive keeps online only are listed without being downloaded, from
their file names alone, so their world is unknown until they are on the computer. Such a photo carries
a cloud mark. Showing its thumbnail or enlarging it downloads the file; a thumbnail that takes a while
says **Loading…**, and one that could not be made says **Could not load**.

## Build variants and the log

`build.cmd` takes the kind of build as its argument. All but the two packages go to `publish`, replacing
what was there. All write their log to `%APPDATA%\TrueFrame\TrueFrame.log`, and carry the day they
were built as their version (`2026.12.6`).

| Command | Log |
| --- | --- |
| `build` | Errors only, with paths masked. No debug files. The build to use every day. |
| `build debug` | Everything: timings, slow frames, what the panels and the wrist light are doing, which photos are opened. Paths and names as they are; for investigating on your own machine. |
| `build masked` | The same, with the names of files, folders and worlds replaced by short codes (`<path 50ddcaee.png>`), and paths in error messages removed. For a log you hand to someone else. |
| `build package` | Like `build`, but as a single `TrueFrame.exe` that holds the program, its libraries and the .NET runtime, so it runs on a computer without .NET. Goes to `dist` as a folder and a zip file of it (`TrueFrame-2026.12.6-win-x64.zip`). Next to the executable are only `register.cmd`, `unregister.cmd`, the controller bindings in `input`, the licenses, this README and `docs`; keep them together. For handing TrueFrame to someone else. |
| `build wristrig` | The app of WristRig, packaged like `build package`: it has no wrist light and listens on a port for WristRig instead. Goes to `dist` as a folder named `trueframe`, for the `apps` folder of WristRig, and a zip file of it (`wristrig-trueframe.zip`). It holds `app.json` in place of `register.cmd` and `unregister.cmd`. |

A masked code stays the same for the same file, so lines about one photo can still be matched.

## Development

```powershell
dotnet run --project src/TrueFrame.App
```

```powershell
dotnet test
```

A Debug build, such as the one `dotnet run` makes, logs everything like `build debug`.

To look at the panels without a headset, render them to PNG files. The folder also receives
`timings.txt` with the cost of a frame for idle, pointer, click and scroll input.

```powershell
dotnet run --project src/TrueFrame.App -- --snapshot .\snapshots
```

## How it is built

The user interface is an ordinary Avalonia UI (Fluent 2 styling via FluentAvalonia) running on Avalonia's
headless platform. Each changed frame is written into a Direct3D 11 texture that the SteamVR overlay shows
(rewriting one texture in place avoids the flicker of `SetOverlayRaw`). Where the controllers point is
worked out from their poses and fed into Avalonia as mouse input, together with the trigger and the
thumbstick. Those two are SteamVR Input actions, read next to the game. While one of them is in use on
a panel, an action set that binds it once more is switched on for that hand with a priority that keeps
it from the game.

A few things keep the panels smooth even though Avalonia renders them on the CPU:

- Frames are driven by a high-resolution clock rather than a dispatcher timer, whose 15.6 ms steps
  made the frame interval jump between 31 and 47 ms.
- A frame is only read back and sent after the renderer reported a change.
- Pointer input goes straight to the window and is folded into one pointer move per frame; the frame is
  rendered once, not once per event.
- Scroll input is paid out over the following frames (inertia), and the lists bounce at their ends.
- Thumbnails are decoded lazily for the rows on screen and cached as small JPEG files in
  `%LOCALAPPDATA%\TrueFrame\thumbnails`.

| Path | Contents |
| --- | --- |
| `src/TrueFrame.Core` | Photo scanning and watching, VRChat paths, settings, the log, overlay transform math, the HTTP control of the WristRig edition |
| `src/TrueFrame.Overlay` | SteamVR (OpenVR) session and overlay wrappers, photo texture preparation |
| `src/TrueFrame.App` | The panels (gallery, day list, controls, photo bar, photo settings), view models, the glue to SteamVR, and in `Input` the SteamVR Input actions with their default bindings |
| `scripts` | `register.cmd` and `unregister.cmd`, copied into `publish`, and `app.json`, which declares the WristRig edition to WristRig |
| `tests/TrueFrame.Core.Tests` | Unit tests for the core library |

## Third-party software

- [OpenVR SDK](https://github.com/ValveSoftware/openvr) C# bindings (BSD 3-Clause), vendored in
  `src/TrueFrame.Overlay/Vendor/OpenVR`. `openvr_api.dll` is loaded from the installed SteamVR runtime.
- [Avalonia](https://avaloniaui.net/), [FluentAvalonia](https://github.com/amwx/FluentAvalonia),
  [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet), [SkiaSharp](https://github.com/mono/SkiaSharp),
  [Vortice.Windows](https://github.com/amerkoleci/Vortice.Windows) (all MIT).
- The [Inter](https://rsms.me/inter/) typeface (SIL Open Font License 1.1), which comes with Avalonia and is
  part of a build.

TrueFrame is not affiliated with VRChat Inc. or Valve Corporation.

## License

TrueFrame is released under the [MIT License](LICENSE). The vendored OpenVR bindings keep their own
license (BSD 3-Clause), found next to them.
