using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using PcMonitor.Controls;
using PcMonitor.Core.Gpu;
using PcMonitor.Core.Testing;

namespace PcMonitor.Core;

/// <summary>
/// Режим командной строки: бенчмарк GPU (--gpu-bench). Открывает окно нагрузки
/// в духе GPU, измеряет частоту кадров, проверяет артефакты и пишет отчёт.
/// С ключом --d3d работает движок Direct3D 11 без вертикальной синхронизации.
/// </summary>
internal static class GpuBenchmarkCli
{
    public static int Run(string[] args)
    {
        ConsoleHelper.Attach();

        if (args.Contains("--d3d"))
            return RunDirect3D(args);

        if (args.Any(a => a is "--help" or "-h" or "/?"))
        {
            Console.WriteLine(LocalizationManager.Get(LocalizationKeys.GpuBenchHelp));
            return 0;
        }

        int seconds = Math.Clamp(GetInt(args, "--seconds", 30), 5, 3600);
        int load = Math.Clamp(GetInt(args, "--load", 8), 1, 12);
        string outPath = GetValue(args, "--out")
                         ?? Path.Combine(AppSettings.ReportsDirectory, "gpu-benchmark.txt");

        Console.WriteLine(LocalizationManager.Format(LocalizationKeys.GpuBenchStart, null, seconds, load));

        var settings = new AppSettings();
        using var service = new MonitorService { Interval = TimeSpan.FromSeconds(1) };

        double maxTemperature = 0, maxPower = 0, maxClock = 0;
        double temperatureSum = 0;
        int temperatureSamples = 0;

        service.SnapshotReady += (readings, _) =>
        {
            var rows = readings.Select(r => new SensorRow(r, settings)).ToList();
            double? temperature = MetricCatalog.Find(MetricCatalog.GpuTemperature)?.Resolve(rows);
            double? power = MetricCatalog.Find(MetricCatalog.GpuPower)?.Resolve(rows);
            double? clock = MetricCatalog.Find(MetricCatalog.GpuClock)?.Resolve(rows);

            if (temperature.HasValue)
            {
                maxTemperature = Math.Max(maxTemperature, temperature.Value);
                temperatureSum += temperature.Value;
                temperatureSamples++;
            }

            if (power.HasValue) maxPower = Math.Max(maxPower, power.Value);
            if (clock.HasValue) maxClock = Math.Max(maxClock, clock.Value);
        };

        service.Start();

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var surface = new GpuStressSurface { LoadLevel = load };
        var window = new Window
        {
            Title = LocalizationManager.Get(LocalizationKeys.GpuBenchWindowTitle),
            Width = 1100,
            Height = 720,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Background = Brushes.Black,
            Content = surface,
        };

        window.Show();

        var samples = new List<double>();
        byte[]? golden = null;
        long artifacts = 0;
        DateTime deadline = DateTime.UtcNow.AddSeconds(seconds);

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (_, _) =>
        {
            if (surface.Fps > 0) samples.Add(surface.Fps);
            if (golden is null && samples.Count >= 6) golden = surface.CaptureDeterministicFrame();

            if (DateTime.UtcNow < deadline) return;

            timer.Stop();
            if (golden is not null)
                artifacts = RustBenchmarkPolicyBridge.CountDifferentRgbaPixels(golden, surface.CaptureDeterministicFrame());
            window.Close();
            app.Shutdown();
        };

        timer.Start();
        app.Run();
        service.Stop();

        double average = samples.Count > 0 ? samples.Average() : 0;
        double minimum = samples.Count > 0 ? samples.Min() : 0;
        double maximum = samples.Count > 0 ? samples.Max() : 0;
        int score = RustBenchmarkPolicyBridge.GpuFrameRateScore(average);
        string verdict = artifacts == 0
            ? LocalizationManager.Get(LocalizationKeys.GpuBenchNoArtifacts)
            : LocalizationManager.Format(LocalizationKeys.GpuBenchArtifactCount, null, artifacts);

        var report = new StringBuilder();
        report.AppendLine(LocalizationManager.Get(LocalizationKeys.GpuBenchTitle));
        report.AppendLine(new string('=', 70));
        report.AppendLine(LocalizationManager.Format(LocalizationKeys.GpuBenchDate, null,
            LocalizationManager.FormatDateTime(DateTime.Now)));
        report.AppendLine(LocalizationManager.Format(LocalizationKeys.GpuBenchDuration, null, seconds, load));
        report.AppendLine(LocalizationManager.Format(LocalizationKeys.GpuBenchFps, null, average, minimum, maximum));
        report.AppendLine(LocalizationManager.Format(LocalizationKeys.GpuBenchScore, null, score));
        double averageTemperature = temperatureSamples > 0 ? temperatureSum / temperatureSamples : 0;
        report.AppendLine(LocalizationManager.Format(LocalizationKeys.GpuBenchTemperature, null,
            maxTemperature, averageTemperature));
        report.AppendLine(LocalizationManager.Format(LocalizationKeys.GpuBenchPower, null, maxPower));
        report.AppendLine(LocalizationManager.Format(LocalizationKeys.GpuBenchClock, null, maxClock));
        report.AppendLine(LocalizationManager.Format(LocalizationKeys.GpuBenchFrameCheck, null, verdict));
        report.AppendLine();
        report.AppendLine(LocalizationManager.Get(LocalizationKeys.GpuBenchHistory));

        string text = report.ToString();
        Console.WriteLine(text);

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
            File.WriteAllText(outPath, text, new UTF8Encoding(false));
            Console.WriteLine(LocalizationManager.Format(LocalizationKeys.GpuBenchReportSaved, null, outPath));
        }
        catch (Exception ex)
        {
            Console.WriteLine(LocalizationManager.Format(LocalizationKeys.GpuBenchReportSaveFailed, null, ex.Message));
            return 3;
        }

