using System.Windows;
using PcMonitor.Core;
using PcMonitor.Views;

namespace PcMonitor;

public partial class MainWindow
{
    private UpdatesWindow? _updatesWindow;

    private void InitializeUpdatesIndicator()
    {
        UpdatesIndicator.Visibility = RustVersionAcceptanceBridge.ShouldShowIndicator()
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void OpenUpdates_Click(object sender, RoutedEventArgs e)
    {
        RustVersionAcceptanceBridge.AcceptCurrentVersion();
        InitializeUpdatesIndicator();

        if (_updatesWindow is { IsLoaded: true } existing)
        {
            if (!existing.IsVisible) existing.Show();
            if (existing.WindowState == WindowState.Minimized)
                existing.WindowState = WindowState.Normal;
            existing.Activate();
            return;
        }

        var window = new UpdatesWindow(_settings.Language) { Owner = this };
        _updatesWindow = window;
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_updatesWindow, window))
                _updatesWindow = null;
        };
        window.Show();
    }

    private void CloseUpdatesWindow()
    {
        UpdatesWindow? window = _updatesWindow;
        _updatesWindow = null;
        window?.Close();
    }
}
