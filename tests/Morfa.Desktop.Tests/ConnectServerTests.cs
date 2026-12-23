// Connect server on loopback: PIN pairing, token enforcement, notes and a file round trip.

using System.Net;
using System.Net.WebSockets;
using System.Text.Json;
using Morfa.Desktop.Services.Connect;
using Morfa.Domain.Connect;

namespace Morfa.Desktop.Tests;

public class ConnectServerTests
{
    private static HttpClient Client(ConnectServer server) =>
        new(new HttpClientHandler { CookieContainer = new CookieContainer() }) { BaseAddress = server.Address };

    [Fact]
    public async Task The_phone_pairs_with_the_PIN_then_sends_a_note_and_a_file()
    {
        var token = TestContext.Current.CancellationToken;
        var folder = Directory.CreateTempSubdirectory("morfa-connect-");
        try
        {
            var session = new ConnectSession();
            await using var server = new ConnectServer(session, folder.FullName);
            Assert.True(await server.StartAsync(IPAddress.Loopback, token));
            using var http = Client(server);

            // The pairing page is open, the paired page is not.
            Assert.Contains("PIN", await http.GetStringAsync("/", token));
            Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/mobile", token)).StatusCode);

            if (session.Pin != "000000")
            {
                var wrong = await http.PostAsync("/api/pin", new FormUrlEncodedContent(
                    new Dictionary<string, string> { ["pin"] = "000000", ["name"] = "Test phone" }), token);
                Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
            }

            var paired = await http.PostAsync("/api/pin", new FormUrlEncodedContent(
                new Dictionary<string, string> { ["pin"] = session.Pin, ["name"] = "Test phone" }), token);
            Assert.Equal(HttpStatusCode.OK, paired.StatusCode); // the redirect to /mobile was followed
            Assert.Contains("Notes", await paired.Content.ReadAsStringAsync(token));

            var note = await http.PostAsync("/api/notes", new FormUrlEncodedContent(
                new Dictionary<string, string> { ["text"] = "hello from the phone" }), token);
            Assert.Equal(HttpStatusCode.OK, note.StatusCode);
            Assert.Contains("hello from the phone", await http.GetStringAsync("/api/notes", token));

            using var upload = new MultipartFormDataContent();
            upload.Add(new ByteArrayContent("a small file"u8.ToArray()), "file", "greeting.txt");
            var sent = await http.PostAsync("/api/files", upload, token);
            Assert.True(sent.IsSuccessStatusCode, await sent.Content.ReadAsStringAsync(token));
            using var json = JsonDocument.Parse(await sent.Content.ReadAsStringAsync(token));
            var id = json.RootElement.GetProperty("id").GetString()!;
            Assert.Equal("a small file", await http.GetStringAsync($"/download/{id}", token));
            Assert.True(File.Exists(Path.Combine(folder.FullName, id + ".txt")));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task An_arrival_is_pushed_to_the_open_phone_page()
    {
        var token = TestContext.Current.CancellationToken;
        var folder = Directory.CreateTempSubdirectory("morfa-connect-");
        try
        {
            var session = new ConnectSession();
            await using var server = new ConnectServer(session, folder.FullName);
            Assert.True(await server.StartAsync(IPAddress.Loopback, token));
            var cookies = new CookieContainer();
            using var http = new HttpClient(new HttpClientHandler { CookieContainer = cookies }) { BaseAddress = server.Address };
            var paired = await http.PostAsync("/api/pin", new FormUrlEncodedContent(
                new Dictionary<string, string> { ["pin"] = session.Pin, ["name"] = "Test phone" }), token);
            Assert.Equal(HttpStatusCode.OK, paired.StatusCode);

            using var socket = new ClientWebSocket();
            socket.Options.Cookies = cookies;
            var wsAddress = new Uri($"ws://{server.Address!.Authority}/ws");
            await socket.ConnectAsync(wsAddress, token);
            Assert.Equal(WebSocketState.Open, socket.State);
            var buffer = new byte[1024];
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            // The server greets first, so the push channel is open before the note is sent.
            var ready = await socket.ReceiveAsync(buffer, timeout.Token);
            Assert.Contains("ready", System.Text.Encoding.UTF8.GetString(buffer, 0, ready.Count));

            // A note from the same phone is pushed to the page.
            var note = await http.PostAsync("/api/notes", new FormUrlEncodedContent(
                new Dictionary<string, string> { ["text"] = "push me" }), token);
            Assert.Equal(HttpStatusCode.OK, note.StatusCode);
            var received = await socket.ReceiveAsync(buffer, timeout.Token);
            Assert.Equal(WebSocketMessageType.Text, received.MessageType);
            Assert.Contains("\"notes\":1", System.Text.Encoding.UTF8.GetString(buffer, 0, received.Count));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Requests_without_a_token_are_refused()
    {
        var token = TestContext.Current.CancellationToken;
        var folder = Directory.CreateTempSubdirectory("morfa-connect-");
        try
        {
            await using var server = new ConnectServer(new ConnectSession(), folder.FullName);
            Assert.True(await server.StartAsync(IPAddress.Loopback, token));
            using var http = Client(server);

            Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/api/notes", token)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await http.PostAsync("/api/notes", new FormUrlEncodedContent(
                new Dictionary<string, string> { ["text"] = "x" }), token)).StatusCode);
            // A token in the query string is never accepted.
            Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/api/notes?token=abc", token)).StatusCode);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task The_QR_secret_pairs_once_and_a_revoked_device_is_out()
    {
        var token = TestContext.Current.CancellationToken;
        var folder = Directory.CreateTempSubdirectory("morfa-connect-");
        try
        {
            var session = new ConnectSession();
            await using var server = new ConnectServer(session, folder.FullName);
            Assert.True(await server.StartAsync(IPAddress.Loopback, token));
            using var http = Client(server);
            var secret = session.PairingSecret;

            Assert.Equal(HttpStatusCode.OK, (await http.GetAsync($"/mobile/{secret}", token)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/api/notes", token)).StatusCode);
            // The same secret pairs no second device.
            using var second = new HttpClient { BaseAddress = server.Address };
            Assert.Equal(HttpStatusCode.Forbidden, (await second.GetAsync($"/mobile/{secret}", token)).StatusCode);

            session.Revoke(session.Devices.Single().Id);
            Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/api/notes", token)).StatusCode);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task A_foreign_Host_or_Origin_is_refused()
    {
        var token = TestContext.Current.CancellationToken;
        var folder = Directory.CreateTempSubdirectory("morfa-connect-");
        try
        {
            await using var server = new ConnectServer(new ConnectSession(), folder.FullName);
            Assert.True(await server.StartAsync(IPAddress.Loopback, token));
            using var http = Client(server);

            // DNS rebinding: a request for another name that resolves here carries that name as Host.
            using var rebound = new HttpRequestMessage(HttpMethod.Get, "/api/notes");
            rebound.Headers.Host = "evil.example";
            Assert.Equal(HttpStatusCode.BadRequest, (await http.SendAsync(rebound, token)).StatusCode);

            // CSRF: a state-changing request from another page is refused even with a valid form.
            using var cross = new HttpRequestMessage(HttpMethod.Post, "/api/pin")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["pin"] = "123456" }),
            };
            cross.Headers.Add("Origin", "http://evil.example");
            Assert.Equal(HttpStatusCode.Forbidden, (await http.SendAsync(cross, token)).StatusCode);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("192.168.1.5", true)]
    [InlineData("10.0.0.2", true)]
    [InlineData("172.16.4.4", true)]
    [InlineData("8.8.8.8", false)]
    [InlineData("127.0.0.1", false)]
    [InlineData("fd00::1", true)]
    [InlineData("2001:4860:4860::8888", false)]
    public void Only_private_addresses_are_reachable(string address, bool isPrivate) =>
        Assert.Equal(isPrivate, ConnectServer.IsPrivate(IPAddress.Parse(address)));
}
