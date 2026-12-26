// The security core of Connect (the local-network bridge to a phone), with no UI and no sockets:
// - a single-use pairing secret for the QR code, consumed on first use;
// - a 6-digit PIN derived from a per-session key and a 30-second window, so it refreshes itself while the previous
//   window stays valid for one more window (a PIN read just before the rotation is still being typed), with five
//   attempts per client address and a two-minute lockout after that;
// - one random device token per paired phone, revocable from the desktop at any time;
// - the shared folder's quota, reserved before writing;
// - the extension allowlist and the neutral name given to files of other types, so a received .scf or .url can
//   never make Explorer fetch something.
// Comparisons of secrets and PINs are constant time.

using System.Security.Cryptography;
using System.Text;

namespace Morfa.Domain.Connect;

/// <summary>One paired phone.</summary>
public sealed record ConnectDevice(string Id, string Name, string Token, DateTimeOffset PairedAt);

/// <summary>How a PIN pairing ended.</summary>
public enum PairingResult
{
    Paired,
    WrongPin,
    LockedOut,
}

public sealed class ConnectSession
{
    /// <summary>Most phones paired at once; a device is revoked before another is added.</summary>
    public const int MaxDevices = 16;

    /// <summary>Largest file received.</summary>
    public const long MaxFileBytes = 500L * 1024 * 1024;

    /// <summary>Space the shared folder may hold together.</summary>
    public const long MaxFolderBytes = 2L * 1024 * 1024 * 1024;

    /// <summary>A PIN lives for one window of this length.</summary>
    public static readonly TimeSpan PinLifetime = TimeSpan.FromSeconds(30);

    /// <summary>After too many wrong PINs an address waits this long.</summary>
    public static readonly TimeSpan Lockout = TimeSpan.FromMinutes(2);

    /// <summary>Wrong PINs allowed per address before the lockout.</summary>
    public const int MaxPinAttempts = 5;

