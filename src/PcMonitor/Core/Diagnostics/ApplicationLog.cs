using System.Diagnostics;
using System.Globalization;
using System.Text;
using PcMonitor.Core;

namespace PcMonitor.Core.Diagnostics;

internal readonly record struct LocalizedLogValue(object English, object Localized);

internal static class ApplicationLog
{
    private const string TimestampFormat = "yyyy-MM-dd HH:mm:ss zzz";
    private const int TimestampLength = 26;
    private static readonly TimeSpan Retention = TimeSpan.FromDays(3);
    private static readonly TimeSpan FlushInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan RetentionSweepInterval = TimeSpan.FromHours(24);
    private static readonly object Sync = new();
    private static readonly Queue<string> RecentLines = new();
    private static string? _path;
    private static string? _fatalPath;
    private static string? _sessionPath;
    private static string? _fatalMarkerPath;
    private static string? _sessionId;
    private static StreamWriter? _writer;
    private static System.Threading.Timer? _flushTimer;
    private static DateTimeOffset _lastFlushUtc;
    private static DateTimeOffset _nextRetentionSweepUtc;
    private static bool _hasPendingWrites;
    private static bool _initialized;
    private static bool _useRustStore;
    private static ObservedSettings? _observedSettings;

    internal static void Initialize()
    {
        lock (Sync)
        {
            if (_initialized) return;

            try
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                if (string.IsNullOrWhiteSpace(appData))
                    appData = Environment.GetEnvironmentVariable("APPDATA") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

                string directory = Path.Combine(appData, "PcMonitor");
                Directory.CreateDirectory(directory);
                string logPath = Path.Combine(directory, "log.txt");
                string fatalPath = Path.Combine(directory, "fatal.log");
                string sessionPath = Path.Combine(directory, "session.active");
                string fatalMarkerPath = Path.Combine(directory, "session.fatal");
                _path = logPath;
                _fatalPath = fatalPath;
                _sessionPath = sessionPath;
                _fatalMarkerPath = fatalMarkerPath;

                DateTimeOffset now = DateTimeOffset.Now;
                string sessionId = Guid.NewGuid().ToString("N");
                string sessionMarker = $"{sessionId}\t{DateTimeOffset.UtcNow:O}\t{Environment.ProcessId}";
                bool rustReady = RustDiagnosticLogBridge.TryInitialize(
                    logPath,
                    fatalPath,
                    sessionPath,
                    fatalMarkerPath,
                    sessionId,
                    sessionMarker,
                    now.ToUnixTimeMilliseconds(),
                    out RustDiagnosticLogResponse? rustResponse);

                if (rustReady && rustResponse is not null)
                {
                    _useRustStore = true;
                    _sessionId = sessionId;
                    if (rustResponse.RemovedEntries > 0)
                        AppendRawLocked(FormatLine("WARN", LocalizationKeys.LogTruncated, new object[] { rustResponse.RemovedEntries }, now));
                    if (rustResponse.PreviousSession != 0)
                    {
                        string recoveryKey = rustResponse.PreviousSession == 2
                            ? LocalizationKeys.LogPreviousCrash
                            : LocalizationKeys.LogPreviousUnclean;
                        AppendRawLocked(FormatLine("WARN", recoveryKey, Array.Empty<object>(), now));
                    }
                }
                else
                {
                    _useRustStore = false;
                    int removed = PruneExpiredEntriesLocked(now);
                    OpenWriterLocked();
                    if (removed > 0)
                        AppendRawLocked(FormatLine("WARN", LocalizationKeys.LogTruncated, new object[] { removed }, now));

                    RecoverPreviousSessionLocked();
                    _sessionId = sessionId;
                    WriteMarkerSynchronously(sessionPath, sessionMarker);
                }

                _nextRetentionSweepUtc = DateTimeOffset.UtcNow + RetentionSweepInterval;
                _lastFlushUtc = DateTimeOffset.UtcNow;
                _initialized = true;
                _flushTimer = new System.Threading.Timer(
                    static _ => FlushBufferedWrites(),
                    null,
                    FlushInterval,
                    FlushInterval);
            }
            catch (Exception exception)
            {
                Trace.TraceError("Could not initialize the application log: {0}", exception);
                CloseWriterLocked();
                _initialized = false;
            }
        }
    }

    internal static void ObserveSettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ObservedSettings current = ObservedSettings.From(settings);
        bool changed;

        lock (Sync)
        {
            changed = _observedSettings is not null && _observedSettings.Value != current;
            _observedSettings = current;
        }

        if (!changed) return;
        LocalizedLogValue csvState = ResourceValue(
            current.CsvEnabled ? LocalizationKeys.LogEnabled : LocalizationKeys.LogDisabled);
        string language = LocalizationManager.Language;
        LocalizedLogValue temperatureProfiles = new(
            FormatThresholdProfiles(settings, "en-US"),
            FormatThresholdProfiles(settings, language));
        Information(
            LocalizationKeys.LogSettingsChanged,
            current.IntervalMilliseconds,
            current.CsvSampleIntervalSeconds,
            csvState,
            current.CpuWarning,
            current.CpuCritical,
            current.GpuWarning,
            current.GpuCritical,
            current.StorageWarning,
            current.StorageCritical,
            current.LoadWarningPercent,
            current.LowDiskSpaceWarningGb,
            temperatureProfiles);
    }

    internal static void Information(string key, params object[] arguments) =>
        Write("INFO", key, false, false, arguments);

    internal static void Warning(string key, params object[] arguments) =>
        Write("WARN", key, false, false, arguments);

    internal static LocalizedLogValue DurationValue(TimeSpan duration)
    {
        long hours = Math.Max(0, (long)duration.TotalHours);
        return FormatValue(
            LocalizationKeys.LogDuration,
            hours,
            Math.Max(0, duration.Minutes),
            Math.Max(0, duration.Seconds));
    }

    internal static LocalizedLogValue ResourceValue(string key) => new(
        LocalizationManager.Get(key, "en-US"),
        LocalizationManager.Get(key, LocalizationManager.Language));

    internal static LocalizedLogValue TextValue(string value) => new(
        LocalizationManager.T(value, "en-US"),
        LocalizationManager.T(value, LocalizationManager.Language));

    internal static LocalizedLogValue FormatValue(string key, params object[] arguments) => new(
        LocalizationManager.Format(key, "en-US", arguments),
        LocalizationManager.Format(key, LocalizationManager.Language, arguments));

    internal static void Error(string key, Exception exception) =>
        Write("ERROR", key, flushImmediately: false, durable: false,
            exception.GetType().Name, exception.Message);

    internal static void ErrorLocalized(string key, params object[] arguments) =>
        Write("ERROR", key, flushImmediately: false, durable: false, arguments);

    internal static void Error(string key, string details) =>
        Write("ERROR", key, flushImmediately: false, durable: false, details);

    internal static void Error(string key, string sensor, string reason) =>
        Write("ERROR", key, flushImmediately: false, durable: false, sensor, reason);

    internal static void Fatal(string key, Exception exception)
    {
        Write("FATAL", key, flushImmediately: true, durable: true,
            exception.GetType().Name, exception.Message);
        WriteFatalSnapshot();
    }

    internal static void Fatal(string key, string details)
    {
        Write("FATAL", key, flushImmediately: true, durable: true, details);
        WriteFatalSnapshot();
    }

    internal static void EndSession(string reasonKey, TimeSpan duration)
    {
        lock (Sync)
        {
            if (_useRustStore)
            {
                try
                {
                    string stoppedLine = FormatLine(
                        "INFO",
                        LocalizationKeys.LogApplicationStopped,
                        new object[] { ResourceValue(reasonKey), DurationValue(duration) },
                        DateTimeOffset.Now);
                    if (!RustDiagnosticLogBridge.TryEndSession(stoppedLine, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()))
                    {
                        Trace.TraceError("Rust diagnostic log could not finalize the current session.");
                        RustDiagnosticLogBridge.TryClose(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                    }
                    _useRustStore = false;
                    _hasPendingWrites = false;
                }
                catch (Exception exception)
                {
                    Trace.TraceError("Could not finalize the Rust diagnostic log: {0}", exception);
                }
                finally
                {
                    _useRustStore = false;
                    _hasPendingWrites = false;
                    _flushTimer?.Dispose();
                    _flushTimer = null;
                    _initialized = false;
                }
                return;
            }

            bool fatalRecorded = IsCurrentSessionFatalLocked();
            if (!fatalRecorded)
            {
                Write("INFO", LocalizationKeys.LogApplicationStopped,
                    flushImmediately: true, durable: true,
                    ResourceValue(reasonKey), DurationValue(duration));
            }

            try
            {
                FlushLocked(durable: true);
                CloseWriterLocked();
                if (!fatalRecorded && _sessionPath is not null && File.Exists(_sessionPath))
                    File.Delete(_sessionPath);
            }
            catch (Exception exception)
            {
                Trace.TraceError("Could not finalize the application log: {0}", exception);
            }
            finally
            {
                _flushTimer?.Dispose();
                _flushTimer = null;
                _initialized = false;
            }
        }
    }

    private static void Write(string level, string key, bool flushImmediately, bool durable, params object[] arguments)
    {
        if (!_initialized) Initialize();

        lock (Sync)
        {
            try
            {
                if (!_initialized || (!_useRustStore && _writer is null)) return;

                DateTimeOffset now = DateTimeOffset.Now;
                if (!_useRustStore && DateTimeOffset.UtcNow >= _nextRetentionSweepUtc)
                    RunRetentionSweepLocked(now);

                AppendRawLocked(FormatLine(level, key, arguments, now));
                if (flushImmediately || DateTimeOffset.UtcNow - _lastFlushUtc >= FlushInterval)
                    FlushLocked(durable);
            }
            catch (Exception exception)
            {
                Trace.TraceError("Could not write the application log: {0}", exception);
            }
        }
    }

    private static string FormatThresholdProfiles(AppSettings settings, string language) =>
        string.Join("; ", settings.Thresholds
            .OrderBy(static pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => $"{LocalizationManager.T(pair.Key, language)} {LocalizationManager.FormatNumber(pair.Value.Warning, language)}/{LocalizationManager.FormatNumber(pair.Value.Critical, language)} °C"));

    private static string FormatLine(string level, string key, object[] arguments, DateTimeOffset timestamp)
    {
        string language = LocalizationManager.Language;
        string english = LocalizationManager.Format(key, "en-US", SelectArguments(arguments, "en-US"));
        string message = IsEnglish(language)
            ? $"EN: {english}"
            : $"EN: {english} | {LanguageCode(language)}: {LocalizationManager.Format(key, language, SelectArguments(arguments, language))}";
        message = NormalizeLine(message);
        return $"{timestamp.ToString(TimestampFormat, CultureInfo.InvariantCulture)} [{level}] {message}";
    }

    private static object[] SelectArguments(object[] arguments, string language) => arguments
        .Select(argument => argument is LocalizedLogValue localized
            ? IsEnglish(language) ? localized.English : localized.Localized
            : argument)
        .ToArray();

    private static void AppendRawLocked(string line)
    {
        if (_useRustStore)
        {
            long nowMillis = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (!RustDiagnosticLogBridge.TryAppend(line, nowMillis, out int removedEntries))
            {
                Trace.TraceError("Rust diagnostic log append failed; switching to the managed sink.");
                SwitchToManagedStoreLocked(nowMillis);
                AppendManagedRawLocked(line);
                return;
            }

            RecordRecentLineLocked(line);
            _hasPendingWrites = true;
            if (removedEntries > 0)
            {
                string notice = FormatLine(
                    "WARN",
                    LocalizationKeys.LogTruncated,
                    new object[] { removedEntries },
                    DateTimeOffset.Now);
                if (RustDiagnosticLogBridge.TryAppend(notice, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), out _))
                {
                    RecordRecentLineLocked(notice);
                }
                else
                {
                    SwitchToManagedStoreLocked(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                    AppendManagedRawLocked(notice);
                }
            }
            return;
        }

        AppendManagedRawLocked(line);
    }

    private static void AppendManagedRawLocked(string line)
    {
        _writer?.WriteLine(line);
        _hasPendingWrites = true;
        RecordRecentLineLocked(line);
    }

    private static void RecordRecentLineLocked(string line)
    {
        RecentLines.Enqueue(line);
        while (RecentLines.Count > 64)
            RecentLines.Dequeue();
    }

    private static void OpenWriterLocked()
    {
        if (_path is null) return;
        var stream = new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite, 4096, FileOptions.SequentialScan);
        _writer = new StreamWriter(stream, new UTF8Encoding(false), 4096);
    }

    private static void CloseWriterLocked()
    {
        if (_useRustStore)
        {
            RustDiagnosticLogBridge.TryClose(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            _useRustStore = false;
        }
        _writer?.Dispose();
        _writer = null;
        _hasPendingWrites = false;
    }

    private static void FlushLocked(bool durable)
    {
        if (_useRustStore)
        {
            if (!_hasPendingWrites) return;
            long nowMillis = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (RustDiagnosticLogBridge.TryFlush(durable, nowMillis))
            {
                _hasPendingWrites = false;
                _lastFlushUtc = DateTimeOffset.UtcNow;
            }
            else
            {
                Trace.TraceError("Rust diagnostic log flush failed; switching to the managed sink.");
                SwitchToManagedStoreLocked(nowMillis);
            }
            return;
        }

        if (_writer is null || !_hasPendingWrites) return;
        _writer.Flush();
        if (durable && _writer.BaseStream is FileStream fileStream)
            fileStream.Flush(flushToDisk: true);
        _hasPendingWrites = false;
        _lastFlushUtc = DateTimeOffset.UtcNow;
    }

    private static void SwitchToManagedStoreLocked(long nowMillis)
    {
        RustDiagnosticLogBridge.TryClose(nowMillis);
        _useRustStore = false;
        _hasPendingWrites = false;
        _writer = null;
        OpenWriterLocked();
    }

    private static void FlushBufferedWrites()
    {
        lock (Sync)
        {
            if (!_initialized || !_hasPendingWrites) return;
            try
            {
                FlushLocked(durable: false);
            }
            catch (Exception exception)
            {
                Trace.TraceError("Could not flush the application log: {0}", exception);
            }
        }
    }

    private static int PruneExpiredEntriesLocked(DateTimeOffset now)
    {
        if (_path is null || !File.Exists(_path)) return 0;

        DateTimeOffset cutoff = now - Retention;
        string[] existing = File.ReadAllLines(_path, Encoding.UTF8);
        List<string> retained = existing
            .Where(line => !TryReadTimestamp(line, out DateTimeOffset timestamp) || timestamp >= cutoff)
            .ToList();
        int removed = existing.Length - retained.Count;
        if (removed == 0) return 0;

        string temporaryPath = _path + ".tmp";
        File.WriteAllLines(temporaryPath, retained, new UTF8Encoding(false));
        File.Move(temporaryPath, _path, overwrite: true);
        return removed;
    }

    private static void RunRetentionSweepLocked(DateTimeOffset now)
    {
        FlushLocked(durable: false);
        CloseWriterLocked();

        int removed = 0;
        try
        {
            removed = PruneExpiredEntriesLocked(now);
        }
        finally
        {
            OpenWriterLocked();
            _nextRetentionSweepUtc = DateTimeOffset.UtcNow + RetentionSweepInterval;
        }

        if (removed > 0)
            AppendRawLocked(FormatLine("WARN", LocalizationKeys.LogTruncated, new object[] { removed }, now));
    }

    private static void RecoverPreviousSessionLocked()
    {
        if (_sessionPath is null || !File.Exists(_sessionPath)) return;

        string previousId = File.ReadLines(_sessionPath, Encoding.UTF8).FirstOrDefault()?.Split('\t')[0] ?? string.Empty;
        if (previousId.Length == 0) return;

        bool wasCrash = _fatalMarkerPath is not null && File.Exists(_fatalMarkerPath) &&
                        string.Equals(File.ReadAllText(_fatalMarkerPath, Encoding.UTF8).Trim(), previousId, StringComparison.Ordinal);
        string key = wasCrash ? LocalizationKeys.LogPreviousCrash : LocalizationKeys.LogPreviousUnclean;
        AppendRawLocked(FormatLine("WARN", key, Array.Empty<object>(), DateTimeOffset.Now));
    }

    private static void WriteFatalSnapshot()
    {
        lock (Sync)
        {
            try
            {
                if (_fatalPath is null) return;
                string header = $"--- Fatal snapshot {DateTimeOffset.Now.ToString(TimestampFormat, CultureInfo.InvariantCulture)}; session {_sessionId ?? "unknown"} ---";
                if (_useRustStore && RustDiagnosticLogBridge.TryWriteFatalSnapshot(
                        header,
                        DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()))
                {
                    return;
                }
                if (_useRustStore)
                {
                    Trace.TraceError("Rust diagnostic log could not write the fatal snapshot; switching to the managed sink.");
                    SwitchToManagedStoreLocked(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                }
                FlushLocked(durable: true);

                using var stream = new FileStream(_fatalPath, FileMode.Create, FileAccess.Write, FileShare.Read, 4096, FileOptions.WriteThrough);
                using var writer = new StreamWriter(stream, new UTF8Encoding(false), 4096, leaveOpen: true);
                writer.WriteLine(header);
                foreach (string line in RecentLines)
                    writer.WriteLine(line);
                writer.Flush();
                stream.Flush(flushToDisk: true);

                if (_fatalMarkerPath is not null && _sessionId is not null)
                    WriteMarkerSynchronously(_fatalMarkerPath, _sessionId);
            }
            catch (Exception exception)
            {
                Trace.TraceError("Could not write the fatal log: {0}", exception);
            }
        }
    }

    private static bool IsCurrentSessionFatalLocked()
    {
        try
        {
            return _fatalMarkerPath is not null && _sessionId is not null && File.Exists(_fatalMarkerPath) &&
                   string.Equals(File.ReadAllText(_fatalMarkerPath, Encoding.UTF8).Trim(), _sessionId, StringComparison.Ordinal);
        }
        catch (Exception exception)
        {
            Trace.TraceError("Could not read the fatal-session marker: {0}", exception);
            return false;
        }
    }

    private static void WriteMarkerSynchronously(string path, string contents)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(contents);
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read, 1024, FileOptions.WriteThrough);
        stream.Write(bytes);
        stream.Flush(flushToDisk: true);
    }

    private static bool TryReadTimestamp(string line, out DateTimeOffset timestamp)
    {
        timestamp = default;
        return line.Length >= TimestampLength && DateTimeOffset.TryParseExact(
            line.AsSpan(0, TimestampLength),
            TimestampFormat,
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out timestamp);
    }

    private static bool IsEnglish(string language) =>
        language.Equals("en-US", StringComparison.OrdinalIgnoreCase) ||
        language.Equals("en-GB", StringComparison.OrdinalIgnoreCase);

    private static string LanguageCode(string language) => language switch
    {
        "ru" or "ru-RU" => "RU",
        "zh-CN" => "ZH",
        _ => "EN",
    };

    private static string NormalizeLine(string message) =>
        message.Replace('\r', ' ').Replace('\n', ' ').Trim();

    private readonly record struct ObservedSettings(
        int IntervalMilliseconds,
        int CsvSampleIntervalSeconds,
        bool CsvEnabled,
        double CpuWarning,
        double CpuCritical,
        double GpuWarning,
        double GpuCritical,
        double StorageWarning,
        double StorageCritical,
        double LoadWarningPercent,
        double LowDiskSpaceWarningGb,
        string TemperatureProfileSignature)
    {
        internal static ObservedSettings From(AppSettings settings)
        {
            ThresholdProfile cpu = settings.ThresholdsFor("Процессор");
            ThresholdProfile gpu = settings.ThresholdsFor("Видеокарта");
            ThresholdProfile storage = settings.ThresholdsFor("Накопители");
            return new ObservedSettings(
                settings.IntervalMs,
                settings.CsvSampleIntervalSeconds,
                settings.LogToCsv,
                cpu.Warning,
                cpu.Critical,
                gpu.Warning,
                gpu.Critical,
                storage.Warning,
                storage.Critical,
                settings.LoadWarningThresholdPercent,
                settings.LowDiskSpaceWarningGb,
                string.Join("|", settings.Thresholds
                    .OrderBy(static pair => pair.Key, StringComparer.Ordinal)
                    .Select(static pair => FormattableString.Invariant($"{pair.Key}:{pair.Value.Warning:R}/{pair.Value.Critical:R}"))));
        }
    }
}
