using PcMonitor.Core;

namespace PcMonitor.Core.Diagnostics;

internal enum ThresholdAlertTransition
{
    Started,
    SeverityChanged,
    Recovered,
}

internal readonly record struct ThresholdAlertEvent(
    ThresholdAlertTransition Transition,
    string SensorName,
    string? SensorNameKey,
    string SeverityKey,
    string PreviousSeverityKey,
    double Value,
    double Threshold,
    string Unit,
    TimeSpan Duration);

internal sealed class ThresholdAlertTracker
{
    private const int MissingSampleLimit = 3;
    private const int CriticalLoadPercent = 100;
    private readonly Dictionary<string, AlertState> _active = new(StringComparer.Ordinal);
    private RustAlertPolicyState _nativeState = new();
    private bool _nativePolicyFailed;

    internal IReadOnlyList<ThresholdAlertEvent> Observe(
        IReadOnlyList<SensorRow> rows,
        AppSettings settings,
        DateTime timestamp)
    {
        Dictionary<string, AlertMeasurement> current = BuildMeasurements(rows, settings);
        List<ThresholdAlertEvent> fallback = ObserveManaged(current, timestamp);
        if (_nativePolicyFailed) return fallback;

        RustAlertMeasurement[] measurements = current
            .Select(static pair => new RustAlertMeasurement
            {
                Id = pair.Key,
                Name = pair.Value.Name,
                NameKey = pair.Value.NameKey,
                Value = pair.Value.Value,
                WarningThreshold = pair.Value.WarningThreshold,
                CriticalThreshold = pair.Value.CriticalThreshold,
                Unit = pair.Value.Unit,
            })
            .ToArray();
        if (!RustDiagnosticsPolicyBridge.TryObserveAlerts(
                _nativeState,
                measurements,
                timestamp.Ticks,
                out RustAlertPolicyResponse? response)
            || response?.State is null
            || response.Events is null)
        {
            _nativePolicyFailed = true;
            return fallback;
        }

        List<ThresholdAlertEvent> nativeEvents = new(response.Events.Length);
        foreach (RustAlertEvent nativeEvent in response.Events)
        {
            if (!TryConvertEvent(nativeEvent, out ThresholdAlertEvent converted))
            {
                _nativePolicyFailed = true;
                return fallback;
            }
            nativeEvents.Add(converted);
        }

        _nativeState = response.State;
        return nativeEvents;
    }

    private List<ThresholdAlertEvent> ObserveManaged(
        Dictionary<string, AlertMeasurement> current,
        DateTime timestamp)
    {
        List<ThresholdAlertEvent> events = new();

        foreach ((string id, AlertMeasurement measurement) in current)
        {
            int level = RustDiagnosticsPolicyBridge.AlertLevel(
                measurement.Value,
                measurement.WarningThreshold,
                measurement.CriticalThreshold);

            if (!_active.TryGetValue(id, out AlertState? state))
            {
                if (level == 0) continue;
                state = new AlertState(measurement, level, timestamp);
                _active.Add(id, state);
                events.Add(CreateEvent(ThresholdAlertTransition.Started, measurement, level, 0, TimeSpan.Zero));
                continue;
            }

            state.MissingSamples = 0;
            if (level == 0)
            {
                events.Add(CreateEvent(
                    ThresholdAlertTransition.Recovered,
                    state.Measurement,
                    0,
                    state.Level,
                    timestamp - state.StartedAt));
                _active.Remove(id);
                continue;
            }

            if (level != state.Level)
            {
                events.Add(CreateEvent(
                    ThresholdAlertTransition.SeverityChanged,
                    measurement,
                    level,
                    state.Level,
                    timestamp - state.StartedAt));
                state.Level = level;
            }

            state.Measurement = measurement;
        }

        foreach ((string id, AlertState state) in _active.ToArray())
        {
            if (current.ContainsKey(id)) continue;
            if (++state.MissingSamples < MissingSampleLimit) continue;

            events.Add(CreateEvent(
                ThresholdAlertTransition.Recovered,
                state.Measurement,
                0,
                state.Level,
                timestamp - state.StartedAt));
            _active.Remove(id);
        }

        return events;
    }

