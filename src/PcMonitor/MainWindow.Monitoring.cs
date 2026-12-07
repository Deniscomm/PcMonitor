using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Media;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Navigation;
using System.Windows.Threading;
using Microsoft.Win32;
using PcMonitor.Core;
using PcMonitor.Core.Diagnostics;
using PcMonitor.Views;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace PcMonitor;

/// <summary>Функциональная часть главного окна, выделенная для независимых изменений.</summary>
public partial class MainWindow
{
        private void OnSnapshotReady(IReadOnlyList<SensorReading> readings, DateTime timestamp)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Background,
                    new Action<IReadOnlyList<SensorReading>, DateTime>(ApplySnapshot), readings, timestamp);
                return;
            }

            ApplySnapshot(readings, timestamp);
        }
        private void ApplySnapshot(IReadOnlyList<SensorReading> readings, DateTime timestamp)
        {
            if (Interlocked.Exchange(ref _firstSnapshotApplied, 1) == 0)
                StartupDiagnostics.Mark($"first.snapshot.applied ({readings.Count} sensors)");

            bool structureChanged = false;

            foreach (SensorReading reading in readings)
            {
                if (_context.ById.TryGetValue(reading.Id, out SensorRow? row))
                {
                    row.Apply(reading, _settings);
                    continue;
                }

                _settings.SensorOverrides.TryGetValue(reading.Id, out SensorOverride? rule);
                row = new SensorRow(reading, _settings, rule);
                _context.ById[reading.Id] = row;
                _context.Rows.Add(row);
                structureChanged = true;
            }

            if (structureChanged) Sensors.NotifyStructureChanged();

            SensorInventoryChange inventoryChange = _sensorPresenceTracker.Observe(readings);
            if (inventoryChange.Appeared.Count > 0 || inventoryChange.Disappeared.Count > 0)
            {
                ApplicationLog.Information(
                    LocalizationKeys.LogSensorInventoryChanged,
                    ApplicationLog.TextValue(string.Join("; ", inventoryChange.Appeared)),
                    ApplicationLog.TextValue(string.Join("; ", inventoryChange.Disappeared)));
            }

            _context.LastUpdate = timestamp;
            // Каталог метрик сам применяет правила IsMeasurement. Передаём полный
            // снимок, чтобы агрегаты не терялись из-за раннего фильтра источника.
            List<SensorRow> measurements = _context.Rows.ToList();
            HashSet<string> currentSensorIds = readings
                .Where(static reading => reading.Value.HasValue)
                .Select(static reading => reading.Id)
                .ToHashSet(StringComparer.Ordinal);
            List<SensorRow> currentMeasurements = measurements
                .Where(row => currentSensorIds.Contains(row.Id))
                .ToList();
            foreach (ThresholdAlertEvent alert in _thresholdAlertTracker.Observe(currentMeasurements, _settings, timestamp))
                LogThresholdAlert(alert);

            foreach (TileViewModel tile in _context.Tiles)
                tile.Update(measurements, _settings);

            _context.RaiseUpdated();
            UpdateStatus(timestamp);
            CheckAlarms();

            if (timestamp - _lastApplicationLogSnapshot >= TimeSpan.FromMinutes(5))
            {
                _lastApplicationLogSnapshot = timestamp;
                ApplicationLog.Information(
                    LocalizationKeys.LogMonitoringSnapshot,
                    readings.Count,
                    measurements.Count(row => row.HasValue),
                    MetricValue(MetricCatalog.CpuTemperature, measurements),
                    MetricValue(MetricCatalog.CpuLoad, measurements),
                    MetricValue(MetricCatalog.GpuTemperature, measurements),
                    MetricValue(MetricCatalog.GpuLoad, measurements),
                    MetricValue(MetricCatalog.RamLoad, measurements));
            }

            if (_logger is not null)
            {
                CheckDiskSpace(timestamp);
                TimeSpan sampleInterval = TimeSpan.FromSeconds(Math.Clamp(_settings.CsvSampleIntervalSeconds, 1, 60));
                if (timestamp - _lastCsvSample >= sampleInterval)
                {
                    _lastCsvSample = timestamp;
                    try
                    {
                        _logger.WriteSnapshot(readings, timestamp);
                    }
                    catch (Exception ex)
                    {
                        ApplicationLog.Error(LocalizationKeys.LogCsvWriteFailed, ex);
                        StopLogging();
                        SetStatus(LocalizationManager.Get(LocalizationKeys.CsvStopped).Replace("{0}", ex.Message, StringComparison.Ordinal));
                    }
                }
            }
        }
        private void OnServiceFailed(string englishMessage, string localizedMessage)
        {
            ApplicationLog.ErrorLocalized(
                LocalizationKeys.LogMonitoringFailed,
                new LocalizedLogValue(englishMessage, localizedMessage));
            Dispatcher.BeginInvoke(new Action(() => SetStatus(
                string.Format(LocalizationManager.Get(LocalizationKeys.SensorError), localizedMessage), Theme.Bad)));
        }

        private void OnServiceWarning(string message)
        {
            LocalizedLogValue details = message == LocalizationKeys.LogRustMonitorMissingExecutable
                ? ApplicationLog.ResourceValue(message)
                : ApplicationLog.TextValue(message);
            ApplicationLog.Warning(LocalizationKeys.LogRustMonitorUnavailable, details);
        }

        private void OnSensorReadFailed(string hardware, string sensor, string reason) =>
            ApplicationLog.ErrorLocalized(
                LocalizationKeys.LogSensorReadFailed,
                ApplicationLog.TextValue($"{hardware} / {sensor}"),
                reason);

        private void LogThresholdAlert(ThresholdAlertEvent alert)
        {
            LocalizedLogValue sensorName = alert.SensorNameKey is { } sensorNameKey
                ? ApplicationLog.ResourceValue(sensorNameKey)
                : ApplicationLog.TextValue(alert.SensorName);
            LocalizedLogValue severity = ApplicationLog.ResourceValue(alert.SeverityKey);
            LocalizedLogValue previousSeverity = ApplicationLog.ResourceValue(alert.PreviousSeverityKey);
            LocalizedLogValue duration = ApplicationLog.DurationValue(alert.Duration);
            switch (alert.Transition)
            {
                case ThresholdAlertTransition.Started:
                    ApplicationLog.Warning(
                        LocalizationKeys.LogAlertTriggered,
                        sensorName,
                        severity,
                        alert.Value,
                        alert.Unit,
                        alert.Threshold);
                    break;
                case ThresholdAlertTransition.SeverityChanged:
                    ApplicationLog.Warning(
                        LocalizationKeys.LogAlertSeverityChanged,
                        sensorName,
                        previousSeverity,
                        severity,
                        alert.Value,
                        alert.Unit,
                        alert.Threshold,
                        duration);
                    break;
                case ThresholdAlertTransition.Recovered:
                    ApplicationLog.Information(
                        LocalizationKeys.LogAlertRecovered,
                        sensorName,
                        alert.Value,
                        alert.Unit,
                        duration);
                    break;
            }
        }

        private void CheckDiskSpace(DateTime timestamp)
        {
            if (timestamp - _lastDiskSpaceCheck < TimeSpan.FromMinutes(1)) return;
            _lastDiskSpaceCheck = timestamp;

            try
            {
                if (_logger is null) return;
                string? root = Path.GetPathRoot(Path.GetFullPath(_logger.FilePath));
                if (string.IsNullOrWhiteSpace(root))
                    throw new IOException("The CSV destination has no drive root.");

                var drive = new DriveInfo(root);
                double freeGigabytes = drive.AvailableFreeSpace / (1024d * 1024d * 1024d);
                bool isLow = freeGigabytes < _settings.LowDiskSpaceWarningGb;
                if (_diskSpaceWarningActive != isLow)
                {
                    if (isLow)
                    {
                        ApplicationLog.Warning(
                            LocalizationKeys.LogDiskSpaceLow,
                            root,
                            freeGigabytes,
                            _settings.LowDiskSpaceWarningGb);
                    }
                    else if (_diskSpaceWarningActive == true)
                    {
                        ApplicationLog.Information(LocalizationKeys.LogDiskSpaceRecovered, freeGigabytes, root);
                    }

                    _diskSpaceWarningActive = isLow;
                }
            }
            catch (Exception exception)
            {
                if (timestamp - _lastDiskSpaceErrorLog < TimeSpan.FromMinutes(15)) return;
                _lastDiskSpaceErrorLog = timestamp;
                ApplicationLog.Error(
                    LocalizationKeys.LogDiskSpaceCheckFailed,
                    $"{exception.GetType().Name}: {exception.Message}");
            }
        }

        private static string MetricValue(string key, IReadOnlyList<SensorRow> rows)
        {
            MetricDefinition? metric = MetricCatalog.Aggregates.FirstOrDefault(candidate => candidate.Key == key);
            double? value = metric?.Resolve(rows);
            if (value is not double measured) return "—";

            string formatted = measured.ToString("0.#", CultureInfo.InvariantCulture);
            string unit = metric?.Unit ?? string.Empty;
            return string.IsNullOrWhiteSpace(unit) ? formatted : $"{formatted} {unit}";
        }

        private void SetStatus(string text) => SetStatus(text, Theme.TextDim);

        private void SetStatus(string text, System.Windows.Media.Brush brush)
        {
            StatusLeft.Text = text;
            StatusLeft.Foreground = brush;
        }
        private void UpdateStatus(DateTime timestamp)
        {
            if (_service.IsPaused)
            {
                StatusLeft.Text = string.Format(LocalizationManager.Get(LocalizationKeys.Paused), _context.Rows.Count, timestamp.ToString("HH:mm:ss"));
                return;
            }

            int withValues = _context.Rows.Count(r => r.HasValue);
            StatusLeft.Foreground = Theme.TextDim;
            StatusLeft.Text = string.Format(LocalizationManager.Get(LocalizationKeys.MonitoringSummary), _context.Rows.Count, withValues, _context.Tiles.Count, timestamp.ToString("HH:mm:ss"), _settings.Interval.TotalSeconds.ToString("0.#"));
            if (_logger is not null && (LocalizationManager.Language is "ru" or "ru-RU"))
                StatusLeft.Text += $" · запись: {Path.GetFileName(_logger.FilePath)}";
        }
        private void CheckAlarms()
        {
            List<SensorRow> alerts = _context.Rows.Where(r => r.IsAlert).ToList();
            if (alerts.Count == 0)
            {
                StatusRight.Text = LocalizationManager.Get(LocalizationKeys.TemperaturesNormal);
                StatusRight.Foreground = Theme.Good;
                return;
            }

            double max = alerts.Max(r => r.DisplayValue ?? 0);
            StatusRight.Text = string.Format(LocalizationManager.Get(LocalizationKeys.TemperatureExceeded), alerts.Count, max);
            StatusRight.Foreground = Theme.Bad;

            if (_settings.AlarmSound && (DateTime.Now - _lastAlarm).TotalSeconds > 30)
            {
                _lastAlarm = DateTime.Now;
                try
                {
                    SystemSounds.Exclamation.Play();
                }
                catch
                {
                    // Звук может быть недоступен — это не критично.
                }
            }
        }
        private void AddTileForSensor(SensorRow row)
        {
            var proposed = new TileConfig
            {
                MetricKey = MetricCatalog.SensorPrefix + row.Id,
                Title = row.DisplayName,
                Visual = row.HasBar ? TileVisual.Bar : TileVisual.Value,
            };

            var editor = new TileEditorWindow(_context.Rows, proposed) { Owner = this };
            if (editor.ShowDialog() != true || editor.Result is null) return;

            _context.AddTile(editor.Result);
            SetStatus(string.Format(LocalizationManager.Get(LocalizationKeys.SensorTileAdded), row.DisplayName), Theme.Good);
            Tabs.SelectedIndex = 1;
        }
}
