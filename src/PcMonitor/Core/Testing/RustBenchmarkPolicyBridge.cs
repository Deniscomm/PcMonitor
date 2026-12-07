using System.Runtime.InteropServices;

namespace PcMonitor.Core.Testing;

internal static class RustBenchmarkPolicyBridge
{
    private const string LibraryName = "pcmonitor_core";
    private const int CpuOperations = 0;
    private const int MemoryBandwidth = 1;
    private const int MemoryLatency = 2;
    private const int DiskThroughput = 3;
    private const int DiskOperations = 4;
    private const int InvalidScore = int.MinValue;
    private static int _nativeUnavailable;

    internal static (double Value, int Score) CpuOperationsPerSecond(double amount, double seconds) =>
        Evaluate(CpuOperations, amount, seconds);

    internal static (double Value, int Score) MemoryBandwidthPerSecond(double amount, double seconds) =>
        Evaluate(MemoryBandwidth, amount, seconds);

    internal static (double Value, int Score) MemoryLatencyNanoseconds(double amount, double seconds) =>
        Evaluate(MemoryLatency, amount, seconds);

    internal static (double Value, int Score) DiskThroughputPerSecond(double amount, double seconds) =>
        Evaluate(DiskThroughput, amount, seconds);

    internal static (double Value, int Score) DiskOperationsPerSecond(double amount, double seconds) =>
        Evaluate(DiskOperations, amount, seconds);

    internal static int GpuFrameRateScore(double averageFps)
    {
        if (Volatile.Read(ref _nativeUnavailable) == 0)
        {
            try
            {
                int score = GpuFrameRateScoreNative(averageFps);
                if (score != InvalidScore) return score;
            }
            catch (Exception exception) when (IsNativeUnavailable(exception))
            {
                Volatile.Write(ref _nativeUnavailable, 1);
            }
        }

        return (int)Math.Round(averageFps * 100.0);
    }

    internal static long CountDifferentRgbaPixels(byte[] reference, byte[] current, byte tolerance = 12)
    {
        if (reference.Length != current.Length || reference.Length == 0) return 0;

        if (Volatile.Read(ref _nativeUnavailable) == 0)
        {
            GCHandle referenceHandle = default;
            GCHandle currentHandle = default;
            try
            {
                referenceHandle = GCHandle.Alloc(reference, GCHandleType.Pinned);
                currentHandle = GCHandle.Alloc(current, GCHandleType.Pinned);
                long result = CountDifferentRgbaPixelsNative(
                    referenceHandle.AddrOfPinnedObject(), (nuint)reference.Length,
                    currentHandle.AddrOfPinnedObject(), (nuint)current.Length, tolerance);
                if (result >= 0) return result;
            }
            catch (Exception exception) when (IsNativeUnavailable(exception))
            {
                Volatile.Write(ref _nativeUnavailable, 1);
            }
            finally
            {
                if (currentHandle.IsAllocated) currentHandle.Free();
                if (referenceHandle.IsAllocated) referenceHandle.Free();
            }
        }

        return CountDifferentRgbaPixelsFallback(reference, current, tolerance);
    }

    private static (double Value, int Score) Evaluate(int metric, double amount, double seconds)
    {
        if (Volatile.Read(ref _nativeUnavailable) == 0)
        {
            try
            {
                double value = CalculateValueNative(metric, amount, seconds);
                if (double.IsFinite(value))
                {
                    int score = CalculateScoreNative(metric, value);
                    if (score != InvalidScore) return (value, score);
                }
            }
            catch (Exception exception) when (IsNativeUnavailable(exception))
            {
                Volatile.Write(ref _nativeUnavailable, 1);
            }
        }

        double fallbackValue = CalculateValueFallback(metric, amount, seconds);
        return (fallbackValue, CalculateScoreFallback(metric, fallbackValue));
    }

    private static double CalculateValueFallback(int metric, double amount, double seconds)
    {
        double safeSeconds = Math.Max(0.001, seconds);
        return metric switch
        {
            CpuOperations => amount / safeSeconds / 1_000_000.0,
            MemoryBandwidth => amount / safeSeconds / 1_073_741_824.0,
            MemoryLatency => safeSeconds * 1_000_000_000.0 / Math.Max(1.0, amount),
            DiskThroughput => amount / safeSeconds / 1_048_576.0,
            DiskOperations => amount / safeSeconds,
            _ => double.NaN,
        };
    }

    private static int CalculateScoreFallback(int metric, double value)
    {
        double rawScore = metric switch
        {
            CpuOperations => value * 10.0,
            MemoryBandwidth => value * 100.0,
            MemoryLatency => 1_000.0 / Math.Max(0.001, value),
            DiskThroughput or DiskOperations => value,
            _ => double.NaN,
        };
        return (int)Math.Round(rawScore);
    }

    private static long CountDifferentRgbaPixelsFallback(byte[] reference, byte[] current, byte tolerance)
    {
        long different = 0;
        for (int index = 0; index < reference.Length; index += 4)
        {
            if (Math.Abs(reference[index] - current[index]) > tolerance ||
                Math.Abs(reference[index + 1] - current[index + 1]) > tolerance ||
                Math.Abs(reference[index + 2] - current[index + 2]) > tolerance)
            {
                different++;
            }
        }

        return different;
    }

    private static bool IsNativeUnavailable(Exception exception) =>
        exception is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException;

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_benchmark_policy_v1_value")]
    [SuppressGCTransition]
    private static extern double CalculateValueNative(int metric, double amount, double elapsedSeconds);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_benchmark_policy_v1_score")]
    [SuppressGCTransition]
    private static extern int CalculateScoreNative(int metric, double value);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_benchmark_policy_v1_gpu_frame_rate_score")]
    [SuppressGCTransition]
    private static extern int GpuFrameRateScoreNative(double averageFps);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_benchmark_policy_v1_count_different_rgba_pixels")]
    private static extern long CountDifferentRgbaPixelsNative(
        IntPtr reference,
        nuint referenceLength,
        IntPtr current,
        nuint currentLength,
        byte tolerance);
}
