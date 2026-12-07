using System.Runtime.InteropServices;

namespace PcMonitor.Core;

internal enum TestComponentStorageKind
{
    Nvme,
    Hdd,
    Sata,
}

internal static class RustStoragePolicyBridge
{
    private const string LibraryName = "pcmonitor_core";
    private const int Other = 5;
    private static int _nativeUnavailable;

    internal static double UsedPercent(double sizeGb, double freeGb)
    {
        if (Volatile.Read(ref _nativeUnavailable) == 0)
        {
            try
            {
                return UsedPercentNative(sizeGb, freeGb);
            }
            catch (Exception exception) when (IsNativeUnavailable(exception))
            {
                Volatile.Write(ref _nativeUnavailable, 1);
            }
        }

        return sizeGb > 0 ? (sizeGb - freeGb) / sizeGb * 100 : 0;
    }

    internal static bool IsDiskUnhealthy(string healthStatus, double readErrors, double writeErrors)
    {
        if (Volatile.Read(ref _nativeUnavailable) == 0)
        {
            try
            {
                int result = IsDiskUnhealthyNative(healthStatus, readErrors, writeErrors);
                if (result is 0 or 1) return result != 0;
            }
            catch (Exception exception) when (IsNativeUnavailable(exception))
            {
                Volatile.Write(ref _nativeUnavailable, 1);
            }
        }

        bool healthy = healthStatus.Length == 0 || healthStatus == "0" ||
            healthStatus.Equals("Healthy", StringComparison.OrdinalIgnoreCase);
        return !healthy || readErrors > 0 || writeErrors > 0;
    }

    internal static StorageDeviceKind DetectKind(string busType, string model)
    {
        if (Volatile.Read(ref _nativeUnavailable) == 0)
        {
            try
            {
                int result = DetectKindNative(busType, model);
                if (result is 1 or 2 or 3 or Other) return (StorageDeviceKind)result;
            }
            catch (Exception exception) when (IsNativeUnavailable(exception))
            {
                Volatile.Write(ref _nativeUnavailable, 1);
            }
        }

        if (busType.Contains("NVMe", StringComparison.OrdinalIgnoreCase)) return StorageDeviceKind.Nvme;
        if (busType.Contains("USB", StringComparison.OrdinalIgnoreCase)) return StorageDeviceKind.Other;
        if (busType.Contains("SATA", StringComparison.OrdinalIgnoreCase) ||
            busType.Contains("ATA", StringComparison.OrdinalIgnoreCase))
        {
            return model.Contains("SSD", StringComparison.OrdinalIgnoreCase)
                ? StorageDeviceKind.Sata
                : StorageDeviceKind.Hdd;
        }

        return StorageDeviceKind.Other;
    }

    internal static TestComponentStorageKind ClassifyTestComponent(
        string model,
        string interfaceType,
        string mediaType,
        double sizeGb)
    {
        if (Volatile.Read(ref _nativeUnavailable) == 0)
        {
            try
            {
                int result = ClassifyTestComponentNative(model, interfaceType, mediaType, sizeGb);
                if (result is >= 0 and <= 2) return (TestComponentStorageKind)result;
            }
            catch (Exception exception) when (IsNativeUnavailable(exception))
            {
                Volatile.Write(ref _nativeUnavailable, 1);
            }
        }

        if (model.Contains("NVMe", StringComparison.OrdinalIgnoreCase)) return TestComponentStorageKind.Nvme;
        if (mediaType.Contains("Removable", StringComparison.OrdinalIgnoreCase) ||
            interfaceType.Contains("USB", StringComparison.OrdinalIgnoreCase))
            return TestComponentStorageKind.Sata;
        if (mediaType.Contains("Fixed", StringComparison.OrdinalIgnoreCase) &&
            !model.Contains("SSD", StringComparison.OrdinalIgnoreCase) && sizeGb > 0)
            return TestComponentStorageKind.Hdd;
        return TestComponentStorageKind.Sata;
    }

    private static bool IsNativeUnavailable(Exception exception) =>
        exception is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException;

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_storage_policy_v1_used_percent")]
    [SuppressGCTransition]
    private static extern double UsedPercentNative(double sizeGb, double freeGb);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_storage_policy_v1_detect_kind")]
    private static extern int DetectKindNative(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string busType,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string model);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_storage_policy_v1_classify_test_component")]
    private static extern int ClassifyTestComponentNative(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string model,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string interfaceType,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string mediaType,
        double sizeGb);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_storage_policy_v1_disk_is_unhealthy")]
    private static extern int IsDiskUnhealthyNative(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string healthStatus,
        double readErrors,
        double writeErrors);
}
