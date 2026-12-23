// The local web server of Connect (Kestrel), the phone side of the bridge:
// - it binds only to a private address of this machine (RFC 1918, ULA or link-local), never to 0.0.0.0;
// - the QR secret pairs once, the PIN pairs with a lockout, and every other request needs the device token
//   (an HttpOnly cookie or a Bearer header, never a query string, which would leak through history and referrers);
// - the Host header must be our own address (DNS rebinding), and a state-changing request must come from our page;
// - uploads are bounded (500 MB a file, 2 GB the folder), written under neutral names, and can only be downloaded
//   back by id.
// The mobile page is one small HTML page with no external resources.

using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Threading.Channels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Morfa.Domain.Connect;

namespace Morfa.Desktop.Services.Connect;

public sealed class ConnectServer : IAsyncDisposable
{
    /// <summary>Largest note text taken.</summary>
    public const int MaxNoteBytes = 64 * 1024;

    /// <summary>Most notes kept.</summary>
    public const int MaxNotes = 1000;

    private readonly ConnectSession _session;
    private readonly string _sharedFolder;
    private readonly List<string> _notes = [];
    private readonly Dictionary<string, (string Original, string Stored)> _received = new(StringComparer.Ordinal);
    private readonly object _lock = new();
    /// <summary>The push channel of every open phone page (one bounded channel each).</summary>
    private readonly List<Channel<string>> _channels = [];
    private WebApplication? _app;
    private string? _authority;

    public ConnectServer(ConnectSession session, string sharedFolder)
    {
        _session = session;
        _sharedFolder = sharedFolder;
    }

    /// <summary>The address the phone opens, once started.</summary>
    public Uri? Address { get; private set; }

    public bool IsRunning => _app is not null;

    /// <summary>Raised (on a request thread) when a note or a file arrived; the window marshals it to the UI thread.</summary>
    public event EventHandler? Arrived;

    /// <summary>The notes the phone sent, oldest first.</summary>
    public IReadOnlyList<string> Notes
    {
        get { lock (_lock) return [.. _notes]; }
    }

    /// <summary>The files received: id and the name the phone gave them.</summary>
    public IReadOnlyList<(string Id, string Original)> Received
    {
        get { lock (_lock) return [.. _received.Select(pair => (pair.Key, pair.Value.Original))]; }
    }

    /// <summary>
    /// Starts the server on the first private address of this machine (preferring a real LAN one over a link-local
    /// address). False when the machine has no private address to be reached at.
    /// </summary>
    public Task<bool> StartAsync(CancellationToken cancellationToken) =>
        PrivateAddress() is { } address ? StartAsync(address, cancellationToken) : Task.FromResult(false);

