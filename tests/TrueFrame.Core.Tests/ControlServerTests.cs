using System.Net;
using System.Net.Sockets;
using System.Text;
using TrueFrame.Core.Control;

namespace TrueFrame.Core.Tests;

public class ControlServerTests
{
    /// <summary>A gallery that only remembers whether it is shown.</summary>
    private sealed class Gallery
    {
        public bool Shown;

        public ControlState Handle(GalleryRequest request)
        {
            Shown = request switch
            {
                GalleryRequest.Show => true,
                GalleryRequest.Hide => false,
                GalleryRequest.Toggle => !Shown,
                _ => Shown,
            };
            return new ControlState("2026.12.7", SteamVr: true, Shown);
        }
    }

    [Fact]
    public async Task Shows_hides_and_toggles_the_gallery_and_reports_the_state()
    {
        var gallery = new Gallery();
        using var server = new ControlServer(0, gallery.Handle);
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{server.Port}") };

        Assert.Equal("{\"version\":\"2026.12.7\",\"steamVr\":true,\"galleryShown\":false}", await http.GetStringAsync("/state"));

        var shown = await http.PostAsync("/gallery/show", null);
        Assert.Equal(HttpStatusCode.OK, shown.StatusCode);
        Assert.Contains("\"galleryShown\":true", await shown.Content.ReadAsStringAsync());
        Assert.True(gallery.Shown);

        await http.PostAsync("/gallery/show", null);
        Assert.True(gallery.Shown);

        // A request may carry a body; it is taken and ignored.
        await http.PostAsync("/gallery/toggle", new StringContent("{\"from\":\"a launcher\"}", Encoding.UTF8, "application/json"));
        Assert.False(gallery.Shown);

        await http.PostAsync("/gallery/toggle/?source=test", null);
        Assert.True(gallery.Shown);

        await http.PostAsync("/gallery/hide", null);
        Assert.False(gallery.Shown);
        Assert.Contains("\"galleryShown\":false", await http.GetStringAsync("/state"));
    }

    [Fact]
    public async Task Refuses_what_it_does_not_know_without_touching_the_gallery()
    {
        var gallery = new Gallery();
        using var server = new ControlServer(0, gallery.Handle);
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{server.Port}") };

        // Following a link must not flip the gallery.
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await http.GetAsync("/gallery/toggle")).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await http.PostAsync("/state", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.PostAsync("/gallery/delete", null)).StatusCode);
        Assert.False(gallery.Shown);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port);
        var stream = client.GetStream();
        await stream.WriteAsync("hello\r\n\r\n"u8.ToArray());
        using var reader = new StreamReader(stream);
        Assert.StartsWith("HTTP/1.1 400", await reader.ReadLineAsync());
    }

    [Fact]
    public async Task Answers_a_page_that_asks_first_and_survives_a_failing_request()
    {
        using var server = new ControlServer(0, _ => throw new InvalidOperationException("gone"));
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{server.Port}") };

        var asked = await http.SendAsync(new HttpRequestMessage(HttpMethod.Options, "/gallery/toggle"));
        Assert.Equal(HttpStatusCode.NoContent, asked.StatusCode);
        Assert.Equal("*", asked.Headers.GetValues("Access-Control-Allow-Origin").Single());

        Assert.Equal(HttpStatusCode.InternalServerError, (await http.GetAsync("/state")).StatusCode);
        Assert.Equal(HttpStatusCode.InternalServerError, (await http.GetAsync("/state")).StatusCode);
    }

    [Fact]
    public void A_taken_port_is_reported()
    {
        using var first = new ControlServer(0, _ => new ControlState("", false, false));
        Assert.Throws<SocketException>(() => new ControlServer(first.Port, _ => new ControlState("", false, false)));
    }
}
