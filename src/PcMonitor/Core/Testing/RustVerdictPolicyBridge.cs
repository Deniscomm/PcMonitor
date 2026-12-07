using System.Runtime.InteropServices;

namespace PcMonitor.Core.Testing;

internal enum StorageSpeedCategory
{
    BelowSata = 0,
    Sata = 1,
    Nvme = 2,
}

internal static class RustVerdictPolicyBridge
{
    private const string LibraryName = "pcmonitor_core";
    private static int _nativeUnavailable;

    internal static StorageSpeedCategory ClassifyStorageSpeed(double readMegabytesPerSecond)
    {
        if (Volatile.Read(ref _nativeUnavailable) == 0)
        {
            try
            {
                int category = StorageSpeedCategoryNative(readMegabytesPerSecond);
                if (category is >= 0 and <= 2) return (StorageSpeedCategory)category;
            }
            catch (Exception exception) when (IsNativeUnavailable(exception))
            {
                Volatile.Write(ref _nativeUnavailable, 1);
            }
        }

        return readMegabytesPerSecond >= 600.0 ? StorageSpeedCategory.Nvme
            : readMegabytesPerSecond >= 300.0 ? StorageSpeedCategory.Sata
            : StorageSpeedCategory.BelowSata;
    }

    internal static VerdictLevel CpuTemperature(double value) =>
        ClassifyTemperature(value, CpuTemperatureNative, 75.0, 88.0);

    internal static VerdictLevel GpuTemperature(double value) =>
        ClassifyTemperature(value, GpuTemperatureNative, 75.0, 83.0);

    internal static VerdictLevel StorageTemperature(double value) =>
        ClassifyTemperature(value, StorageTemperatureNative, 55.0, 70.0);

    internal static VerdictLevel StorageReadSpeed(double readMegabytesPerSecond)
    {
        if (Volatile.Read(ref _nativeUnavailable) == 0)
        {
            try
            {
                int level = StorageReadSpeedNative(readMegabytesPerSecond);
                if (level is >= 0 and <= 3) return (VerdictLevel)level;
            }
            catch (Exception exception) when (IsNativeUnavailable(exception))
            {
                Volatile.Write(ref _nativeUnavailable, 1);
            }
        }

        return readMegabytesPerSecond >= 300.0 ? VerdictLevel.Good
            : readMegabytesPerSecond > 0.0 ? VerdictLevel.Attention
            : VerdictLevel.Info;
    }

    internal static VerdictLevel MotherboardTemperature(double value) =>
        ClassifyTemperature(value, MotherboardTemperatureNative, 60.0, 75.0);

    internal static bool BiosUpdateRecommended(double yearsSinceRelease) =>
        TryPredicate(
            () => BiosUpdateRecommendedNative(yearsSinceRelease),
            yearsSinceRelease > 3.0);

    internal static VerdictLevel HotspotDelta(double delta)
    {
        if (Volatile.Read(ref _nativeUnavailable) == 0)
        {
            try
            {
                int level = HotspotDeltaNative(delta);
                if (level is 0 or 1) return (VerdictLevel)level;
            }
            catch (Exception exception) when (IsNativeUnavailable(exception))
            {
                Volatile.Write(ref _nativeUnavailable, 1);
            }
        }

        return delta > 20.0 ? VerdictLevel.Attention : VerdictLevel.Good;
    }

    internal static bool CpuMayThrottle(double idleClock, double loadClock) =>
        TryPredicate(
            () => CpuMayThrottleNative(idleClock, loadClock),
            idleClock > 0.0 && loadClock > 0.0 && loadClock < idleClock * 0.92);

    internal static bool CombinedCoolingDeltaExceeded(double isolatedTemperature, double combinedTemperature) =>
        TryPredicate(
            () => CombinedCoolingDeltaExceededNative(isolatedTemperature, combinedTemperature),
            combinedTemperature - isolatedTemperature > 8.0);

    internal static bool FanStoppedDuringLoad(double idleRpm, double loadRpm) =>
        TryPredicate(
            () => FanStoppedDuringLoadNative(idleRpm, loadRpm),
            idleRpm > 30.0 && loadRpm <= 30.0);

    internal static bool FanHasSufficientSpeed(double maximumRpm) =>
        TryPredicate(() => FanHasSufficientSpeedNative(maximumRpm), maximumRpm > 300.0);