    /// <summary>Starts on a given address; tests pass the loopback address, the product never does.</summary>
    internal async Task<bool> StartAsync(IPAddress address, CancellationToken cancellationToken)
    {
        if (_app is not null)
            return true;
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            ContentRootPath = AppContext.BaseDirectory,
            EnvironmentName = Environments.Production,
        });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.Listen(address, 0);
            // The default 30 MB would quietly refuse the 500 MB uploads the session allows.
            options.Limits.MaxRequestBodySize = ConnectSession.MaxFileBytes + 65_536;
        });
        builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(options =>
            options.MultipartBodyLengthLimit = ConnectSession.MaxFileBytes + 65_536);
        var app = builder.Build();
        app.UseWebSockets();

        var authority = "";
        app.Use(async (context, next) =>
        {
            // Only our own address is a valid Host (DNS rebinding), and a changing request must come from our page.
            if (authority.Length > 0 && !string.Equals(context.Request.Host.Value, authority, StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }
            // A WebSocket handshake is a GET but still changes state (it subscribes): it is checked too.
            var guarded = context.Request.Method is not ("GET" or "HEAD") || context.WebSockets.IsWebSocketRequest;
            if (guarded && context.Request.Headers.Origin is { Count: > 0 } origin
                && !string.Equals(origin.ToString(), $"http://{authority}", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            await next(context);
        });

        app.MapGet("/mobile/{secret}", (string secret, HttpContext context) =>
        {
            var device = _session.TryPairWithSecret(secret, context.Request.Headers.UserAgent.ToString());
            if (device is null)
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            context.Response.Cookies.Append("morfa_token", device.Token, Cookie(secure: false));
            return Results.Redirect("/mobile");
        });

        app.MapPost("/api/pin", async (HttpContext context) =>
        {
            // A PIN form is tiny: refuse a large body before it is buffered.
            if (context.Request.ContentLength is > 65_536)
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            var form = await context.Request.ReadFormAsync(context.RequestAborted);
            var pin = form["pin"].ToString().Trim();
            var name = form["name"].ToString();
            var address = context.Connection.RemoteIpAddress?.ToString() ?? "?";
            switch (_session.TryPairWithPin(pin, address, name.Length > 0 ? name : "Phone", out var device))
            {
                case PairingResult.Paired when device is not null:
                    context.Response.Cookies.Append("morfa_token", device.Token, Cookie(secure: false));
                    return Results.Redirect("/mobile");
                case PairingResult.LockedOut:
                    return Results.Text("Too many tries. Wait two minutes.", statusCode: StatusCodes.Status429TooManyRequests);
                default:
                    return Results.Text("Wrong PIN.", statusCode: StatusCodes.Status401Unauthorized);
            }
        }).DisableAntiforgery();

        app.MapGet("/mobile", (HttpContext context) =>
            Authorized(context) ? Results.Content(MobilePage, "text/html; charset=utf-8") : Results.Unauthorized());

        app.MapGet("/", () => Results.Content(PairingPage, "text/html; charset=utf-8"));

        app.Map("/ws", async (HttpContext context) =>
        {
            // A browser's WebSocket can send no header: the token comes from the cookie only.
            if (!context.WebSockets.IsWebSocketRequest || !Authorized(context))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }
            using var socket = await context.WebSockets.AcceptWebSocketAsync();
            var channel = Channel.CreateBounded<string>(new BoundedChannelOptions(16) { FullMode = BoundedChannelFullMode.DropOldest });
            lock (_lock)
                _channels.Add(channel);
            // The page knows the push channel is open before it waits for news.
            channel.Writer.TryWrite("{\"event\":\"ready\"}");
            var sending = Task.Run(async () =>
            {
                try
                {
                    await foreach (var message in channel.Reader.ReadAllAsync(context.RequestAborted))
                    {
                        var bytes = System.Text.Encoding.UTF8.GetBytes(message);
                        await socket.SendAsync(bytes, WebSocketMessageType.Text, true, context.RequestAborted);
                    }
                }
                catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or ObjectDisposedException)
                {
                }
            }, context.RequestAborted);
            try
            {
                // Reading keeps the socket open and notices when the phone goes away.
                var buffer = new byte[1024];
                while (socket.State == WebSocketState.Open)
                {
                    var result = await socket.ReceiveAsync(buffer, context.RequestAborted);
                    if (result.MessageType == WebSocketMessageType.Close)
                        break;
                }
            }
            catch (Exception ex) when (ex is WebSocketException or OperationCanceledException)
            {
            }
            finally
            {
                lock (_lock)
                    _channels.Remove(channel);
                channel.Writer.TryComplete();
                await sending;
            }
        });
        app.MapGet("/api/notes", (HttpContext context) =>
        {
            if (!Authorized(context))
                return Results.Unauthorized();
            lock (_lock)
                return Results.Json(_notes);
        });

        app.MapPost("/api/notes", async (HttpContext context) =>
        {
            if (!Authorized(context))
                return Results.Unauthorized();
            var form = await context.Request.ReadFormAsync(context.RequestAborted);
            var text = form["text"].ToString().Trim();
            if (text.Length == 0)
                return Results.BadRequest();
            if (System.Text.Encoding.UTF8.GetByteCount(text) > MaxNoteBytes)
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            lock (_lock)
            {
                if (_notes.Count >= MaxNotes)
                    _notes.RemoveAt(0);
                _notes.Add(text);
            }
            Arrived?.Invoke(this, EventArgs.Empty);
            Push();
            return Results.Ok();
        }).DisableAntiforgery();

        app.MapPost("/api/files", async (HttpContext context) =>
        {
            if (!Authorized(context))
                return Results.Unauthorized();
            if (!context.Request.HasFormContentType)
                return Results.BadRequest("Send the file as a form.");
            var form = await context.Request.ReadFormAsync(context.RequestAborted);
            var file = form.Files.FirstOrDefault();
            if (file is null)
                return Results.BadRequest("No file.");
            if (file.Length <= 0 || file.Length > ConnectSession.MaxFileBytes)
                return Results.BadRequest("Empty or too large.");
            if (!_session.ReserveSpace(file.Length))
                return Results.StatusCode(StatusCodes.Status507InsufficientStorage);
            var id = Guid.NewGuid().ToString("N")[..12];
            var stored = Path.Combine(_sharedFolder, ConnectSession.StoredName(id, file.FileName));
            try
            {
                Directory.CreateDirectory(_sharedFolder);
                await using (var output = File.Create(stored))
                    await file.CopyToAsync(output, context.RequestAborted);
            }
            catch
            {
                // No half file on disk while its room is given back.
                try { File.Delete(stored); } catch (IOException) { }
                _session.ReleaseSpace(file.Length);
                throw;
            }
            lock (_lock)
                _received[id] = (file.FileName, stored);
            Arrived?.Invoke(this, EventArgs.Empty);
            Push();
            return Results.Ok(new { id, name = file.FileName });
        }).DisableAntiforgery();

        app.MapGet("/download/{id}", (string id, HttpContext context) =>
        {
            if (!Authorized(context))
                return Results.Unauthorized();
            (string Original, string Stored) entry;
            lock (_lock)
            {
                if (!_received.TryGetValue(id, out entry))
                    return Results.NotFound();
            }
            return File.Exists(entry.Stored) ? Results.File(entry.Stored, "application/octet-stream", entry.Original) : Results.NotFound();
        });

        // What the folder already holds counts against the quota, also across restarts.
        if (Directory.Exists(_sharedFolder))
        {
            long held = 0;
            foreach (var file in Directory.EnumerateFiles(_sharedFolder))
            {
                try { held += new FileInfo(file).Length; } catch (IOException) { }
            }
            _session.PrimeUsedSpace(held);
        }
        await app.StartAsync(cancellationToken);
        var feature = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>();
        var url = feature?.Addresses.FirstOrDefault() ?? throw new InvalidOperationException("Kestrel bound no address.");
        authority = _authority = new Uri(url).Authority;
        Address = new Uri($"http://{_authority}/");
        _app = app;
        return true;
    }

    /// <summary>Tells every open phone page that something arrived (a note or a file).</summary>
    private void Push()
    {
        string notes;
        string files;
        lock (_lock)
        {
            notes = _notes.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
            files = _received.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
            foreach (var channel in _channels)
                channel.Writer.TryWrite($"{{\"event\":\"arrived\",\"notes\":{notes},\"files\":{files}}}");
        }
    }
    /// <summary>The token from the cookie or the Bearer header (never the query string).</summary>
    private bool Authorized(HttpContext context)
    {
        var token = context.Request.Cookies["morfa_token"];
        if (string.IsNullOrEmpty(token) && context.Request.Headers.Authorization.ToString() is { } header
            && header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            token = header["Bearer ".Length..];
        return _session.IsValidToken(token);
    }

    private static CookieOptions Cookie(bool secure) => new()
    {
        HttpOnly = true,
        SameSite = SameSiteMode.Strict,
        Secure = secure,
        Path = "/",
    };

    /// <summary>The first private address to listen on, or null.</summary>
    internal static IPAddress? PrivateAddress()
    {
        var candidates = new List<IPAddress>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                continue;
            foreach (var unicast in nic.GetIPProperties().UnicastAddresses)
            {
                if (unicast.Address.AddressFamily != AddressFamily.InterNetwork && unicast.Address.AddressFamily != AddressFamily.InterNetworkV6)
                    continue;
                if (unicast.Address.AddressFamily == AddressFamily.InterNetworkV6
                    && unicast.Address.ScopeId != 0 && unicast.Address.IsIPv6LinkLocal is false)
                    continue;
                if (IsPrivate(unicast.Address))
                    candidates.Add(unicast.Address);
            }
        }
        // A real LAN address first, then IPv4 over IPv6, then link-local.
        return candidates
            .OrderBy(a => a.IsIPv6LinkLocal ? 3 : a.AddressFamily == AddressFamily.InterNetwork ? 1 : 2)
            .FirstOrDefault();
    }

    /// <summary>True for RFC 1918 IPv4, IPv6 ULA (fc00::/7) and link-local addresses.</summary>
    public static bool IsPrivate(IPAddress address)
    {
        if (address.IsIPv6LinkLocal)
            return true;
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var bytes = address.GetAddressBytes();
            return (bytes[0] & 0xFE) == 0xFC; // fc00::/7
        }
        var v4 = address.GetAddressBytes();
        return v4[0] == 10
            || (v4[0] == 172 && v4[1] is >= 16 and <= 31)
            || (v4[0] == 192 && v4[1] == 168)
            || (v4[0] == 169 && v4[1] == 254);
    }

    public async Task StopAsync()
    {
        if (_app is { } app)
        {
            _app = null;
            await app.StopAsync(TimeSpan.FromSeconds(5));
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is { } app)
        {
            _app = null;
            await app.StopAsync(TimeSpan.FromSeconds(5));
            await app.DisposeAsync();
        }
    }

    /// <summary>The page without a token: type the PIN shown on the desktop.</summary>
    private const string PairingPage = """
        <!doctype html><html lang="en"><head><meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1"><title>Morfa Connect</title>
        <style>body{font-family:system-ui,sans-serif;margin:2rem;max-width:28rem}input,button{font-size:1.2rem;padding:.6rem;margin:.3rem 0;width:100%;box-sizing:border-box}button{background:#0EA5A4;color:#fff;border:0;border-radius:.5rem}</style>
        </head><body><h1>Morfa Connect</h1>
        <form method="post" action="/api/pin">
          <label>PIN from the computer <input name="pin" inputmode="numeric" pattern="[0-9]{6}" maxlength="6" required></label>
          <label>This phone's name <input name="name" value="Phone" maxlength="64"></label>
          <button type="submit">Connect</button>
        </form></body></html>
        """;

    /// <summary>The paired page: notes and file sending.</summary>
    private const string MobilePage = """
        <!doctype html><html lang="en"><head><meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1"><title>Morfa Connect</title>
        <style>body{font-family:system-ui,sans-serif;margin:2rem;max-width:28rem}textarea,input,button{font-size:1.1rem;padding:.6rem;margin:.3rem 0;width:100%;box-sizing:border-box}button{background:#0EA5A4;color:#fff;border:0;border-radius:.5rem}li{margin:.3rem 0}</style>
        </head><body><h1>Morfa Connect</h1>
        <h2>Notes</h2>
        <form id="note"><textarea name="text" rows="3" placeholder="Type a note for the computer"></textarea><button>Send note</button></form>
        <ul id="notes"></ul>
        <h2>Files</h2>
        <form id="file"><input type="file" name="file"><button>Send file</button></form>
        <p id="status"></p>
        <script>
        const status = document.getElementById('status');
        async function notes() {
          const response = await fetch('/api/notes');
          if (!response.ok) return;
          const list = await response.json();
          document.getElementById('notes').innerHTML = list.map(n => '<li></li>').join('');
          [...document.querySelectorAll('#notes li')].forEach((li, i) => li.textContent = list[i]);
        }
        document.getElementById('note').onsubmit = async e => {
          e.preventDefault();
          const body = new FormData(e.target);
          const response = await fetch('/api/notes', { method: 'POST', body });
          status.textContent = response.ok ? 'Note sent.' : 'The note could not be sent.';
          e.target.reset(); notes();
        };
        document.getElementById('file').onsubmit = async e => {
          e.preventDefault();
          const body = new FormData(e.target);
          const response = await fetch('/api/files', { method: 'POST', body });
          status.textContent = response.ok ? 'File sent.' : 'The file could not be sent (too large?).';
          e.target.reset();
        };
        notes();
        // The computer pushes when a note or a file arrives; polling stays as the fallback.
        try { const ws = new WebSocket(`ws://${location.host}/ws`); ws.onmessage = () => notes(); } catch (e) {}
        </script></body></html>
        """;
}
