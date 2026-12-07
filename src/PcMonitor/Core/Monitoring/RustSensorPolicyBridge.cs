using System.Runtime.InteropServices;
using LibreHardwareMonitor.Hardware;

namespace PcMonitor.Core;

internal static class RustSensorPolicyBridge
{
    private const string LibraryName = "pcmonitor_core";
    private static int _nativeUnavailable;

    internal static bool IsThresholdSensor(SensorType type, string name)
    {
        if (Volatile.Read(ref _nativeUnavailable) == 0)
        {
            try
            {
                return IsThresholdSensorNative(type == SensorType.Temperature ? 1 : 0, name) != 0;
            }
            catch (Exception exception) when (IsNativeUnavailable(exception))
            {
                Volatile.Write(ref _nativeUnavailable, 1);
            }
        }

        return SensorCatalog.IsThresholdSensor(type, name);
    }

    internal static bool IsAutomaticallyPlausible(SensorType type, double value, double maximumTemperature)
    {
        if (Volatile.Read(ref _nativeUnavailable) == 0)
        {
            try
            {
                return IsAutomaticallyPlausibleNative(
                    type == SensorType.Temperature ? 1 : 0,
                    value,
                    maximumTemperature) != 0;
            }
            catch (Exception exception) when (IsNativeUnavailable(exception))
            {
                Volatile.Write(ref _nativeUnavailable, 1);
            }
        }

        return type != SensorType.Temperature || value < maximumTemperature;
    }

    private static bool IsNativeUnavailable(Exception exception) =>
        exception is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException;

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_sensor_policy_v1_is_threshold_sensor")]
    private static extern int IsThresholdSensorNative(
        int isTemperature,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string sensorName);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_sensor_policy_v1_is_automatically_plausible")]
    private static extern int IsAutomaticallyPlausibleNative(int isTemperature, double value, double maximumTemperature);
}
