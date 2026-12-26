// Connect session: pairing by the QR secret or the PIN, lockout, device tokens, quotas and neutral storage names.
// No sockets here: the server around it is a thin layer over these rules.

using Morfa.Domain.Connect;

namespace Morfa.Domain.Tests;

public class ConnectSessionTests
{
    private sealed class FakeTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public void Advance(TimeSpan by) => Now += by;
    }

    [Fact]
    public void The_QR_secret_pairs_once_and_then_changes()
    {
        var session = new ConnectSession();
        var secret = session.PairingSecret;

        var device = session.TryPairWithSecret(secret, "Pixel");

        Assert.NotNull(device);
        Assert.NotEqual(secret, session.PairingSecret);
        Assert.Null(session.TryPairWithSecret(secret, "Other")); // used already
        Assert.Single(session.Devices);
    }

    [Fact]
    public void A_wrong_secret_pairs_nothing()
    {
        var session = new ConnectSession();
        Assert.Null(session.TryPairWithSecret("00", "Pixel"));
        Assert.Empty(session.Devices);
    }

    [Fact]
    public void The_PIN_pairs_and_rotates_with_its_window()
    {
        var time = new FakeTime();
        var session = new ConnectSession(time);
        var pin = session.Pin;

        Assert.Equal(pin, session.Pin);
        Assert.Equal(PairingResult.Paired, session.TryPairWithPin(pin, "192.168.1.5", "Phone", out var device));
        Assert.NotNull(device);
        time.Advance(ConnectSession.PinLifetime);
        Assert.NotEqual(pin, session.Pin);
        // The previous window is still accepted: a PIN read just before the rotation is still being typed.
        Assert.Equal(PairingResult.Paired, session.TryPairWithPin(pin, "192.168.1.5", "Phone", out _));
        time.Advance(ConnectSession.PinLifetime);
        Assert.Equal(PairingResult.WrongPin, session.TryPairWithPin(pin, "192.168.1.5", "Phone", out _));
    }

    [Fact]
    public void Five_wrong_PINs_lock_the_address_out_for_two_minutes()
    {
        var time = new FakeTime();
        var session = new ConnectSession(time);
        for (var i = 0; i < ConnectSession.MaxPinAttempts; i++)
            Assert.Equal(PairingResult.WrongPin, session.TryPairWithPin("000000", "10.0.0.9", "Phone", out _));
        Assert.Equal(PairingResult.LockedOut, session.TryPairWithPin(session.Pin, "10.0.0.9", "Phone", out _));
        // Another address is unaffected.
        Assert.Equal(PairingResult.Paired, session.TryPairWithPin(session.Pin, "10.0.0.10", "Phone 2", out _));
        time.Advance(ConnectSession.Lockout);
        Assert.Equal(PairingResult.Paired, session.TryPairWithPin(session.Pin, "10.0.0.9", "Phone", out _));
    }

    [Fact]
    public void Parallel_guesses_count_one_by_one()
    {
        var time = new FakeTime();
        var session = new ConnectSession(time);
        var results = new System.Collections.Concurrent.ConcurrentBag<PairingResult>();
        // Twenty wrong guesses at once from one address: the lockout must still come after five.
        Parallel.For(0, 20, i => results.Add(session.TryPairWithPin("000000", "10.0.0.9", $"Phone {i}", out _)));

        Assert.Equal(PairingResult.LockedOut, session.TryPairWithPin(session.Pin, "10.0.0.9", "Phone", out _));
        Assert.True(results.Count(r => r == PairingResult.WrongPin) <= ConnectSession.MaxPinAttempts, string.Join(",", results));
    }

    [Fact]
    public void The_QR_secret_pairs_only_one_of_two_parallel_requests()
    {
        var session = new ConnectSession();
        var secret = session.PairingSecret;
        var devices = new System.Collections.Concurrent.ConcurrentBag<string?>();
        Parallel.For(0, 8, i => devices.Add(session.TryPairWithSecret(secret, $"Phone {i}")?.Id));

        Assert.Single(devices, d => d is not null);
    }

    [Fact]
    public void A_folder_that_already_holds_files_counts_against_the_quota()
    {
        var session = new ConnectSession();
        session.PrimeUsedSpace(ConnectSession.MaxFolderBytes - 100);
        Assert.True(session.ReserveSpace(50));
        Assert.False(session.ReserveSpace(100));
    }

    [Fact]
    public void An_IPv6_address_is_limited_by_its_64()
    {
        Assert.Equal("10.0.0.9", ConnectSession.KeyOf("10.0.0.9"));
        Assert.Equal(ConnectSession.KeyOf("2001:db8:1:2:aaaa::1"), ConnectSession.KeyOf("2001:db8:1:2:bbbb::9"));
        Assert.NotEqual(ConnectSession.KeyOf("2001:db8:1:2::1"), ConnectSession.KeyOf("2001:db8:1:3::1"));
    }

    [Fact]
    public void A_token_works_until_its_device_is_revoked()
    {
        var session = new ConnectSession();
        var device = session.TryPairWithSecret(session.PairingSecret, "Pixel")!;

        Assert.True(session.IsValidToken(device.Token));
        Assert.False(session.IsValidToken("nope"));
        Assert.False(session.IsValidToken(null));
        Assert.True(session.Revoke(device.Id));
        Assert.False(session.IsValidToken(device.Token));
    }

    [Fact]
    public void Pairing_again_from_the_same_phone_replaces_its_token()
    {
        var session = new ConnectSession();
        var first = session.TryPairWithSecret(session.PairingSecret, "Pixel")!;
        var second = session.TryPairWithSecret(session.PairingSecret, "Pixel")!;

        Assert.Single(session.Devices);
        Assert.NotEqual(first.Token, second.Token);
        Assert.False(session.IsValidToken(first.Token));
        Assert.True(session.IsValidToken(second.Token));
    }

    [Fact]
    public void The_shared_folder_keeps_its_quota()
    {
        var session = new ConnectSession();
        Assert.True(session.ReserveSpace(ConnectSession.MaxFolderBytes - 10));
        Assert.False(session.ReserveSpace(20));
        Assert.True(session.ReserveSpace(10));
        session.ReleaseSpace(10);
        Assert.Equal(ConnectSession.MaxFolderBytes - 10, session.UsedSpace);
    }

    [Theory]
    [InlineData("photo.png", true)]
    [InlineData("a.PDF", true)]
    [InlineData("song.mp3", true)]
    [InlineData("setup.exe", false)]
    [InlineData("shortcut.url", false)]
    [InlineData("script.ps1", false)]
    [InlineData("noextension", false)]
    public void Only_safe_extensions_open_directly(string name, bool safe) =>
        Assert.Equal(safe, ConnectSession.IsSafeExtension(Path.GetExtension(name)));

    [Fact]
    public void Risky_received_files_get_a_neutral_name()
    {
        Assert.Equal("abc123.png", ConnectSession.StoredName("abc123", "holiday.png"));
        Assert.Equal("abc123.bin", ConnectSession.StoredName("abc123", "invoice.scf"));
        Assert.Equal("abc123.bin", ConnectSession.StoredName("abc123", "no extension"));
    }
}
