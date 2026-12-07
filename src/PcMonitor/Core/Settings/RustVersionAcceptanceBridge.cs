using System.IO;
using System.Runtime.InteropServices;

namespace PcMonitor.Core;

internal static class RustVersionAcceptanceBridge
{
    private const string LibraryName = "pcmonitor_core";
    private static readonly string DirectoryPath = GetDirectoryPath();
    private static readonly string CurrentVersion = GetCurrentVersion();
    private static readonly VersionAcceptanceStore FallbackStore = VersionAcceptanceStore.CreateForCurrentVersion();
    private static int _nativeUnavailable;

    internal static bool ShouldShowIndicator()
    {
        if (Volatile.Read(ref _nativeUnavailable) == 0)
        {
            try
            {
                int result = ShouldShowIndicatorNative(DirectoryPath, CurrentVersion);
                if (result is 0 or 1) return result != 0;
            }
            catch (Exception exception) when (IsNativeUnavailable(exception))
            {
                Volatile.Write(ref _nativeUnavailable, 1);
            }
        }

        return FallbackStore.ShouldShowIndicator();
    }

    internal static void AcceptCurrentVersion()
    {
        if (Volatile.Read(ref _nativeUnavailable) == 0)
        {
            try
            {
                if (AcceptCurrentVersionNative(DirectoryPath, CurrentVersion) == 0) return;
            }
            catch (Exception exception) when (IsNativeUnavailable(exception))
            {
                Volatile.Write(ref _nativeUnavailable, 1);
            }
        }

        FallbackStore.AcceptCurrentVersion();
    }

    private static string GetDirectoryPath()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return string.IsNullOrWhiteSpace(localAppData)
            ? string.Empty
            : Path.Combine(localAppData, "PcMonitor", "AcceptVersion");
    }

    private static string GetCurrentVersion()
    {
        Version version = typeof(RustVersionAcceptanceBridge).Assembly.GetName().Version ?? new Version(0, 0, 0);
        return $"{version.Major}.{version.Minor}.{Math.Max(version.Build, 0)}";
    }

    private static bool IsNativeUnavailable(Exception exception) =>
        exception is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException;

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_update_acceptance_v1_should_show")]
    private static extern int ShouldShowIndicatorNative(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string directory,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string version);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true,
        EntryPoint = "pcmonitor_update_acceptance_v1_accept_current")]
    private static extern int AcceptCurrentVersionNative(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string directory,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string version);
}