    /// <summary>
    /// Extensions opened directly after receiving them: pictures, PDF, plain text, audio and video. Anything else is
    /// revealed in the file manager instead of being run.
    /// </summary>
    private static readonly HashSet<string> SafeExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "png", "jpg", "jpeg", "gif", "webp", "bmp", "tif", "tiff", "avif", "heic",
        "pdf", "txt", "md", "log", "csv", "json",
        "mp3", "m4a", "wav", "flac", "ogg", "opus",
        "mp4", "m4v", "mkv", "webm", "mov", "avi",
    };

    private readonly TimeProvider _time;
    /// <summary>Guards the devices, the attempts and the pairing secret: Kestrel serves requests on many threads.</summary>
    private readonly object _sync = new();
    private readonly byte[] _pinKey = RandomNumberGenerator.GetBytes(32);
    private readonly Dictionary<string, ConnectDevice> _devices = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (int Attempts, DateTimeOffset Until)> _attempts = new(StringComparer.Ordinal);
    private string _secret;
    private long _used;

    public ConnectSession(TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _secret = NewSecret();
    }

    /// <summary>The single-use secret of the QR code; a new one after each pairing.</summary>
    public string PairingSecret
    {
        get { lock (_sync) return _secret; }
    }

    /// <summary>The PIN of the current window (it changes every <see cref="PinLifetime"/>).</summary>
    public string Pin => PinForWindow(CurrentWindow());

    private long CurrentWindow() => _time.GetUtcNow().ToUnixTimeSeconds() / (long)PinLifetime.TotalSeconds;

    private string PinForWindow(long window)
    {
        var hash = HMACSHA256.HashData(_pinKey, BitConverter.GetBytes(window));
        var value = ((int)(BitConverter.ToUInt32(hash) & 0x7FFFFFFF)) % 1_000_000;
        return value.ToString("000000", System.Globalization.CultureInfo.InvariantCulture);
    }

    public IReadOnlyCollection<ConnectDevice> Devices
    {
        get { lock (_sync) return [.. _devices.Values]; }
    }

    /// <summary>Space the shared folder holds now, in bytes.</summary>
    public long UsedSpace => Interlocked.Read(ref _used);

    /// <summary>
    /// Pairs with the QR secret: only once per secret, and only while there is room for another device. A device
    /// takes the place of an older one of the same name.
    /// </summary>
    public ConnectDevice? TryPairWithSecret(string secret, string deviceName)
    {
        lock (_sync)
        {
            // Checked and rotated in one lock, so two requests can't both use the same secret.
            if (!FixedEquals(secret, _secret))
                return null;
            _secret = NewSecret();
            return AddLocked(deviceName);
        }
    }

    /// <summary>
    /// Pairs with the current PIN, or the previous window's (a PIN read just before the rotation must not die while
    /// it is typed). Five wrong tries from one address lock it out for <see cref="Lockout"/>; a right PIN clears
    /// the count.
    /// </summary>
    public PairingResult TryPairWithPin(string pin, string clientAddress, string deviceName, out ConnectDevice? device)
    {
        device = null;
        var key = KeyOf(clientAddress);
        var now = _time.GetUtcNow();
        lock (_sync)
        {
            // Entries of finished lockouts are dropped, so the table can't grow with every address ever tried.
            foreach (var stale in _attempts.Where(pair => pair.Value.Until != DateTimeOffset.MinValue && pair.Value.Until <= now)
                         .Select(pair => pair.Key).ToList())
                _attempts.Remove(stale);
            if (_attempts.TryGetValue(key, out var state) && state.Until > now)
                return PairingResult.LockedOut;
            var window = now.ToUnixTimeSeconds() / (long)PinLifetime.TotalSeconds;
            var pinOk = FixedEquals(pin, PinForWindow(window)) | FixedEquals(pin, PinForWindow(window - 1));
            if (!pinOk)
            {
                // The count adds up across calls, inside the lock: parallel guesses count one by one.
                var attempts = state.Attempts + 1;
                _attempts[key] = attempts >= MaxPinAttempts
                    ? (0, now + Lockout)
                    : (attempts, DateTimeOffset.MinValue);
                return PairingResult.WrongPin;
            }
            _attempts.Remove(key);
            device = AddLocked(deviceName);
            return device is null ? PairingResult.WrongPin : PairingResult.Paired;
        }
    }

    /// <summary>
    /// The key an address is limited by: itself for IPv4, its /64 for IPv6 (one client usually owns a whole /64, so
    /// counting per full address would give it 2^64 times five tries).
    /// </summary>
    internal static string KeyOf(string clientAddress)
    {
        if (clientAddress.Contains(':') && System.Net.IPAddress.TryParse(clientAddress, out var address)
            && address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
        {
            // The first 64 bits as hex: a readable key for the whole prefix.
            return Convert.ToHexString(address.GetAddressBytes(), 0, 8) + "/64";
        }
        return clientAddress;
    }

    private ConnectDevice? AddLocked(string deviceName)
    {
        // The same phone pairs again: the old token is dropped so the list stays short and no token lingers.
        var name = string.IsNullOrWhiteSpace(deviceName) ? "Phone" : deviceName.Trim()[..Math.Min(64, deviceName.Trim().Length)];
        foreach (var old in _devices.Values.Where(d => d.Name == name).ToList())
            _devices.Remove(old.Id);
        if (_devices.Count >= MaxDevices)
            return null;
        var device = new ConnectDevice(Guid.NewGuid().ToString("N")[..12], name,
            Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_'),
            _time.GetUtcNow());
        _devices[device.Id] = device;
        return device;
    }

    /// <summary>True when the token belongs to a paired device.</summary>
    public bool IsValidToken(string? token)
    {
        if (string.IsNullOrEmpty(token))
            return false;
        lock (_sync)
            return _devices.Values.Any(device => FixedEquals(token, device.Token));
    }

    /// <summary>Unpairs a device: its token stops working at once.</summary>
    public bool Revoke(string deviceId)
    {
        lock (_sync)
            return _devices.Remove(deviceId);
    }

    /// <summary>Reserves room in the shared folder before a file is written (a large one fails with false).</summary>
    public bool ReserveSpace(long bytes)
    {
        if (bytes < 0)
            return false;
        while (true)
        {
            var used = Interlocked.Read(ref _used);
            if (used + bytes > MaxFolderBytes)
                return false;
            if (Interlocked.CompareExchange(ref _used, used + bytes, used) == used)
                return true;
        }
    }

    /// <summary>Gives reserved room back (a failed write, or a file deleted).</summary>
    public void ReleaseSpace(long bytes) => Interlocked.Add(ref _used, -Math.Clamp(bytes, 0, MaxFolderBytes));

    /// <summary>Counts what the shared folder already holds, so the quota holds across sessions.</summary>
    public void PrimeUsedSpace(long bytes) =>
        Interlocked.Exchange(ref _used, Math.Clamp(bytes, 0, MaxFolderBytes));

    /// <summary>True for an extension that may be opened directly after receiving.</summary>
    public static bool IsSafeExtension(string extension) =>
        SafeExtensions.Contains(extension.TrimStart('.'));

    /// <summary>
    /// The name a received file is stored under: its own when the extension is safe, else a neutral
    /// <c>{id}.bin</c>, so Explorer never inspects a received <c>.scf</c>, <c>.url</c> or <c>.library-ms</c>. The
    /// original name stays in the session metadata.
    /// </summary>
    public static string StoredName(string id, string originalName) =>
        IsSafeExtension(Path.GetExtension(originalName)) ? id + Path.GetExtension(originalName).ToLowerInvariant() : id + ".bin";

    private static string NewSecret() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    /// <summary>Constant-time comparison of two secrets (length is not secret beyond the fixed sizes used here).</summary>
    private static bool FixedEquals(string? a, string b)
    {
        if (a is null)
            return false;
        var left = Encoding.UTF8.GetBytes(a);
        var right = Encoding.UTF8.GetBytes(b);
        return left.Length == right.Length && CryptographicOperations.FixedTimeEquals(left, right);
    }
}
