using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PcMonitor.Core.Diagnostics;

internal sealed record StartupHardwareSnapshot(
    string CpuModel,
    string GpuModels,
    string InstalledRam,
    string GpuDrivers,
    string WindowsRelease,
    string WindowsBuild,
    string WindowsVersion);

internal static class StartupHardwareCollector
{
    private const string WindowsVersionRegistryPath = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";

    internal static StartupHardwareSnapshot Collect()
    {
        (string release, string build, string version) = ReadWindowsBuild();
        return new StartupHardwareSnapshot(
            ReadCpuModel(),
            ReadGpuModels(),
            ReadInstalledRam(),
            ReadGpuDrivers(),
            release,
            build,
            version);
    }

    private static string ReadCpuModel()
    {
        try
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(
                @"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            return (key?.GetValue("ProcessorNameString") as string)?.Trim() ?? "—";
        }
        catch
        {
            return "—";
        }
    }

    private static string ReadGpuModels() => ReadGpuProperty("Name");

    private static string ReadGpuDrivers() => ReadGpuProperty("DriverVersion");

    private static string ReadGpuProperty(string property)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, DriverVersion FROM Win32_VideoController");
            searcher.Options.Timeout = TimeSpan.FromSeconds(5);
            using ManagementObjectCollection devices = searcher.Get();

            List<string> values = new();
            foreach (ManagementObject device in devices)
            {
                using (device)
                {
                    string? value = Convert.ToString(device[property], CultureInfo.InvariantCulture)?.Trim();
                    if (!string.IsNullOrWhiteSpace(value))
                        values.Add(value);
                }
            }

            return values.Count == 0 ? "—" : string.Join(" | ", values.Distinct(StringComparer.OrdinalIgnoreCase));
        }
        catch
        {
            return "—";
        }
    }

    private static string ReadInstalledRam()
    {
        MemoryStatusEx status = new() { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (!GlobalMemoryStatusEx(ref status)) return "—";

        double gigabytes = status.TotalPhysical / (1024d * 1024d * 1024d);
        return $"{gigabytes.ToString("0.#", CultureInfo.InvariantCulture)} GB";
    }

    private static (string Release, string Build, string Version) ReadWindowsBuild()
    {
        string version = Environment.OSVersion.Version.ToString();
        try
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(WindowsVersionRegistryPath);
            string displayVersion = Convert.ToString(key?.GetValue("DisplayVersion"), CultureInfo.InvariantCulture) ?? "—";
            string build = Convert.ToString(key?.GetValue("CurrentBuildNumber"), CultureInfo.InvariantCulture) ?? "—";
            string? revision = Convert.ToString(key?.GetValue("UBR"), CultureInfo.InvariantCulture);
            string fullBuild = string.IsNullOrWhiteSpace(revision) ? build : $"{build}.{revision}";
            return (displayVersion, fullBuild, version);
        }
        catch
        {
            return ("—", "—", version);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        internal uint Length;
        internal uint MemoryLoad;
        internal ulong TotalPhysical;
        internal ulong AvailablePhysical;
        internal ulong TotalPageFile;
        internal ulong AvailablePageFile;
        internal ulong TotalVirtual;
        internal ulong AvailableVirtual;
        internal ulong AvailableExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
}
