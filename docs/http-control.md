# Controlling TrueFrame over HTTP

The WristRig edition of TrueFrame, the one WristRig starts (see
[TrueFrame as an app of WristRig](wristrig.md)), is shown and hidden over HTTP. TrueFrame on its
own does not listen on any port.

## Where

- **Address:** `http://127.0.0.1:47110`
- **Reach:** the loopback address only. Nothing outside this computer reaches it, and what a web
  page in a browser sends is refused (see "Errors").
- **Port:** `ControlPort` in `%APPDATA%\TrueFrame\settings.json`. A change takes effect when
  TrueFrame is started again. With 0, or with the port taken by another program, there is no
  control and the wrist light is there instead.
- **Authentication:** none.
- **Connections:** one request per connection. Every answer carries `Connection: close`.

## Requests

| Method | Path | What it does |
| --- | --- | --- |
| `GET` | `/state` | Changes nothing |
| `POST` | `/gallery/show` | Shows the gallery in front of where you are looking. Nothing happens when it is shown already |
| `POST` | `/gallery/hide` | Hides the gallery. Nothing happens when it is hidden already |
| `POST` | `/gallery/toggle` | Shows the gallery when it is hidden, hides it when it is shown |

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
- `Cache-Control: no-store`

## Errors

The body is `{"error":"…"}` with a description.

| Status | When |
| --- | --- |
| `400 Bad Request` | The request is not HTTP, its headers exceed 8 KB or its body exceeds 64 KB |
| `403 Forbidden` | The request carries an `Origin` header, as every request of a web page does, or its `Host` is not `127.0.0.1` or `localhost` |
| `404 Not Found` | A path other than the four above |
| `405 Method Not Allowed` | `POST` to `/state`, or `GET` to a path under `/gallery` |
| `500 Internal Server Error` | TrueFrame could not carry out the request |

A request that is not complete within 3 seconds is dropped without an answer.

## For the program that calls

- **TrueFrame is not running:** the connection is refused.
- **Right after the start:** the port answers before SteamVR is connected; `steamVr` tells.
- **How soon it shows:** a request takes effect with the next frame of TrueFrame, within 50 ms while
  the gallery is hidden and within 11 ms while it is shown.
- **Following the state:** TrueFrame does not announce changes. Nothing but a request shows or
  hides the gallery, so the answer to a request is the state until the next one; read `/state`
  from time to time to notice TrueFrame going away.

## Examples

```powershell
Invoke-RestMethod http://127.0.0.1:47110/state
```

```powershell
Invoke-RestMethod -Method Post http://127.0.0.1:47110/gallery/toggle
```
