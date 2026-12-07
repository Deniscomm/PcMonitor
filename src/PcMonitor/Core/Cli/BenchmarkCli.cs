using System.IO;
using System.Text;

namespace PcMonitor.Core;

/// <summary>Режим командной строки: бенчмарки процессора, памяти и диска (--bench).</summary>
internal static class BenchmarkCli
{
    public static int Run(string[] args)
    {
        ConsoleHelper.Attach();

        if (args.Any(a => a is "--help" or "-h" or "/?"))
        {
            Console.WriteLine(LocalizationManager.Get(LocalizationKeys.BenchHelp));
            return 0;
        }

        bool cpu = args.Contains("--cpu") || !args.Any(a => a is "--cpu" or "--memory" or "--disk");
        bool memory = args.Contains("--memory") || !args.Any(a => a is "--cpu" or "--memory" or "--disk");
        bool disk = args.Contains("--disk") || !args.Any(a => a is "--cpu" or "--memory" or "--disk");
        int diskMb = Math.Clamp(GetInt(args, "--disk-mb", 512), 32, 8192);
        int memoryMb = Math.Clamp(GetInt(args, "--memory-mb", 512), 64, 4096);
        string outPath = GetValue(args, "--out")
                         ?? Path.Combine(AppSettings.ReportsDirectory, "benchmark-report.txt");

        var results = new List<BenchmarkResult>();
        using var cts = new CancellationTokenSource();
        string tempFile = BenchmarkSuite.CreateTempFile(
            string.IsNullOrWhiteSpace(AppSettings.Load().StressDiskPath) ? null : AppSettings.Load().StressDiskPath, "bench");

        try
        {
            if (cpu)
            {
                Console.WriteLine(LocalizationManager.Get(LocalizationKeys.BenchCpuSingle));
                results.Add(BenchmarkSuite.CpuSingle(TimeSpan.FromSeconds(5), cts.Token));
                Console.WriteLine(LocalizationManager.Get(LocalizationKeys.BenchCpuMulti));
                results.Add(BenchmarkSuite.CpuMulti(TimeSpan.FromSeconds(6), cts.Token));
            }

            if (memory)
            {
                Console.WriteLine(LocalizationManager.Format(LocalizationKeys.BenchMemoryBandwidth, null, memoryMb));
                results.Add(BenchmarkSuite.MemoryBandwidth(memoryMb, TimeSpan.FromSeconds(5), cts.Token));
                Console.WriteLine(LocalizationManager.Get(LocalizationKeys.BenchMemoryLatency));
                results.Add(BenchmarkSuite.MemoryLatency(Math.Min(memoryMb, 256), cts.Token));
            }

            if (disk)
            {
                Console.WriteLine(LocalizationManager.Format(LocalizationKeys.BenchDiskWrite, null, diskMb));
                results.Add(BenchmarkSuite.DiskSequentialWrite(tempFile, diskMb, cts.Token));
                Console.WriteLine(LocalizationManager.Get(LocalizationKeys.BenchDiskRead));
                results.Add(BenchmarkSuite.DiskSequentialRead(tempFile, diskMb, cts.Token));
                Console.WriteLine(LocalizationManager.Get(LocalizationKeys.BenchDiskRandomRead));
                results.Add(BenchmarkSuite.DiskRandom(tempFile, write: false, operations: 4000, cts.Token));
                Console.WriteLine(LocalizationManager.Get(LocalizationKeys.BenchDiskRandomWrite));
                results.Add(BenchmarkSuite.DiskRandom(tempFile, write: true, operations: 1500, cts.Token));
            }
        }
        finally
        {
            try
            {
                if (File.Exists(tempFile)) File.Delete(tempFile);
            }
            catch
            {
                // Файл мог остаться — не критично.
            }
        }

        var builder = new StringBuilder();
        builder.AppendLine(LocalizationManager.Get(LocalizationKeys.BenchReportTitle));
        builder.AppendLine(new string('=', 78));
        builder.AppendLine(LocalizationManager.Format(LocalizationKeys.BenchReportDate, null, LocalizationManager.FormatDateTime(DateTime.Now)));
        builder.AppendLine(LocalizationManager.Format(LocalizationKeys.BenchReportProcessor, null, Environment.ProcessorCount));
        builder.AppendLine();
        builder.AppendLine(LocalizationManager.Format(LocalizationKeys.BenchReportHeader, null, LocalizationManager.Get(LocalizationKeys.BenchTableTest), LocalizationManager.Get(LocalizationKeys.BenchTableValue), LocalizationManager.Get(LocalizationKeys.BenchTableUnit), LocalizationManager.Get(LocalizationKeys.BenchTableScore)));
        builder.AppendLine(new string('-', 78));

        foreach (BenchmarkResult result in results)
            builder.AppendLine($"{result.Name,-42}{result.ValueText,14}{result.Unit,10}{result.Score,8}");

        builder.AppendLine();
        foreach (BenchmarkResult result in results)
            builder.AppendLine($"  {result.Name}: {result.Details}");

        string text = builder.ToString();
        Console.WriteLine(text);

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
            File.WriteAllText(outPath, text, new UTF8Encoding(false));
            Console.WriteLine(LocalizationManager.Format(LocalizationKeys.BenchReportSaved, null, outPath));
        }
        catch (Exception ex)
        {
            Console.WriteLine(LocalizationManager.Format(LocalizationKeys.BenchReportSaveFailed, null, ex.Message));
            return 3;
        }

        return 0;
    }

    private static int GetInt(string[] args, string name, int fallback)
    {
        string? raw = GetValue(args, name);
        return raw is not null && int.TryParse(raw, out int value) ? value : fallback;
    }

    private static string? GetValue(string[] args, string name)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
        }

        return null;
    }
}
