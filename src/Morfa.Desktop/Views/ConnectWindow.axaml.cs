using Avalonia.Controls;
using Morfa.Desktop.Services;
using Morfa.Desktop.ViewModels;

namespace Morfa.Desktop.Views;

public partial class ConnectWindow : Window
{
    public ConnectWindow()
    {
        InitializeComponent();
        Motion.Track(this);
    }

    protected override void OnClosed(EventArgs e)
    {
        if (DataContext is ConnectViewModel vm)
            vm.Dispose();
        base.OnClosed(e);
    }
}
