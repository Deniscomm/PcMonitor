using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using PcMonitor.Core;
using PcMonitor.Core.Diagnostics;

namespace PcMonitor;

public partial class App : Application
{
    private readonly Stopwatch _sessionTimer = Stopwatch.StartNew();

    protected override void OnStartup(StartupEventArgs e)
    {
        StartupDiagnostics.Begin();
        StartupDiagnostics.Mark("app.startup.begin");
        base.OnStartup(e);
        AppSettings settings = AppSettings.Load();
        LocalizationManager.SetLanguage(settings.Language);
        ApplicationLog.Initialize();
        ApplicationLog.ObserveSettings(settings);
        string version = typeof(App).Assembly.GetName().Version?.ToString() ?? "unknown";
        ApplicationLog.Information(LocalizationKeys.LogApplicationStarted, version, Environment.OSVersion.VersionString, settings.Language);
        _ = Task.Run(() =>
        {
            StartupHardwareSnapshot hardware = StartupHardwareCollector.Collect();
            ApplicationLog.Information(
                LocalizationKeys.LogHardwareInventory,
                hardware.CpuModel,
                hardware.GpuModels,
                hardware.InstalledRam,
                hardware.GpuDrivers,
                hardware.WindowsRelease,
                hardware.WindowsBuild,
                hardware.WindowsVersion);
        });
        StartupDiagnostics.Mark("wpf.application.initialized");
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        var window = new MainWindow();
        StartupDiagnostics.Mark("mainwindow.constructed");
        MainWindow = window;
        window.Show();
        StartupDiagnostics.Mark("window.show.called");
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        ApplicationLog.Error(LocalizationKeys.LogDispatcherFailure, e.Exception);
        MessageBox.Show(
            "Непредвиденная ошибка приложения:\n\n" + e.Exception.Message,
            "Мониторинг ПК",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }

    private void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception exception)
            ApplicationLog.Fatal(LocalizationKeys.LogUnhandledFailure, exception);
        else
            ApplicationLog.Fatal(
                LocalizationKeys.LogUnhandledFailure,
                new Exception(e.ExceptionObject?.ToString() ?? "Unknown failure"));
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e) =>
        ApplicationLog.Error(LocalizationKeys.LogBackgroundFailure, e.Exception.GetBaseException());

    protected override void OnExit(ExitEventArgs e)
    {
        ApplicationLog.EndSession(LocalizationKeys.LogExitNormal, _sessionTimer.Elapsed);
        base.OnExit(e);
    }
}
