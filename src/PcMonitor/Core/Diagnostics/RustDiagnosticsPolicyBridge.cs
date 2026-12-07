using System.Runtime.InteropServices;
using System.Text.Json;

namespace PcMonitor.Core.Diagnostics;

internal static class RustDiagnosticsPolicyBridge
{
    private const string LibraryName = "pcmonitor_core";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };
    private static int _nativeUnavailable;

    internal static int AlertLevel(double value, double warning, double critical)
    {
        if (Volatile.Read(ref _nativeUnavailable) == 0)
        {
            try
            {
                return AlertLevelNative(value, warning, critical);
            }
            catch (Exception exception) when (IsNativeLibraryUnavailable(exception))
            {
                Volatile.Write(ref _nativeUnavailable, 1);
            }
        }

        return value >= critical ? 2 : value >= warning ? 1 : 0;
    }

    internal static bool InventoriesAreStable(int previousCount, int currentCount, int overlapCount)
    {
        if (Volatile.Read(ref _nativeUnavailable) == 0)
        {
            try
            {
                return InventoryIsStableNative(previousCount, currentCount, overlapCount) != 0;
            }
            catch (Exception exception) when (IsNativeLibraryUnavailable(exception))
            {
                Volatile.Write(ref _nativeUnavailable, 1);
            }
        }

        int smallerCount = Math.Min(previousCount, currentCount);
        if (smallerCount == 0) return false;

        int countTolerance = Math.Max(2, smallerCount / 20);
        return Math.Abs((long)previousCount - currentCount) <= countTolerance
            && overlapCount * 10L >= smallerCount * 9L;
    }

    internal static bool TryObservePresence(
        RustSensorPresenceState state,
        IReadOnlyList<RustSensorDescriptor> readings,
        out RustSensorPresenceResponse? response)
    {
        var request = new RustSensorPresenceRequest
        {
            State = state,
            Readings = readings.ToArray(),
        };
        return TryInvoke(request, ObservePresenceNative, out response);
    }

    internal static bool TryObserveAlerts(
        RustAlertPolicyState state,
        IReadOnlyList<RustAlertMeasurement> measurements,
        long timestampTicks,
        out RustAlertPolicyResponse? response)
    {
        var request = new RustAlertPolicyRequest
        {
            State = state,
            Measurements = measurements.ToArray(),
            TimestampTicks = timestampTicks,
        };
        return TryInvoke(request, ObserveAlertsNative, out response);
    }

    private static bool TryInvoke<TRequest, TResponse>(
        TRequest request,
        Func<string, IntPtr> nativeCall,
        out TResponse? response)
        where TResponse : class
    {
        response = null;
        if (Volatile.Read(ref _nativeUnavailable) != 0) return false;

        IntPtr nativeResponse = IntPtr.Zero;
        try
        {
            string requestJson = JsonSerializer.Serialize(request, JsonOptions);
            nativeResponse = nativeCall(requestJson);
            if (nativeResponse == IntPtr.Zero) return false;

            string? responseJson = Marshal.PtrToStringUTF8(nativeResponse);
            if (responseJson is null) return false;

            response = JsonSerializer.Deserialize<TResponse>(responseJson, JsonOptions);
            return response is not null;
        }
        catch (Exception exception) when (
            IsNativeLibraryUnavailable(exception) || exception is JsonException)
        {
            if (IsNativeLibraryUnavailable(exception))
                Volatile.Write(ref _nativeUnavailable, 1);
            return false;
        }
        finally
        {
            if (nativeResponse != IntPtr.Zero)
            {
                try
                {
                    FreeNativeString(nativeResponse);
                }
                catch (Exception exception) when (IsNativeLibraryUnavailable(exception))
                {
                    Volatile.Write(ref _nativeUnavailable, 1);
                }
            }
        }
    }

    private static bool IsNativeLibraryUnavailable(Exception exception) =>
        exception is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException;

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_diagnostics_policy_v1_alert_level")]
    [SuppressGCTransition]
    private static extern int AlertLevelNative(double value, double warning, double critical);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_diagnostics_policy_v1_inventory_is_stable")]
    [SuppressGCTransition]
    private static extern int InventoryIsStableNative(int previousCount, int currentCount, int overlapCount);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_diagnostics_policy_v1_observe_presence")]
    private static extern IntPtr ObservePresenceNative([MarshalAs(UnmanagedType.LPUTF8Str)] string requestJson);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_diagnostics_policy_v1_observe_alerts")]
    private static extern IntPtr ObserveAlertsNative([MarshalAs(UnmanagedType.LPUTF8Str)] string requestJson);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_diagnostics_policy_v1_free_string")]
    private static extern void FreeNativeString(IntPtr value);
}

internal sealed class RustSensorPresenceRequest
{
    public int SchemaVersion { get; set; } = 1;
    public RustSensorPresenceState State { get; set; } = new();
    public RustSensorDescriptor[] Readings { get; set; } = Array.Empty<RustSensorDescriptor>();
}

internal sealed class RustSensorPresenceState
{
    public int SchemaVersion { get; set; } = 1;
    public Dictionary<string, RustSensorPresenceEntry> States { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, string>? CandidateInventory { get; set; }
    public int StableSnapshots { get; set; }
    public bool Initialized { get; set; }
}

internal sealed class RustSensorPresenceEntry
{
    public string Name { get; set; } = string.Empty;
    public bool Present { get; set; }
    public int PresentSamples { get; set; }
    public int MissingSamples { get; set; }
}

internal sealed class RustSensorDescriptor
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
}

internal sealed class RustSensorPresenceResponse
{
    public RustSensorPresenceState State { get; set; } = new();
    public string[] Appeared { get; set; } = Array.Empty<string>();
    public string[] Disappeared { get; set; } = Array.Empty<string>();
}

internal sealed class RustAlertPolicyRequest
{
    public int SchemaVersion { get; set; } = 1;
    public RustAlertPolicyState State { get; set; } = new();
    public RustAlertMeasurement[] Measurements { get; set; } = Array.Empty<RustAlertMeasurement>();
    public long TimestampTicks { get; set; }
}

internal sealed class RustAlertPolicyState
{
    public int SchemaVersion { get; set; } = 1;
    public Dictionary<string, RustActiveAlert> Active { get; set; } = new(StringComparer.Ordinal);
}

internal sealed class RustActiveAlert
{
    public RustAlertMeasurement Measurement { get; set; } = new();
    public int Level { get; set; }
    public long StartedAtTicks { get; set; }
    public int MissingSamples { get; set; }
}

internal sealed class RustAlertMeasurement
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? NameKey { get; set; }
    public double Value { get; set; }
    public double WarningThreshold { get; set; }
    public double CriticalThreshold { get; set; }
    public string Unit { get; set; } = string.Empty;
}

internal sealed class RustAlertPolicyResponse
{
    public RustAlertPolicyState State { get; set; } = new();
    public RustAlertEvent[] Events { get; set; } = Array.Empty<RustAlertEvent>();
}

internal sealed class RustAlertEvent
{
    public int Transition { get; set; }
    public string SensorName { get; set; } = string.Empty;
    public string? SensorNameKey { get; set; }
    public int SeverityLevel { get; set; }
    public int PreviousSeverityLevel { get; set; }
    public double Value { get; set; }
    public double Threshold { get; set; }
    public string Unit { get; set; } = string.Empty;
    public long DurationTicks { get; set; }
}
