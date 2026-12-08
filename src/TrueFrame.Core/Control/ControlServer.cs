using System.Net;
using System.Net.Sockets;
using System.Text;
using TrueFrame.Core.Diagnostics;

namespace TrueFrame.Core.Control;

/// <summary>What a request asks of the gallery.</summary>
public enum GalleryRequest
{
    /// <summary>Nothing: only report the state.</summary>
    None,
    Show,
    Hide,
    Toggle,
}

/// <summary>What TrueFrame reports about itself, after a request was carried out.</summary>
public sealed record ControlState(string Version, bool SteamVr, bool GalleryShown)
{
    public string ToJson() =>
        $"{{\"version\":\"{Version.Replace("\\", "\\\\").Replace("\"", "\\\"")}\",\"steamVr\":{(SteamVr ? "true" : "false")},\"galleryShown\":{(GalleryShown ? "true" : "false")}}}";
}

/// <summary>
/// Lets WristRig, the launcher that TrueFrame is an app of, show and hide the gallery and ask
/// whether it is shown, over HTTP:
/// <code>
/// GET  /state            the state
/// POST /gallery/show     shows the gallery
/// POST /gallery/hide     hides it
/// POST /gallery/toggle   shows it when hidden, hides it when shown
/// </code>
/// Every answer is the state as JSON, after the request was carried out. The server listens on the
/// loopback address only, so nothing outside this computer reaches it, and refuses what a web page
/// in a browser sends. It speaks just enough HTTP for this: one request per connection.
/// </summary>
public sealed class ControlServer : IDisposable
{
    private const int MaxHeaderBytes = 8192;
    private const int MaxBodyBytes = 65536;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(3);

    private readonly TcpListener _listener;
    private readonly Func<GalleryRequest, ControlState> _handle;
    private readonly CancellationTokenSource _stop = new();

    /// <param name="port">The port to listen on; 0 takes any free one, see <see cref="Port"/>.</param>
    /// <param name="handle">Carries out a request and returns the state after it. Called on a thread of the server.</param>
    /// <exception cref="SocketException">The port is taken.</exception>
    public ControlServer(int port, Func<GalleryRequest, ControlState> handle)
    {
        _handle = handle;
        _listener = new TcpListener(IPAddress.Loopback, port);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = AcceptAsync();
    }

