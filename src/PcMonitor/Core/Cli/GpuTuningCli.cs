using PcMonitor.Core.Gpu;

namespace PcMonitor.Core;

/// <summary>
/// Режим командной строки для тонкой настройки видеокарты (--gpu-oc).
/// Нужен и для проверки: видно, что именно принимает драйвер.
/// </summary>
internal static class GpuTuningCli
{
    public static int Run(string[] args)
    {
        ConsoleHelper.Attach();

        // Весь вывод собираем: при --out он сохраняется в файл.
        var log = new System.Text.StringBuilder();
        void Write(string line)
        {
            line = LocalizationManager.SystemValue(line);
            Console.WriteLine(line);
            log.AppendLine(line);
        }

        if (args.Any(a => a is "--help" or "-h" or "/?"))
        {
            Console.WriteLine(LocalizationManager.Get(LocalizationKeys.GpuTuneHelp));
            return 0;
        }

        if (args.Any(a => a is "--probe"))
        {
            foreach (string line in GpuTuning.Probe()) Write(line);
            return 0;
        }

        if (args.Any(a => a is "--scan"))
        {
            foreach (string line in GpuTuning.Scan()) Write(line);
            return 0;
        }

        string? dump = Value(args, "--dump");
        if (dump is not null)
        {
            foreach (string line in GpuTuning.Dump(dump)) Write(line);
            return 0;
        }

        bool changed = false;
        string? limit = Value(args, "--limit");
        string? lockCore = Value(args, "--lock-core");

        if (args.Any(a => a is "--reset-clocks"))
        {
            Write(NvidiaSmi.ResetClocks());
            changed = true;
        }

        if (limit is not null && double.TryParse(limit, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double watts))
        {
            Write(NvidiaSmi.SetPowerLimit(watts));
            changed = true;
        }

        if (lockCore is not null)
        {
            string[] parts = lockCore.Split(',', StringSplitOptions.TrimEntries);
            if (parts.Length == 2 && int.TryParse(parts[0], out int min) && int.TryParse(parts[1], out int max))
            {
                Write(NvidiaSmi.LockCoreClocks(min, max));
                changed = true;
            }
        }

        string? power = Value(args, "--power");
        string? fan = Value(args, "--fan");
        string? core = Value(args, "--core");
        string? memory = Value(args, "--mem");

        if (power is not null && int.TryParse(power, out int powerPercent))
        {
            Write(GpuTuning.SetPowerLimitPercent(powerPercent));
            changed = true;
        }

        if (fan is not null && int.TryParse(fan, out int fanPercent))
        {
            Write(GpuTuning.SetFanPercent(fanPercent));
            changed = true;
        }

        if (args.Any(a => a is "--fan-auto"))
        {
            Write(GpuTuning.ResetFan());
            changed = true;
        }

        if (core is not null || memory is not null)
        {
            int coreMhz = core is not null && int.TryParse(core, out int c) ? c : 0;
            int memoryMhz = memory is not null && int.TryParse(memory, out int m) ? m : 0;
            Write(GpuTuning.SetOffsets(coreMhz, memoryMhz));
            changed = true;
        }

        if (args.Any(a => a is "--reset"))
        {
            Write(GpuTuning.SetOffsets(0, 0));
            changed = true;
        }

        NvidiaGpuStatus smi = NvidiaSmi.Read();
        Write(string.Empty);
        Write(LocalizationManager.Get(LocalizationKeys.GpuTunePowerHeader));
        Write(new string('-', 90));
        Write(LocalizationManager.Format(LocalizationKeys.GpuTuneAvailable, null, LocalizationManager.Get(smi.Available ? LocalizationKeys.ReportAdminYes : LocalizationKeys.ReportAdminNo), smi.Diagnostics));
        Write(LocalizationManager.Format(LocalizationKeys.GpuTunePowerLimit, null, smi.PowerLimitWatts, smi.PowerRangeText, smi.PowerDefaultWatts));
        Write(LocalizationManager.Format(LocalizationKeys.GpuTuneClocks, null, smi.CoreClockMhz, smi.MemoryClockMhz, smi.TemperatureC, smi.FanPercent));
        Write(new string('-', 90));
        Write(string.Empty);

        GpuTuningState state = GpuTuning.Read();
        Write(string.Empty);
        Write(LocalizationManager.Get(LocalizationKeys.GpuTuneTitle));
        Write(new string('=', 90));
        Write(LocalizationManager.Format(LocalizationKeys.GpuTuneControl, null, LocalizationManager.Get(state.Available ? LocalizationKeys.ReportAdminYes : LocalizationKeys.ReportAdminNo), state.Diagnostics));
        Write(LocalizationManager.Format(LocalizationKeys.GpuTuneGpu, null, state.Gpu));
        Write(LocalizationManager.Format(LocalizationKeys.GpuTuneLimit, null, state.PowerText, state.PowerDefaultMw / 1000.0, state.PowerRangeText));
        Write(LocalizationManager.Format(LocalizationKeys.GpuTuneTemperature, null,
            state.TemperatureLimitC > 0 ? LocalizationManager.FormatNumber(state.TemperatureLimitC) : LocalizationManager.Get(LocalizationKeys.GpuTuneTemperatureUnavailable),
            state.TemperatureCurrentC > 0 ? LocalizationManager.FormatNumber(state.TemperatureCurrentC) : LocalizationManager.Get(LocalizationKeys.GpuTuneTemperatureUnavailable)));
        Write(LocalizationManager.Format(LocalizationKeys.GpuTuneFan, null, state.FanPercent, state.FanRpm));
        Write(string.Empty);

        foreach (string detail in state.Details) Write("  • " + detail);

        string? outPath = Value(args, "--out");
        if (outPath is not null)
        {
            try
            {
                string full = Path.GetFullPath(outPath);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllText(full, log.ToString(), new System.Text.UTF8Encoding(false));
                Console.WriteLine(LocalizationManager.Format(LocalizationKeys.GpuTuneReportSaved, null, full));
            }
            catch (Exception ex)
            {
                Console.WriteLine(LocalizationManager.Format(LocalizationKeys.GpuTuneReportSaveFailed, null, ex.Message));
            }
        }

        if (changed)
        {
            Console.WriteLine();
            Console.WriteLine(LocalizationManager.Get(LocalizationKeys.GpuTuneApplied));
        }

        return 0;
    }

    private static string? Value(string[] args, string name)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
        }

        return null;
    }
}
