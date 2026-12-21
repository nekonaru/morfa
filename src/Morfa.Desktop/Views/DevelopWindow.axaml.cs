using Avalonia.Controls;
using Avalonia.Interactivity;
using Morfa.Desktop.Services;
using Morfa.Desktop.ViewModels;

namespace Morfa.Desktop.Views;

public partial class DevelopWindow : Window
{
    public DevelopWindow()
    {
        InitializeComponent();
        Motion.Track(this);
    }

    private async void OnOpened(object? sender, EventArgs e)
    {
        if (DataContext is DevelopViewModel vm)
            await vm.LoadAsync();
    }

    protected override void OnClosed(EventArgs e)
    {
        if (DataContext is DevelopViewModel vm)
            vm.Dispose();
        base.OnClosed(e);
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close();
}
