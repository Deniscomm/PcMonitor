using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace PcMonitor.Core;

internal sealed class VersionAcceptanceStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new() { WriteIndented = true };
    private readonly string? _directoryPath;
    private readonly Version _currentVersion;
    private readonly object _sync = new();

    public VersionAcceptanceStore(string? directoryPath, Version currentVersion)
    {
        ArgumentNullException.ThrowIfNull(currentVersion);
        _directoryPath = directoryPath;
        _currentVersion = Normalize(currentVersion);
    }

    public static VersionAcceptanceStore CreateForCurrentVersion()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string? directoryPath = string.IsNullOrWhiteSpace(localAppData)
            ? null
            : Path.Combine(localAppData, "PcMonitor", "AcceptVersion");
        Version assemblyVersion = typeof(VersionAcceptanceStore).Assembly.GetName().Version ?? new Version(0, 0, 0);
        return new VersionAcceptanceStore(directoryPath, assemblyVersion);
    }

    public bool ShouldShowIndicator()
    {
        if (_directoryPath is null) return true;

        lock (_sync)
        {
            try
            {
                Directory.CreateDirectory(_directoryPath);
                string currentPath = GetStatePath(_currentVersion);
                if (!File.Exists(currentPath)) WriteState(currentPath, accepted: false);

                foreach (string statePath in Directory.EnumerateFiles(_directoryPath, "*.json"))
                {
                    if (!TryGetVersion(statePath, out Version storedVersion) ||
                        storedVersion.CompareTo(_currentVersion) < 0)
                    {
                        continue;
                    }

                    if (ReadAccepted(statePath)) return false;
                }

                return true;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Trace.TraceError("Could not read update acceptance state: {0}", exception);
                return true;
            }
        }
    }

    public bool AcceptCurrentVersion()
    {
        if (_directoryPath is null) return false;

        lock (_sync)
        {
            try
            {
                Directory.CreateDirectory(_directoryPath);
                string currentPath = GetStatePath(_currentVersion);
                if (!ReadAccepted(currentPath)) WriteState(currentPath, accepted: true);
                return true;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Trace.TraceError("Could not save update acceptance state: {0}", exception);
                return false;
            }
        }
    }

    private string GetStatePath(Version version) => Path.Combine(_directoryPath!, $"{version}.json");

    private static bool ReadAccepted(string path)
    {
        if (!File.Exists(path)) return false;

        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
            return document.RootElement.ValueKind == JsonValueKind.Object &&
                   document.RootElement.TryGetProperty("accepted", out JsonElement value) &&
                   value.ValueKind == JsonValueKind.True;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static void WriteState(string path, bool accepted)
    {
        string temporaryPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            string json = JsonSerializer.Serialize(new Dictionary<string, bool> { ["accepted"] = accepted }, SerializerOptions);
            File.WriteAllText(temporaryPath, json, new UTF8Encoding(false));
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }

    private static bool TryGetVersion(string path, out Version version)
    {
        if (!Version.TryParse(Path.GetFileNameWithoutExtension(path), out Version? parsed) || parsed is null)
        {
            version = new Version(0, 0, 0);
            return false;
        }

        version = Normalize(parsed);
        return true;
    }

    private static Version Normalize(Version version) =>
        new(version.Major, version.Minor, Math.Max(version.Build, 0));
}
