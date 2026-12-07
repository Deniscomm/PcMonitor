using System.Runtime.InteropServices;

namespace PcMonitor.Core.Stress;

internal enum StressThermalDecision
{
    Continue = 0,
    TemperatureLimit = 1,
    SensorUnavailable = 2,
}

internal static class RustStressPolicyBridge
{
    private const string LibraryName = "pcmonitor_core";

    internal static double CpuLimit => CpuLimitNative();
    internal static double GpuLimit => GpuLimitNative();

    internal static bool ShouldContinueAt(
        bool aborted,
        bool cancellationRequested,
        long nowTicks,
        long? deadlineTicks) =>
        ShouldContinueNative(
            aborted ? 1 : 0,
            cancellationRequested ? 1 : 0,
            deadlineTicks.HasValue ? 1 : 0,
            nowTicks,
            deadlineTicks.GetValueOrDefault()) != 0;

    internal static bool HasTimeFor(
        bool aborted,
        bool cancellationRequested,
        long nowTicks,
        long? deadlineTicks,
        TimeSpan lastIteration,
        long stopwatchFrequency) =>
        HasTimeForNative(
            aborted ? 1 : 0,
            cancellationRequested ? 1 : 0,
            deadlineTicks.HasValue ? 1 : 0,
            nowTicks,
            deadlineTicks.GetValueOrDefault(),
            lastIteration.Ticks,
            stopwatchFrequency) != 0;

    internal static bool IsOverLimit(double? cpu, double? gpu, bool fresh) =>
        IsOverLimitNative(
            fresh && cpu.HasValue ? 1 : 0,
            cpu.GetValueOrDefault(),
            fresh && gpu.HasValue ? 1 : 0,
            gpu.GetValueOrDefault(),
            fresh ? 1 : 0) != 0;

    internal static StressThermalDecision ObserveThermals(
        uint seenMask,
        double? cpu,
        double? gpu,
        bool fresh,
        out uint nextSeenMask)
    {
        int packed = ObserveThermalsNative(
            seenMask,
            cpu.HasValue ? 1 : 0,
            cpu.GetValueOrDefault(),
            gpu.HasValue ? 1 : 0,
            gpu.GetValueOrDefault(),
            fresh ? 1 : 0);
        uint unsignedPacked = unchecked((uint)packed);
        nextSeenMask = unsignedPacked >> 8;
        return (StressThermalDecision)(unsignedPacked & 0xff);
    }

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_stress_policy_v1_should_continue")]
    [SuppressGCTransition]
    private static extern int ShouldContinueNative(
        int aborted, int cancellationRequested, int hasDeadline, long nowTicks, long deadlineTicks);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_stress_policy_v1_has_time_for")]
    [SuppressGCTransition]
    private static extern int HasTimeForNative(
        int aborted, int cancellationRequested, int hasDeadline, long nowTicks, long deadlineTicks,
        long lastIterationTicks, long stopwatchFrequency);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_stress_policy_v1_cpu_limit_celsius")]
    [SuppressGCTransition]
    private static extern double CpuLimitNative();

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_stress_policy_v1_gpu_limit_celsius")]
    [SuppressGCTransition]
    private static extern double GpuLimitNative();

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_stress_policy_v1_is_over_limit")]
    [SuppressGCTransition]
    private static extern int IsOverLimitNative(
        int cpuPresent, double cpuCelsius, int gpuPresent, double gpuCelsius, int fresh);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_stress_policy_v1_observe_thermals")]
    [SuppressGCTransition]
    private static extern int ObserveThermalsNative(
        uint seenMask, int cpuPresent, double cpuCelsius, int gpuPresent, double gpuCelsius, int fresh);
}