    private static Dictionary<string, AlertMeasurement> BuildMeasurements(
        IReadOnlyList<SensorRow> rows,
        AppSettings settings)
    {
        Dictionary<string, AlertMeasurement> result = new(StringComparer.Ordinal);

        foreach (SensorRow row in rows)
        {
            if (!row.IsMeasurement || row.Type != LibreHardwareMonitor.Hardware.SensorType.Temperature ||
                row.DisplayValue is not { } value)
                continue;

            ThresholdProfile profile = settings.ThresholdsFor(row.HardwareGroup);
            string name = $"{row.Hardware} / {row.DisplayName}";
            result[$"sensor:{row.Id}"] = new AlertMeasurement(
                name,
                null,
                value,
                profile.Warning,
                profile.Critical,
                row.Unit);
        }

        AddLoadMetric(result, rows, MetricCatalog.CpuLoad, LocalizationKeys.LogMetricCpuLoad, settings.LoadWarningThresholdPercent);
        AddLoadMetric(result, rows, MetricCatalog.GpuLoad, LocalizationKeys.LogMetricGpuLoad, settings.LoadWarningThresholdPercent);
        AddLoadMetric(result, rows, MetricCatalog.RamLoad, LocalizationKeys.LogMetricRamLoad, settings.LoadWarningThresholdPercent);
        return result;
    }

    private static void AddLoadMetric(
        Dictionary<string, AlertMeasurement> result,
        IReadOnlyList<SensorRow> rows,
        string metricKey,
        string labelKey,
        double warningThreshold)
    {
        MetricDefinition? metric = MetricCatalog.Find(metricKey);
        double? value = metric?.Resolve(rows);
        if (metric is null || value is not double measured) return;

        result[$"metric:{metricKey}"] = new AlertMeasurement(
            LocalizationManager.Get(labelKey),
            labelKey,
            measured,
            warningThreshold,
            CriticalLoadPercent,
            metric.Unit);
    }

    private static bool TryConvertEvent(RustAlertEvent nativeEvent, out ThresholdAlertEvent result)
    {
        ThresholdAlertTransition? transition = nativeEvent.Transition switch
        {
            0 => ThresholdAlertTransition.Started,
            1 => ThresholdAlertTransition.SeverityChanged,
            2 => ThresholdAlertTransition.Recovered,
            _ => null,
        };
        if (transition is null || nativeEvent.SeverityLevel is < 0 or > 2 ||
            nativeEvent.PreviousSeverityLevel is < 0 or > 2 ||
            !double.IsFinite(nativeEvent.Value) || !double.IsFinite(nativeEvent.Threshold) ||
            nativeEvent.DurationTicks < 0)
        {
            result = default;
            return false;
        }

        result = new ThresholdAlertEvent(
            transition.Value,
            nativeEvent.SensorName,
            nativeEvent.SensorNameKey,
            LevelKey(nativeEvent.SeverityLevel),
            LevelKey(nativeEvent.PreviousSeverityLevel),
            nativeEvent.Value,
            nativeEvent.Threshold,
            nativeEvent.Unit,
            TimeSpan.FromTicks(nativeEvent.DurationTicks));
        return true;
    }

    private static ThresholdAlertEvent CreateEvent(
        ThresholdAlertTransition transition,
        AlertMeasurement measurement,
        int level,
        int previousLevel,
        TimeSpan duration)
    {
        string severityKey = LevelKey(level);
        string previousSeverityKey = LevelKey(previousLevel);
        double threshold = level == 2 ? measurement.CriticalThreshold : measurement.WarningThreshold;
        return new ThresholdAlertEvent(
            transition,
            measurement.Name,
            measurement.NameKey,
            severityKey,
            previousSeverityKey,
            measurement.Value,
            threshold,
            measurement.Unit,
            duration);
    }

    private static string LevelKey(int level) => level switch
    {
        2 => LocalizationKeys.LogSeverityCritical,
        1 => LocalizationKeys.LogSeverityWarning,
        _ => LocalizationKeys.LogSeverityNormal,
    };

    private sealed record AlertMeasurement(
        string Name,
        string? NameKey,
        double Value,
        double WarningThreshold,
        double CriticalThreshold,
        string Unit);

    private sealed class AlertState(AlertMeasurement measurement, int level, DateTime startedAt)
    {
        internal AlertMeasurement Measurement { get; set; } = measurement;
        internal int Level { get; set; } = level;
        internal DateTime StartedAt { get; } = startedAt;
        internal int MissingSamples { get; set; }
    }
}
