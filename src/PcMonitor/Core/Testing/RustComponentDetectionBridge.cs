using System.Runtime.InteropServices;

namespace PcMonitor.Core.Testing;

internal static class RustComponentDetectionBridge
{
    private const string LibraryName = "pcmonitor_core";
    private static readonly string[] DeviceMarkers = ["npu", "neural", "ai boost", "ryzen ai", "hexagon", "vpu"];
    private static readonly string[] CpuMarkers = ["Core Ultra", "Ryzen AI"];
    private static int _nativeUnavailable;

    internal static bool IsNpuDeviceName(string name) =>
        Matches(name, IsNpuDeviceNameNative, DeviceMarkers);

    internal static bool CpuSuggestsIntegratedNpu(string name) =>
        Matches(name, CpuSuggestsIntegratedNpuNative, CpuMarkers);

    private static bool Matches(string name, Func<string, int> nativeMatcher, IReadOnlyList<string> markers)
    {
        if (Volatile.Read(ref _nativeUnavailable) == 0)
        {
            try
            {
                int result = nativeMatcher(name);
                if (result is 0 or 1) return result != 0;
            }
            catch (Exception exception) when (IsNativeUnavailable(exception))
            {
                Volatile.Write(ref _nativeUnavailable, 1);
            }
        }

        return markers.Any(marker => name.Contains(marker, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsNativeUnavailable(Exception exception) =>
        exception is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException;

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_component_detection_v1_is_npu_device_name")]
    [SuppressGCTransition]
    private static extern int IsNpuDeviceNameNative([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_component_detection_v1_cpu_suggests_integrated_npu")]
    [SuppressGCTransition]
    private static extern int CpuSuggestsIntegratedNpuNative([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
}