        return 0;
    }

    private static int GetInt(string[] args, string name, int fallback)
    {
        string? raw = GetValue(args, name);
        return raw is not null && int.TryParse(raw, out int value) ? value : fallback;
    }

    /// <summary>
    /// Бенчмарк на Direct3D 11: рендер только в offscreen-текстуры, без swap chain,
    /// поэтому результат не зависит от частоты обновления монитора.
    /// </summary>
    private static int RunDirect3D(string[] args)
    {
        GpuPreset preset = ParsePreset(GetValue(args, "--preset"));
        int seconds = Math.Clamp(GetInt(args, "--seconds", 8), 3, 120);
        string outPath = GetValue(args, "--out")
                         ?? Path.Combine(AppSettings.ReportsDirectory, "gpu-d3d-benchmark.txt");

        var builder = new StringBuilder();
        var results = new List<GpuTestResult>();

        try
        {
            using var engine = new GpuEngine(0);
            Console.WriteLine(LocalizationManager.Format(LocalizationKeys.GpuBenchAdapter, null, engine.Adapter.Name, engine.Adapter.MemoryText));
            string renderer = LocalizationManager.Get(engine.UsedSoftwareRenderer
                ? LocalizationKeys.GpuBenchRendererSoftware
                : LocalizationKeys.GpuBenchRendererHardware);
            Console.WriteLine(LocalizationManager.Format(LocalizationKeys.GpuBenchDevice, null,
                $"{renderer} — {LocalizationManager.T(engine.DeviceDiagnostics)}"));

            var progress = new Progress<GpuTestProgress>(p =>
                Console.WriteLine(LocalizationManager.Format(LocalizationKeys.GpuBenchProgress, null,
                    LocalizationManager.T(p.Stage), p.Percent, p.Value,
                    LocalizationManager.T(p.ValueUnit), LocalizationManager.T(p.Status))));

            // Сначала проверка стабильности на самой тяжёлой сцене.
            Console.WriteLine(LocalizationManager.Get(LocalizationKeys.GpuBenchStability));
            long errors = engine.RunArtifactCheck("raymarch", preset, checks: 6,
                TimeSpan.FromSeconds(20), null, CancellationToken.None);

            Console.WriteLine(LocalizationManager.Format(LocalizationKeys.GpuBenchDirectStart, null, GetPresetLabel(preset), seconds));
            GpuTestResult summary = engine.RunBenchmark(preset, TimeSpan.FromSeconds(seconds), progress, CancellationToken.None);

            foreach (string scene in GpuEngine.Scenes.Select(s => s.Name))
            {
                GpuTestResult result = engine.RunRasterTest(scene, preset, TimeSpan.FromSeconds(seconds), null, CancellationToken.None);
                results.Add(result);
            }

            builder.AppendLine(LocalizationManager.Get(LocalizationKeys.GpuBenchDirectTitle));
            builder.AppendLine(new string('=', 90));
            builder.AppendLine(LocalizationManager.Format(LocalizationKeys.GpuBenchDate, null, LocalizationManager.FormatDateTime(DateTime.Now)));
            builder.AppendLine(LocalizationManager.Format(LocalizationKeys.GpuBenchAdapter, null, engine.Adapter.Name, engine.Adapter.MemoryText));
            builder.AppendLine(LocalizationManager.Format(LocalizationKeys.GpuBenchDevice, null,
                LocalizationManager.Get(engine.UsedSoftwareRenderer
                    ? LocalizationKeys.GpuBenchRendererSoftware
                    : LocalizationKeys.GpuBenchRendererHardware)));
            builder.AppendLine(LocalizationManager.Format(LocalizationKeys.GpuBenchPreset, null, GetPresetLabel(preset), seconds));
            builder.AppendLine(LocalizationManager.Format(LocalizationKeys.GpuBenchStableResult, null, errors));
            builder.AppendLine();
            builder.AppendLine(LocalizationManager.Format(LocalizationKeys.GpuBenchSceneHeader, null,
                LocalizationManager.Get(LocalizationKeys.GpuBenchScene),
                LocalizationManager.Get(LocalizationKeys.GpuBenchResolution),
                LocalizationManager.Get(LocalizationKeys.GpuBenchAverageFps),
                LocalizationManager.Get(LocalizationKeys.GpuBenchHeaderMinimum),
                LocalizationManager.Get(LocalizationKeys.GpuBenchHeaderMaximum),
                LocalizationManager.Get(LocalizationKeys.GpuBenchHeaderScore)));
            builder.AppendLine(new string('-', 90));

            foreach (GpuTestResult result in results)
            {
                builder.AppendLine($"{LocalizationManager.T(result.TestName),-34}{result.ResolutionText,14}{result.AverageFps,14:0.0}" +
                                   $"{result.MinimumFps,12:0.0}{result.MaximumFps,12:0.0}{result.Score,10}");
            }

            builder.AppendLine();
            builder.AppendLine(LocalizationManager.Format(LocalizationKeys.GpuBenchFinalScore, null, summary.Score));
            builder.AppendLine(LocalizationManager.Format(LocalizationKeys.GpuBenchSummaryFps, null, summary.AverageFps, summary.MinimumFps, summary.MaximumFps));
            builder.AppendLine(LocalizationManager.Format(
                LocalizationKeys.GpuBenchFrames, null, summary.Frames, summary.Duration));
            builder.AppendLine();
            builder.AppendLine(LocalizationManager.Get(LocalizationKeys.GpuBenchNote1));
            builder.AppendLine(LocalizationManager.Get(LocalizationKeys.GpuBenchNote2));
        }
        catch (Exception ex)
        {
            Console.WriteLine(LocalizationManager.Format(LocalizationKeys.GpuBenchD3DError, null, ex.Message));
            builder.AppendLine(LocalizationManager.Format(LocalizationKeys.GpuBenchD3DError, null, ex.Message));
            return 3;
        }

        string text = builder.ToString();
        Console.WriteLine();
        Console.WriteLine(text);

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
            File.WriteAllText(outPath, text, new UTF8Encoding(false));
            Console.WriteLine(LocalizationManager.Format(LocalizationKeys.GpuBenchReportSaved, null, outPath));
        }
        catch (Exception ex)
        {
            Console.WriteLine(LocalizationManager.Format(LocalizationKeys.GpuBenchReportSaveFailed, null, ex.Message));
        }

        return 0;
    }

    private static string GetPresetLabel(GpuPreset preset) => LocalizationManager.Get(preset switch
    {
        GpuPreset.Low => LocalizationKeys.GpuBenchPresetLow,
        GpuPreset.Medium => LocalizationKeys.GpuBenchPresetMedium,
        GpuPreset.High => LocalizationKeys.GpuBenchPresetHigh,
        _ => LocalizationKeys.GpuBenchPresetExtreme,
    });

    private static GpuPreset ParsePreset(string? value) => value?.ToLowerInvariant() switch
    {
        "low" or "низкий" => GpuPreset.Low,
        "high" or "высокий" => GpuPreset.High,
        "extreme" or "максимум" => GpuPreset.Extreme,
        _ => GpuPreset.Medium,
    };

    private static string? GetValue(string[] args, string name)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
        }

        return null;
    }
}
