using System.Runtime.InteropServices;

namespace PcMonitor.Core;

internal static class RustFanPolicyBridge
{
    private const string LibraryName = "pcmonitor_core";
    private static int _nativeUnavailable;

    internal static double ApplyHysteresis(double temperature, double? previousTemperature, double hysteresis)
    {
        if (Volatile.Read(ref _nativeUnavailable) == 0)
        {
            try
            {
                double result = ApplyHysteresisNative(
                    temperature,
                    previousTemperature.HasValue ? 1 : 0,
                    previousTemperature.GetValueOrDefault(),
                    hysteresis);
                if (double.IsFinite(result)) return result;
            }
            catch (Exception exception) when (IsNativeUnavailable(exception))
            {
                Volatile.Write(ref _nativeUnavailable, 1);
            }
        }

        return previousTemperature is double previous
            && temperature < previous
            && previous - temperature < hysteresis
                ? previous
                : temperature;
    }

    internal static double LimitChange(
        double desired,
        double lastPercent,
        double elapsedSeconds,
        bool isFalling,
        double fallingSeconds,
        double downDelaySeconds,
        double stepUpPerSecond,
        double stepDownPerSecond)
    {
        if (Volatile.Read(ref _nativeUnavailable) == 0)
        {
            try
            {
                double result = LimitChangeNative(
                    desired,
                    lastPercent,
                    elapsedSeconds,
                    isFalling ? 1 : 0,
                    fallingSeconds,
                    downDelaySeconds,
                    stepUpPerSecond,
                    stepDownPerSecond);
                if (double.IsFinite(result)) return result;
            }
            catch (Exception exception) when (IsNativeUnavailable(exception))
            {
                Volatile.Write(ref _nativeUnavailable, 1);
            }
        }

        return isFalling
            ? fallingSeconds < downDelaySeconds
                ? lastPercent
                : Math.Max(desired, lastPercent - stepDownPerSecond * elapsedSeconds)
            : Math.Min(desired, lastPercent + stepUpPerSecond * elapsedSeconds);
    }

    internal static bool TryDemand(
        FanProfile profile,
        double temperature,
        IReadOnlyList<FanPoint>? curvePoints,
        out double demand)
    {
        demand = default;
        if (Volatile.Read(ref _nativeUnavailable) != 0) return false;

        RustFanCurvePoint[] points = curvePoints is null
            ? []
            : curvePoints.Select(point => new RustFanCurvePoint(point.Temperature, point.Percent)).ToArray();

        try
        {
            double result = DemandNative(
                temperature,
                profile.MinimumPercent,
                profile.MaximumPercent,
                profile.LowTemperature,
                profile.HighTemperature,
                profile.AllowStop ? 1 : 0,
                curvePoints is null ? 0 : 1,
                points,
                (uint)points.Length);
            if (!double.IsFinite(result)) return false;
            demand = result;
            return true;
        }
        catch (Exception exception) when (
            exception is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or MarshalDirectiveException)
        {
            Volatile.Write(ref _nativeUnavailable, 1);
            return false;
        }
    }

    internal static bool TryClampOutput(FanProfile profile, double desired, out double output)
    {
        output = default;
        if (Volatile.Read(ref _nativeUnavailable) != 0) return false;

        try
        {
            double result = ClampOutputNative(
                desired,
                profile.MinimumPercent,
                profile.MaximumPercent,
                profile.AllowStop ? 1 : 0);
            if (!double.IsFinite(result)) return false;
            output = result;
            return true;
        }
        catch (Exception exception) when (IsNativeUnavailable(exception))
        {
            Volatile.Write(ref _nativeUnavailable, 1);
            return false;
        }
    }

    internal static double CombineDemands(double first, double second, string mixFunction)
    {
        int mode = mixFunction switch
        {
            "Минимум" => 0,
            "Среднее" => 1,
            _ => 2,
        };
        if (Volatile.Read(ref _nativeUnavailable) == 0)
        {
            try
            {
                double result = CombineDemandsNative(first, second, mode);
                if (double.IsFinite(result)) return result;
            }
            catch (Exception exception) when (IsNativeUnavailable(exception))
            {
                Volatile.Write(ref _nativeUnavailable, 1);
            }
        }

        return mode switch
        {
            0 => Math.Min(first, second),
            1 => (first + second) / 2,
            _ => Math.Max(first, second),
        };
    }

    internal static int ProtectionReason(
        double? primaryTemperature,
        double? secondTemperature,
        double? cpuTemperature,
        double? gpuTemperature,
        double criticalTemperature,
        double snapshotAgeSeconds,
        bool isMix,
        bool isManual)
    {
        if (Volatile.Read(ref _nativeUnavailable) == 0)
        {
            try
            {
                int reason = ProtectionReasonNative(
                    primaryTemperature.HasValue ? 1 : 0,
                    primaryTemperature.GetValueOrDefault(),
                    secondTemperature.HasValue ? 1 : 0,
                    secondTemperature.GetValueOrDefault(),
                    cpuTemperature.HasValue ? 1 : 0,
                    cpuTemperature.GetValueOrDefault(),
                    gpuTemperature.HasValue ? 1 : 0,
                    gpuTemperature.GetValueOrDefault(),
                    criticalTemperature,
                    snapshotAgeSeconds,
                    isMix ? 1 : 0,
                    isManual ? 1 : 0);
                if (reason is >= 0 and <= 2) return reason;
            }
            catch (Exception exception) when (IsNativeUnavailable(exception))
            {
                Volatile.Write(ref _nativeUnavailable, 1);
            }
        }

        bool critical = primaryTemperature >= criticalTemperature
            || secondTemperature >= criticalTemperature
            || cpuTemperature >= 95
            || gpuTemperature >= 90;
        if (critical) return 1;
        bool missing = !isManual && (!primaryTemperature.HasValue || (isMix && !secondTemperature.HasValue));
        return snapshotAgeSeconds > 5 || missing ? 2 : 0;
    }

