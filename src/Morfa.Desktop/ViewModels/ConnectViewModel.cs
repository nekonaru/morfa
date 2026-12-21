// The Connect window: starts the local server, shows the address and the PIN (which changes every 30 seconds), the
// paired phones with a Disconnect each, and the notes and files they sent.

using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Morfa.Desktop.Services.Connect;
using Morfa.Domain.Connect;
using Morfa.Domain.Localization;
using Morfa.Domain.Settings;

namespace Morfa.Desktop.ViewModels;

public sealed partial class ConnectViewModel : ObservableObject, IDisposable
{
    private readonly ConnectSession _session = new();
    private readonly ConnectServer _server;
    private readonly ILocalizer _loc;
    private readonly DispatcherTimer _clock;

    public ConnectViewModel(ILocalizer loc, string sharedFolder)
    {
        _loc = loc;
        _server = new ConnectServer(_session, sharedFolder);
        _server.Arrived += OnArrived;
        _clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _clock.Tick += (_, _) =>
        {
            Pin = _session.Pin;
            RefreshQr();
        };
        Pin = _session.Pin;
    }

    [ObservableProperty] private bool _running;
    [ObservableProperty] private string _address = "";
    [ObservableProperty] private string _pin = "";
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private bool _hasDevices;
    [ObservableProperty] private bool _hasNotes;

    /// <summary>The pairing link as a QR code the phone camera opens, or null when stopped.</summary>
    [ObservableProperty] private Bitmap? _qrCode;

    private string? _qrSecret;

    public ObservableCollection<ConnectDevice> Devices { get; } = [];
    public ObservableCollection<string> Notes { get; } = [];

    /// <summary>Starts the server (on the first private address) or stops it.</summary>
    [RelayCommand]
    public async Task ToggleAsync()
    {
        if (Running)
        {
            await _server.StopAsync();
            _clock.Stop();
            Running = false;
            Address = "";
            QrCode = null;
            _qrSecret = null;
            Status = _loc["connect.stopped"];
            return;
        }
        Status = _loc["connect.starting"];
        if (!await _server.StartAsync(CancellationToken.None))
        {
            Status = _loc["connect.no_network"];
            return;
        }
        Address = _server.Address?.ToString() ?? "";
        Running = true;
        _clock.Start();
        Status = _loc["connect.running"];
        Refresh();
        RefreshQr();
    }

    /// <summary>The QR of the current pairing link (the secret pairs once, so it is remade after each pairing).</summary>
    private void RefreshQr()
    {
        if (!Running || _server.Address is not { } address || _qrSecret == _session.PairingSecret)
            return;
        _qrSecret = _session.PairingSecret;
        using var generator = new QRCoder.QRCodeGenerator();
        using var data = generator.CreateQrCode($"{address}mobile/{_qrSecret}", QRCoder.QRCodeGenerator.ECCLevel.M);
        var png = new QRCoder.PngByteQRCode(data).GetGraphic(8);
        using var stream = new MemoryStream(png);
        QrCode = new Bitmap(stream);
    }

    [RelayCommand]
    private void Revoke(ConnectDevice device)
    {
        _session.Revoke(device.Id);
        Refresh();
    }

    private void OnArrived(object? sender, EventArgs e) => Dispatcher.UIThread.Post(Refresh);

    private void Refresh()
    {
        Devices.Clear();
        foreach (var device in _session.Devices)
            Devices.Add(device);
        HasDevices = Devices.Count > 0;
        Notes.Clear();
        foreach (var note in _server.Notes)
            Notes.Add(note);
        HasNotes = Notes.Count > 0;
    }

    public void Dispose()
    {
        _clock.Stop();
        _server.Arrived -= OnArrived;
        QrCode?.Dispose();
        _ = _server.DisposeAsync();
    }
}