    public int Port { get; }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
    }

    private async Task AcceptAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
            {
                return;
            }
            catch (SocketException)
            {
                continue; // A connection that went away while it was being accepted.
            }

            _ = Task.Run(() => ServeAsync(client));
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using (client)
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token))
        {
            timeout.CancelAfter(RequestTimeout);
            try
            {
                var stream = client.GetStream();
                var (status, body) = await ReadRequestAsync(stream, timeout.Token).ConfigureAwait(false) is { } request
                    ? Answer(request)
                    : ("400 Bad Request", Error("Not an HTTP request."));

                var payload = Encoding.UTF8.GetBytes(body);
                var head = Encoding.ASCII.GetBytes(
                    $"HTTP/1.1 {status}\r\n" +
                    "Content-Type: application/json; charset=utf-8\r\n" +
                    $"Content-Length: {payload.Length}\r\n" +
                    "Cache-Control: no-store\r\n" +
                    "Connection: close\r\n\r\n");
                await stream.WriteAsync(head, timeout.Token).ConfigureAwait(false);
                await stream.WriteAsync(payload, timeout.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
            {
                // The other side went away or took too long; nothing to answer.
            }
        }
    }

    private (string Status, string Body) Answer(Request asked)
    {
        // A browser names the page a request comes from, and a page has no business here. A name
        // other than this computer's in "Host" is a page that reached the port under a name of its
        // own (DNS rebinding).
        if (asked.Origin || !IsThisComputer(asked.Host))
        {
            return ("403 Forbidden", Error("Only programs on this computer may ask, not web pages."));
        }

        var (method, path) = (asked.Method, asked.Path);
        GalleryRequest? request = path.TrimEnd('/') switch
        {
            "/state" => GalleryRequest.None,
            "/gallery/show" => GalleryRequest.Show,
            "/gallery/hide" => GalleryRequest.Hide,
            "/gallery/toggle" => GalleryRequest.Toggle,
            _ => null,
        };

        if (request is null)
        {
            return ("404 Not Found", Error("Unknown path. There are /state, /gallery/show, /gallery/hide and /gallery/toggle."));
        }

        // Reading the state changes nothing and changing it is not a read: a page that is merely
        // loaded, or a link that is followed, must not flip the gallery.
        var expected = request == GalleryRequest.None ? "GET" : "POST";
        if (method != expected)
        {
            return ("405 Method Not Allowed", Error($"Use {expected} for this path."));
        }

        try
        {
            return ("200 OK", _handle(request.Value).ToJson());
        }
        catch (Exception ex)
        {
            Log.Error("A control request failed", ex);
            return ("500 Internal Server Error", Error("TrueFrame could not carry out the request."));
        }
    }

    private static string Error(string message) => $"{{\"error\":\"{message}\"}}";

    /// <summary>Whether a "Host" header names this computer, with or without a port.</summary>
    private static bool IsThisComputer(string? host)
    {
        if (host is null)
        {
            return true; // HTTP/1.0, which no browser speaks.
        }

        var colon = host.LastIndexOf(':');
        var name = colon > 0 && !host.EndsWith(']') ? host[..colon] : host;
        return name is "127.0.0.1" or "[::1]" || name.Equals("localhost", StringComparison.OrdinalIgnoreCase);
    }

    private readonly record struct Request(string Method, string Path, string? Host, bool Origin);

    /// <summary>Reads one request: its method, its path without the query and what it says about where it comes from. Null when it is not HTTP.</summary>
    private static async Task<Request?> ReadRequestAsync(NetworkStream stream, CancellationToken cancel)
    {
        var buffer = new byte[MaxHeaderBytes];
        var length = 0;
        var headerEnd = -1;
        while (headerEnd < 0)
        {
            if (length == buffer.Length)
            {
                return null;
            }

            var read = await stream.ReadAsync(buffer.AsMemory(length), cancel).ConfigureAwait(false);
            if (read == 0)
            {
                return null;
            }

            length += read;
            headerEnd = buffer.AsSpan(0, length).IndexOf("\r\n\r\n"u8);
        }

        var lines = Encoding.ASCII.GetString(buffer, 0, headerEnd).Split("\r\n");
        var parts = lines[0].Split(' ');
        if (parts.Length != 3 || !parts[2].StartsWith("HTTP/1.", StringComparison.Ordinal) || !parts[1].StartsWith('/'))
        {
            return null;
        }

        // Take what the request carries off the connection before answering; closing with it unread
        // would reset the connection under the answer.
        long bodyLength = 0;
        string? host = null;
        var origin = false;
        foreach (var line in lines.Skip(1))
        {
            var colon = line.IndexOf(':');
            if (colon <= 0)
            {
                continue;
            }

            var name = line.AsSpan(0, colon).Trim();
            if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
            {
                _ = long.TryParse(line.AsSpan(colon + 1).Trim(), out bodyLength);
            }
            else if (name.Equals("Host", StringComparison.OrdinalIgnoreCase))
            {
                host = line[(colon + 1)..].Trim();
            }
            else if (name.Equals("Origin", StringComparison.OrdinalIgnoreCase))
            {
                origin = true;
            }
        }

        if (bodyLength < 0 || bodyLength > MaxBodyBytes)
        {
            return null;
        }

        var remaining = bodyLength - (length - headerEnd - 4);
        while (remaining > 0)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)), cancel).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            remaining -= read;
        }

        var path = parts[1];
        var query = path.IndexOf('?');
        return new Request(parts[0].ToUpperInvariant(), query < 0 ? path : path[..query], host, origin);
    }
}