    internal static bool TryNormalizeProfile(FanProfile profile)
    {
        if (Volatile.Read(ref _nativeUnavailable) != 0) return false;

        var numbers = new RustFanProfileNumbers
        {
            MinimumPercent = profile.MinimumPercent,
            MaximumPercent = profile.MaximumPercent,
            ManualPercent = profile.ManualPercent,
            LowTemperature = profile.LowTemperature,
            HighTemperature = profile.HighTemperature,
            CriticalTemperature = profile.CriticalTemperature,
            Hysteresis = profile.Hysteresis,
            StepUpPerSecond = profile.StepUpPerSecond,
            StepDownPerSecond = profile.StepDownPerSecond,
            DownDelaySeconds = profile.DownDelaySeconds,
        };

        try
        {
            if (NormalizeProfileNative(ref numbers) != 1) return false;
        }
        catch (Exception exception) when (IsNativeUnavailable(exception) || exception is MarshalDirectiveException)
        {
            Volatile.Write(ref _nativeUnavailable, 1);
            return false;
        }

        profile.MinimumPercent = numbers.MinimumPercent;
        profile.MaximumPercent = numbers.MaximumPercent;
        profile.ManualPercent = numbers.ManualPercent;
        profile.LowTemperature = numbers.LowTemperature;
        profile.HighTemperature = numbers.HighTemperature;
        profile.CriticalTemperature = numbers.CriticalTemperature;
        profile.Hysteresis = numbers.Hysteresis;
        profile.StepUpPerSecond = numbers.StepUpPerSecond;
        profile.StepDownPerSecond = numbers.StepDownPerSecond;
        profile.DownDelaySeconds = numbers.DownDelaySeconds;
        return true;
    }

    internal static bool TryParseCurve(string? text, out FanPoint[] points, out bool isValid)
    {
        points = Array.Empty<FanPoint>();
        isValid = false;
        if (Volatile.Read(ref _nativeUnavailable) != 0) return false;

        string curveText = text ?? string.Empty;
        try
        {
            int required = ParseCurveNative(curveText, null, 0);
            if (required < 0) return false;
            if (required == 0) return true;

            var nativePoints = new RustFanCurvePoint[required];
            int written = ParseCurveNative(curveText, nativePoints, (uint)nativePoints.Length);
            if (written != required) return false;

            points = nativePoints
                .Select(static point => new FanPoint(point.Temperature, point.Percent))
                .ToArray();
            isValid = true;
            return true;
        }
        catch (Exception exception) when (
            IsNativeUnavailable(exception) || exception is MarshalDirectiveException)
        {
            Volatile.Write(ref _nativeUnavailable, 1);
            return false;
        }
    }

    private static bool IsNativeUnavailable(Exception exception) =>
        exception is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException;

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_fan_policy_v1_apply_hysteresis")]
    [SuppressGCTransition]
    private static extern double ApplyHysteresisNative(
        double temperature, int hasPreviousTemperature, double previousTemperature, double hysteresis);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_fan_policy_v1_limit_change")]
    [SuppressGCTransition]
    private static extern double LimitChangeNative(
        double desired, double lastPercent, double elapsedSeconds, int isFalling, double fallingSeconds,
        double downDelaySeconds, double stepUpPerSecond, double stepDownPerSecond);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_fan_policy_v1_demand")]
    private static extern double DemandNative(
        double temperature,
        double minimumPercent,
        double maximumPercent,
        double lowTemperature,
        double highTemperature,
        int allowStop,
        int useCurve,
        [In, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 8)] RustFanCurvePoint[] points,
        uint pointCount);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_fan_policy_v1_clamp_output")]
    private static extern double ClampOutputNative(
        double desired,
        double minimumPercent,
        double maximumPercent,
        int allowStop);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_fan_policy_v1_parse_curve")]
    private static extern int ParseCurveNative(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string text,
        [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2)] RustFanCurvePoint[]? outputPoints,
        uint outputCapacity);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_fan_policy_v1_combine_demands")]
    [SuppressGCTransition]
    private static extern double CombineDemandsNative(double first, double second, int mode);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_fan_policy_v1_protection_reason")]
    private static extern int ProtectionReasonNative(
        int hasPrimaryTemperature,
        double primaryTemperature,
        int hasSecondTemperature,
        double secondTemperature,
        int hasCpuTemperature,
        double cpuTemperature,
        int hasGpuTemperature,
        double gpuTemperature,
        double criticalTemperature,
        double snapshotAgeSeconds,
        int isMix,
        int isManual);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_fan_policy_v1_normalize_profile")]
    private static extern int NormalizeProfileNative(ref RustFanProfileNumbers profile);

    [StructLayout(LayoutKind.Sequential)]
    private struct RustFanProfileNumbers
    {
        public double MinimumPercent;
        public double MaximumPercent;
        public double ManualPercent;
        public double LowTemperature;
        public double HighTemperature;
        public double CriticalTemperature;
        public double Hysteresis;
        public double StepUpPerSecond;
        public double StepDownPerSecond;
        public double DownDelaySeconds;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RustFanCurvePoint(double temperature, double percent)
    {
        public double Temperature = temperature;
        public double Percent = percent;
    }
}
