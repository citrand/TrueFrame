# TrueFrame as an app of WristRig

WristRig is a wrist launcher for SteamVR. TrueFrame comes in a second edition that is one of its
apps: WristRig starts it, a button of WristRig shows and hides the gallery and lights up while it
is shown.

| | TrueFrame on its own | The app of WristRig |
| --- | --- | --- |
| Started by | SteamVR, after `register.cmd` | WristRig |
| The gallery is shown and hidden with | the light on the left wrist | a button of WristRig |
| Wrist light and its settings | yes | no |
| Listens on a port | no | 47110, on this computer only |
| Package | `TrueFrame-<version>-win-x64.zip` | `wristrig-trueframe.zip` |

Everything else is the same, and both keep their settings in the same place, so they carry over
from one to the other.

## Setting it up

1. If TrueFrame on its own is registered with SteamVR, run its `unregister.cmd`. Otherwise SteamVR
   starts that one, and the app of WristRig, finding TrueFrame running already, closes again.
2. Unpack `wristrig-trueframe.zip` into the `apps` folder of WristRig, so that there is
   `apps\trueframe\app.json`.
3. Turn TrueFrame on in the settings of WristRig, or add `trueframe` to `apps.enabled` in
   `wristrig.json` and start WristRig again.

To update, unpack a newer package over the folder while WristRig is closed.

## How the two talk

WristRig needs nothing but `app.json`, which tells it what to start and what to ask: it asks
TrueFrame over HTTP, and TrueFrame never calls WristRig.

- **The button** `toggle_gallery` sends `POST /gallery/toggle`, and WristRig takes the state from
  the answer, so the button lights up at once.
- **The state** is read from `GET /state` every second:

  | Key | Type | Meaning |
  | --- | --- | --- |
  | `trueframe.gallery_shown` | bool | Whether the gallery is asked for |
  | `trueframe.steam_vr` | bool | Whether TrueFrame is connected to SteamVR |

- **Whether TrueFrame is there** (`trueframe._connected`) follows from whether `/state` answers.

[Controlling TrueFrame over HTTP](http-control.md) describes the requests and answers in full.

## Good to know

- **The port** is `ControlPort` in `%APPDATA%\TrueFrame\settings.json`, 47110 at first. After
  changing it, change the two addresses in `app.json` to match.
- **Should the port be taken** by another program, or turned off with 0, TrueFrame brings the wrist
  light back, so the gallery can still be shown, and says so in its log.
- **Started by hand**, without WristRig, this edition has nothing that shows the gallery. Use
  TrueFrame on its own for that.
