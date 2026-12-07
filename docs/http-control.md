# Controlling TrueFrame over HTTP

A launcher or any other program on the same computer can show and hide the gallery of TrueFrame, and
ask whether it is shown, over HTTP.

## Where

- **Address:** `http://127.0.0.1:47110`
- **Reach:** the loopback address only. Nothing outside this computer reaches it.
- **Port:** `ControlPort` in `%APPDATA%\TrueFrame\settings.json`; 0 turns the control off. A change
  takes effect when TrueFrame is started again.
- **Authentication:** none.
- **Connections:** one request per connection. Every answer carries `Connection: close`.

## Requests

| Method | Path | What it does |
| --- | --- | --- |
| `GET` | `/state` | Changes nothing |
| `POST` | `/gallery/show` | Shows the gallery in front of where you are looking. Nothing happens when it is shown already |
| `POST` | `/gallery/hide` | Hides the gallery. Nothing happens when it is hidden already |
| `POST` | `/gallery/toggle` | Shows the gallery when it is hidden, hides it when it is shown |
| `OPTIONS` | any | Answers `204 No Content`, for a page that asks before it sends (CORS) |

A slash at the end of a path and a query (`?…`) are ignored. A request may carry a body of up to
64 KB; it is read and ignored.

## Answers

A request that was carried out is answered with `200 OK` and the state after it, as JSON. The four
paths answer alike.

```json
{"version":"2026.12.7","steamVr":true,"galleryShown":true}
```

| Key | Type | Meaning |
| --- | --- | --- |
| `version` | string | The version of TrueFrame: the day it was built |
| `steamVr` | boolean | Whether TrueFrame is connected to SteamVR |
| `galleryShown` | boolean | Whether the gallery is asked for |

While `steamVr` is `false` nothing is on screen, even with `galleryShown` being `true`; the gallery
appears once SteamVR is connected.

Headers of every answer:

- `Content-Type: application/json; charset=utf-8`
- `Access-Control-Allow-Origin: *`, so `fetch` on a page may call it
- `Cache-Control: no-store`

## Errors

The body is `{"error":"…"}` with a description.

| Status | When |
| --- | --- |
| `400 Bad Request` | The request is not HTTP, its headers exceed 8 KB or its body exceeds 64 KB |
| `404 Not Found` | A path other than the four above |
| `405 Method Not Allowed` | `POST` to `/state`, or `GET` to a path under `/gallery` |
| `500 Internal Server Error` | TrueFrame could not carry out the request |

A request that is not complete within 3 seconds is dropped without an answer.

## For the program that calls

- **TrueFrame is not running:** the connection is refused.
- **Right after the start:** the port answers before SteamVR is connected; `steamVr` tells.
- **How soon it shows:** a request takes effect with the next frame of TrueFrame, within 50 ms while
  the gallery is hidden and within 11 ms while it is shown.
- **Following the state:** TrueFrame does not announce changes. The gallery may also be shown and
  hidden with the wrist light, so read `/state` from time to time to keep a display in step.

## Doing without the wrist light

A launcher that shows and hides the gallery can do without the light on the left wrist: set
`WristLight` to `false` in `settings.json` and start TrueFrame again. There is no switch for this in
the settings panel on purpose, since without the light only another program brings the gallery up.
The light stays regardless when the port is turned off or taken by another program.

## Examples

```powershell
Invoke-RestMethod http://127.0.0.1:47110/state
```

```powershell
Invoke-RestMethod -Method Post http://127.0.0.1:47110/gallery/toggle
```

```javascript
const state = await (await fetch("http://127.0.0.1:47110/gallery/toggle", { method: "POST" })).json();
```