    internal static bool VoltageOutOfRange(double value, double minimum, double maximum) =>
        TryPredicate(() => VoltageOutOfRangeNative(value, minimum, maximum), value < minimum || value > maximum);

    internal static int Score(int attentionCount, int badCount)
    {
        if (Volatile.Read(ref _nativeUnavailable) == 0)
        {
            try
            {
                int score = ScoreNative(attentionCount, badCount);
                if (score is >= 0 and <= 100) return score;
            }
            catch (Exception exception) when (IsNativeUnavailable(exception))
            {
                Volatile.Write(ref _nativeUnavailable, 1);
            }
        }

        return Math.Clamp(100 - attentionCount * 12 - badCount * 30, 0, 100);
    }

    private static VerdictLevel ClassifyTemperature(
        double value,
        Func<double, int> nativeClassifier,
        double attentionLimit,
        double badLimit)
    {
        if (Volatile.Read(ref _nativeUnavailable) == 0)
        {
            try
            {
                int level = nativeClassifier(value);
                if (level is >= 0 and <= 2) return (VerdictLevel)level;
            }
            catch (Exception exception) when (IsNativeUnavailable(exception))
            {
                Volatile.Write(ref _nativeUnavailable, 1);
            }
        }

        return value < attentionLimit ? VerdictLevel.Good
            : value < badLimit ? VerdictLevel.Attention
            : VerdictLevel.Bad;
    }

    private static bool TryPredicate(Func<int> nativePredicate, bool fallback)
    {
        if (Volatile.Read(ref _nativeUnavailable) == 0)
        {
            try
            {
                return nativePredicate() != 0;
            }
            catch (Exception exception) when (IsNativeUnavailable(exception))
            {
                Volatile.Write(ref _nativeUnavailable, 1);
            }
        }

        return fallback;
    }

    private static bool IsNativeUnavailable(Exception exception) =>
        exception is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException;

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_verdict_policy_v1_cpu_temperature")]
    [SuppressGCTransition]
    private static extern int CpuTemperatureNative(double value);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_verdict_policy_v1_gpu_temperature")]
    [SuppressGCTransition]
    private static extern int GpuTemperatureNative(double value);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_verdict_policy_v1_storage_temperature")]
    [SuppressGCTransition]
    private static extern int StorageTemperatureNative(double value);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_verdict_policy_v1_storage_read_speed")]
    [SuppressGCTransition]
    private static extern int StorageReadSpeedNative(double readMegabytesPerSecond);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_verdict_policy_v1_storage_speed_category")]
    [SuppressGCTransition]
    private static extern int StorageSpeedCategoryNative(double readMegabytesPerSecond);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_verdict_policy_v1_motherboard_temperature")]
    [SuppressGCTransition]
    private static extern int MotherboardTemperatureNative(double value);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_verdict_policy_v1_bios_update_recommended")]
    [SuppressGCTransition]
    private static extern int BiosUpdateRecommendedNative(double yearsSinceRelease);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_verdict_policy_v1_hotspot_delta")]
    [SuppressGCTransition]
    private static extern int HotspotDeltaNative(double delta);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_verdict_policy_v1_cpu_may_throttle")]
    [SuppressGCTransition]
    private static extern int CpuMayThrottleNative(double idleClock, double loadClock);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_verdict_policy_v1_combined_cooling_delta_exceeded")]
    [SuppressGCTransition]
    private static extern int CombinedCoolingDeltaExceededNative(double isolatedTemperature, double combinedTemperature);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_verdict_policy_v1_fan_stopped_during_load")]
    [SuppressGCTransition]
    private static extern int FanStoppedDuringLoadNative(double idleRpm, double loadRpm);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_verdict_policy_v1_fan_has_sufficient_speed")]
    [SuppressGCTransition]
    private static extern int FanHasSufficientSpeedNative(double maximumRpm);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_verdict_policy_v1_voltage_out_of_range")]
    [SuppressGCTransition]
    private static extern int VoltageOutOfRangeNative(double value, double minimum, double maximum);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_verdict_policy_v1_score")]
    [SuppressGCTransition]
    private static extern int ScoreNative(int attentionCount, int badCount);
}
