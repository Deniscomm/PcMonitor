using System.IO;
using System.Text;
using System.Text.Json;

namespace PcMonitor.Core;

public sealed record VersionHistoryState(string CurrentVersion, string? PreviousVersion);

public static class VersionHistory
{
    private const string ApplicationDirectoryName = "PcMonitor";
    private const string VersionDirectoryName = "version";
    private const string StateFileName = "version.json";
    private static readonly object Sync = new();
    private static readonly JsonSerializerOptions SerializerOptions = new() { WriteIndented = true };
    private static VersionHistoryState _current = CreateCurrentState();

    public static VersionHistoryState Current => Volatile.Read(ref _current);

    public static VersionHistoryState Initialize()
    {
        lock (Sync)
        {
            string currentVersion = GetCurrentVersion();
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(localAppData))
                return SetCurrent(new VersionHistoryState(currentVersion, null));

            string directory = Path.Combine(localAppData, ApplicationDirectoryName, VersionDirectoryName);
            string statePath = Path.Combine(directory, StateFileName);

            try
            {
                Directory.CreateDirectory(directory);
                VersionHistoryState? previous = ReadState(statePath);
                if (previous is not null &&
                    string.Equals(previous.CurrentVersion, currentVersion, StringComparison.Ordinal))
                {
                    return SetCurrent(previous);
                }

                var state = new VersionHistoryState(currentVersion, previous?.CurrentVersion);
                WriteState(statePath, state);
                return SetCurrent(state);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return SetCurrent(new VersionHistoryState(currentVersion, null));
            }
        }
    }

    private static VersionHistoryState? ReadState(string path)
    {
        if (!File.Exists(path)) return null;

        try
        {
            return JsonSerializer.Deserialize<VersionHistoryState>(File.ReadAllText(path));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void WriteState(string path, VersionHistoryState state)
    {
        string temporaryPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            string json = JsonSerializer.Serialize(state, SerializerOptions);
            File.WriteAllText(temporaryPath, json, new UTF8Encoding(false));
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }

    private static VersionHistoryState CreateCurrentState() => new(GetCurrentVersion(), null);

    private static VersionHistoryState SetCurrent(VersionHistoryState state)
    {
        Volatile.Write(ref _current, state);
        return state;
    }

    private static string GetCurrentVersion()
    {
        Version version = typeof(VersionHistory).Assembly.GetName().Version ?? new Version(0, 0, 0);
        return $"{version.Major}.{version.Minor}.{Math.Max(version.Build, 0)}";
    }
}
