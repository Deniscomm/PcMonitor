namespace PcMonitor.Core.Stress;

/// <summary>Политика длительности и термозащиты стресс-тестов реализована в Rust.</summary>
public static class StressRunPolicy
{
    public static bool ShouldContinue(bool untilStopped, TimeSpan elapsed, TimeSpan duration,
        CancellationToken token) =>
        ShouldContinueAt(false, token.IsCancellationRequested, elapsed.Ticks,
            untilStopped ? null : duration.Ticks);

    internal static bool ShouldContinueAt(
        bool aborted,
        bool cancellationRequested,
        long nowTicks,
        long? deadlineTicks) =>
        RustStressPolicyBridge.ShouldContinueAt(aborted, cancellationRequested, nowTicks, deadlineTicks);

    internal static bool HasTimeFor(
        bool aborted,
        bool cancellationRequested,
        long nowTicks,
        long? deadlineTicks,
        TimeSpan lastIteration,
        long stopwatchFrequency) =>
        RustStressPolicyBridge.HasTimeFor(
            aborted, cancellationRequested, nowTicks, deadlineTicks, lastIteration, stopwatchFrequency);

    public static string FormatElapsed(TimeSpan elapsed) =>
        $"{(long)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";
}

/// <summary>Термостоп нельзя отключить выбором бессрочного режима.</summary>
public sealed class StressThermalGuard
{
    private uint _seenMask;

    public static double CpuLimit => RustStressPolicyBridge.CpuLimit;
    public static double GpuLimit => RustStressPolicyBridge.GpuLimit;

    public static bool IsOverLimit(double? cpu, double? gpu, bool fresh) =>
        RustStressPolicyBridge.IsOverLimit(cpu, gpu, fresh);

    public string? Observe(double? cpu, double? gpu, bool fresh)
    {
        StressThermalDecision decision = RustStressPolicyBridge.ObserveThermals(
            _seenMask, cpu, gpu, fresh, out uint nextSeenMask);
        _seenMask = nextSeenMask;

        return decision switch
        {
            StressThermalDecision.TemperatureLimit =>
                $"Термостоп: CPU {(fresh ? cpu : null):0.0} °C / GPU {(fresh ? gpu : null):0.0} °C " +
                $"(пределы {CpuLimit:0}/{GpuLimit:0} °C)",
            StressThermalDecision.SensorUnavailable =>
                "Защитная остановка: температурные датчики пропали или старше 15 секунд",
            _ => null,
        };
    }
}
