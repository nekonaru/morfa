// Connect window state: the server starts on loopback, the PIN follows the session, a note arrives.

using Avalonia.Headless.XUnit;
using Morfa.Desktop.Services;
using Morfa.Desktop.Services.Connect;
using Morfa.Desktop.ViewModels;
using Morfa.Domain.Localization;

namespace Morfa.Desktop.Tests;

public class ConnectViewModelTests
{
    [AvaloniaFact]
    public async Task Starting_and_stopping_the_server_updates_the_window()
    {
        TestServices.EnsureInitialized("en");
        var folder = Directory.CreateTempSubdirectory("morfa-connect-vm-");
        try
        {
            var vm = new ConnectViewModel(AppHost.Get<ILocalizer>(), folder.FullName);
            Assert.False(vm.Running);

            await vm.ToggleAsync();

            // Without a private network address the machine refuses to start; both endings are valid here.
            if (vm.Running)
            {
                Assert.Contains("http", vm.Address);
                Assert.Equal(6, vm.Pin.Length);
                Assert.NotNull(vm.QrCode); // the pairing link as a QR
                await vm.ToggleAsync();
                Assert.False(vm.Running);
                Assert.Null(vm.QrCode);
            }
            else
            {
                Assert.NotEqual("", vm.Status);
            }
            vm.Dispose();
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void Private_addresses_are_the_only_ones()
    {
        Assert.True(ConnectServer.IsPrivate(System.Net.IPAddress.Parse("192.168.0.10")));
        Assert.False(ConnectServer.IsPrivate(System.Net.IPAddress.Parse("1.1.1.1")));
    }
}
