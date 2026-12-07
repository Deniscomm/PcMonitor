using System.Text;

namespace PcMonitor.Core;

/// <summary>
/// Режим командной строки: сведения о железе (--sysinfo) — то же, что показывает
/// вкладка «Система». Удобно для проверки и для сохранения отчёта о конфигурации.
/// </summary>
internal static class SystemInfoCli
{
    public static int Run(string[] args)
    {
        ConsoleHelper.Attach();

        if (args.Any(a => a is "--help" or "-h" or "/?"))
        {
            Console.WriteLine(LocalizationManager.Get(LocalizationKeys.SysInfoHelp));
            return 0;
        }

        // Датчики нужны для температур накопителей и таймингов SPD.
        AppSettings settings = AppSettings.Load();
        using var service = new MonitorService { Interval = TimeSpan.FromSeconds(1) };
        var context = new MonitorContext(settings, service);

        service.SnapshotReady += (readings, timestamp) =>
        {
            foreach (SensorReading reading in readings)
            {
                if (context.ById.TryGetValue(reading.Id, out SensorRow? row))
                {
                    row.Apply(reading, settings);
                    continue;
                }

                settings.SensorOverrides.TryGetValue(reading.Id, out SensorOverride? rule);
                row = new SensorRow(reading, settings, rule);
                context.ById[reading.Id] = row;
                context.Rows.Add(row);
            }

            context.LastUpdate = timestamp;
        };

        service.Start();

        var wait = System.Diagnostics.Stopwatch.StartNew();
        while (context.Rows.Count == 0 && wait.Elapsed < TimeSpan.FromSeconds(20))
            Thread.Sleep(200);

        IReadOnlyList<InfoSection> sections = SystemInfoService.Collect(context.Rows.ToList());
        service.Stop();

        string? filter = GetValue(args, "--section");
        var builder = new StringBuilder();
        builder.AppendLine(LocalizationManager.Get(LocalizationKeys.SysInfoTitle));
        builder.AppendLine(new string('=', 100));
        builder.AppendLine(LocalizationManager.Format(LocalizationKeys.SysInfoHeader, null, LocalizationManager.FormatDateTime(DateTime.Now), context.Rows.Count, LocalizationManager.Get(service.IsElevated ? LocalizationKeys.ReportAdminYes : LocalizationKeys.ReportAdminNo)));
        builder.AppendLine();

        int shown = 0;
        foreach (InfoSection section in sections)
        {
            if (filter is not null && !section.Title.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
            shown++;

            builder.AppendLine($"### {section.Title}" + (section.Subtitle.Length > 0 ? $" — {section.Subtitle}" : string.Empty));
            builder.AppendLine(new string('-', 100));

            foreach (InfoItem item in section.Items)
                builder.AppendLine($"{item.Name,-38}{item.Value}");

            if (section.IsTable)
            {
                builder.AppendLine(string.Join(" | ", section.Columns));
                foreach (string[] row in section.Rows)
                    builder.AppendLine(string.Join(" | ", row));
            }

            builder.AppendLine();
        }

        string text = builder.ToString();
        Console.WriteLine(text);
        Console.WriteLine(LocalizationManager.Format(LocalizationKeys.SysInfoSections, null, shown));

        string? outPath = GetValue(args, "--out");
        if (outPath is not null)
        {
            try
            {
                string full = Path.GetFullPath(outPath);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllText(full, text, new UTF8Encoding(false));
                Console.WriteLine(LocalizationManager.Format(LocalizationKeys.SysInfoReportSaved, null, full));
            }
            catch (Exception ex)
            {
                Console.WriteLine(LocalizationManager.Format(LocalizationKeys.SysInfoReportSaveFailed, null, ex.Message));
                return 3;
            }
        }

        return 0;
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
