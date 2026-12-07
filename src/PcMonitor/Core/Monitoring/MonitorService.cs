using System.Diagnostics;
using System.Security.Principal;
using LibreHardwareMonitor.Hardware;
using PcMonitor.Core.Diagnostics;

namespace PcMonitor.Core;

/// <summary>
/// Опрашивает все доступные датчики компьютера в фоновом потоке
/// и передаёт снимки значений в интерфейс.
/// </summary>
public sealed partial class MonitorService : IDisposable
{
    private readonly object _sync = new();
    private CancellationTokenSource? _cts;
    private Thread? _thread;
    private bool _stopping;
    private volatile bool _paused;
    private int _rustBridgeWarningReported;
    private int _firstFullSnapshotLogged;
    private readonly HashSet<string> _reportedSensorReadFailures = new(StringComparer.Ordinal);

    /// <summary>Управляемые вентиляторы: идентификатор датчика — интерфейс управления.</summary>
    private readonly Dictionary<string, (IControl Control, string Hardware, string Name)> _controls = new(StringComparer.Ordinal);
    private readonly object _controlSync = new();

    /// <summary>Обновить список управляемых вентиляторов (вызывается при опросе).</summary>
    private void TrackControls(IEnumerable<(IHardware Hardware, ISensor Sensor)> sensors)
    {
        lock (_controlSync)
        {
            _controls.Clear();
            foreach ((IHardware hardware, ISensor sensor) in sensors)
            {
                if (sensor.Control is null) continue;
                string id = sensor.Identifier.ToString();
                _controls[id] = (sensor.Control, hardware.Name, string.IsNullOrWhiteSpace(sensor.Name) ? LocalizationManager.Get(LocalizationKeys.MonitorUnknownFan) : sensor.Name);
            }
        }
    }

    /// <summary>Список управляемых вентиляторов: идентификатор, устройство, название, текущий режим.</summary>
    public IReadOnlyList<FanControlInfo> FanControls()
    {
        lock (_controlSync)
        {
            return _controls
                .Select(pair => new FanControlInfo(
                    pair.Key,
                    pair.Value.Hardware,
                    pair.Value.Name,
                    pair.Value.Control.ControlMode.ToString(),
                    pair.Value.Control.SoftwareValue,
                    RpmForControl(pair.Key),
                    RpmIdForControl(pair.Key),
                    _fanStates.TryGetValue(pair.Key, out FanRuntime? state) ? state.Status : string.Empty))
                .ToList();
        }
    }

    /// <summary>
    /// Прямое управление вентилятором: значение в процентах.
    /// Возвращает описание результата; исключения не выбрасываются.
    /// </summary>
    public string SetFanPercent(string id, float percent)
    {
        lock (_controlSync)
        {
            if (!_controls.TryGetValue(id, out (IControl Control, string Hardware, string Name) entry))
                return LocalizationManager.Get(LocalizationKeys.FanUnavailableAdmin);

            try
            {
                if (!float.IsFinite(percent)) return LocalizationManager.Get(LocalizationKeys.FanInvalidPwm);
                _fanProfiles.Remove(id);
                _fanStates.Remove(id);
                float applied = Math.Clamp(percent, 0f, 100f);
                entry.Control.SetSoftware(applied);
                return LocalizationManager.Format(LocalizationKeys.FanSetSuccess, null, entry.Name, applied, LocalizationManager.Get(LocalizationKeys.FansModeManual));
            }
            catch (Exception ex)
            {
                return LocalizationManager.Format(LocalizationKeys.FanSetFailed, null, entry.Name, ex.Message);
            }
        }
    }

    /// <summary>Возвращает управление вентилятором драйверу (автоматический режим).</summary>
    public string RestoreFan(string id)
    {
        lock (_controlSync)
        {
            if (!_controls.TryGetValue(id, out (IControl Control, string Hardware, string Name) entry))
                return LocalizationManager.Get(LocalizationKeys.FanUnavailable);

            try
            {
                _fanProfiles.Remove(id);
                _fanStates.Remove(id);
                entry.Control.SetDefault();
                return LocalizationManager.Format(LocalizationKeys.FanRestoreSuccess, null, entry.Name);
            }
            catch (Exception ex)
            {
                return LocalizationManager.Format(LocalizationKeys.FanRestoreFailed, null, entry.Name, ex.Message);
            }
        }
    }

    /// <summary>Возвращает автоматический режим всем управляемым вентиляторам.</summary>
    public string RestoreAllFans()
    {
        int count = 0;
        List<string> errors = new();

        lock (_controlSync)
        {
            _fanProfiles.Clear();
            _fanStates.Clear();
            foreach ((string id, (IControl Control, string Hardware, string Name) entry) in _controls)
            {
                try
                {
                    entry.Control.SetDefault();
                    count++;
                }
                catch (Exception ex)
                {
                    errors.Add(LocalizationManager.Format(LocalizationKeys.FanSetFailed, null, entry.Name, ex.Message));
                }
            }
        }

        return errors.Count == 0
            ? LocalizationManager.Format(LocalizationKeys.FanRestoreAllSuccess, null, count)
            : LocalizationManager.Format(LocalizationKeys.FanRestoreAllPartial, null, count, errors.Count, string.Join("; ", errors));
    }

    /// <summary>Интервал опроса.</summary>
    public TimeSpan Interval { get; set; } = TimeSpan.FromSeconds(1);

    public bool IsElevated { get; } = new WindowsPrincipal(WindowsIdentity.GetCurrent())
        .IsInRole(WindowsBuiltInRole.Administrator);

    public bool IsRunning => _thread is { IsAlive: true };

    public bool IsPaused
    {
        get => _paused;
        set => _paused = value;
    }

    /// <summary>Железо перечислено, датчики доступны.</summary>
    public event Action? Started;

    /// <summary>Очередной снимок показаний (вызывается из фонового потока).</summary>
    public event Action<IReadOnlyList<SensorReading>, DateTime>? SnapshotReady;

    /// <summary>Ошибка инициализации или опроса.</summary>
    public event Action<string>? Failed;

    public event Action<string, string>? FailedLocalized;

    /// <summary>Предупреждение необязательного источника данных.</summary>
    public event Action<string>? Warning;

    /// <summary>Ошибка чтения конкретного датчика: устройство, датчик, причина.</summary>
    public event Action<string, string, string>? SensorReadFailed;

    public void Start()
    {
        lock (_sync)
        {
            if (_stopping || IsRunning) return;
            _cts?.Dispose();
            _cts = new CancellationTokenSource();
            _thread = new Thread(() => Loop(_cts.Token))
            {
                IsBackground = true,
                Name = "PcMonitor.Sensors",
                Priority = ThreadPriority.Normal,
            };
            _thread.Start();
            _fanWatchdog ??= new System.Threading.Timer(_ => CheckFanWatchdog(), null, 1000, 1000);
        }
    }

    public void Stop()
    {
        Thread? thread;
        CancellationTokenSource? cts;
        lock (_sync)
        {
            if (_stopping) return;
            _stopping = true;
            cts = _cts;
            cts?.Cancel();
            thread = _thread;
        }

        if (thread == Thread.CurrentThread ||
            (thread is { IsAlive: true } && !thread.Join(TimeSpan.FromSeconds(3))))
        {
            if (thread is not null)
            {
                _ = Task.Run(() =>
                {
                    thread.Join();
                    CompleteStop(thread, cts);
                });
                return;
            }
        }

        CompleteStop(thread, cts);
    }

    private void CompleteStop(Thread? thread, CancellationTokenSource? cts)
    {
        try
        {
            RustMonitorBridge.Stop();
            _fanWatchdog?.Dispose();
            _fanWatchdog = null;
            RestoreAllFans();
        }
        finally
        {
            lock (_sync)
            {
                if (ReferenceEquals(_thread, thread)) _thread = null;
                if (ReferenceEquals(_cts, cts))
                {
                    _cts?.Dispose();
                    _cts = null;
                }
                _stopping = false;
            }
        }
    }

    private void Loop(CancellationToken token)
    {
        try
        {
            RunLoop(token);
        }
        finally
        {
            OnLoopExited();
        }
    }

    private void OnLoopExited()
    {
        Thread thread = Thread.CurrentThread;
        CancellationTokenSource? cts;
        lock (_sync)
        {
            if (!ReferenceEquals(_thread, thread) || _stopping) return;
            _stopping = true;
            cts = _cts;
        }

        CompleteStop(thread, cts);
    }

    private void RunLoop(CancellationToken token)
    {
        StartupDiagnostics.Mark("monitor.loop.begin");
        var computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMemoryEnabled = true,
            IsMotherboardEnabled = true,
            IsControllerEnabled = true,
            IsNetworkEnabled = true,
            IsStorageEnabled = true,
            IsPsuEnabled = true,
            IsBatteryEnabled = true,
            IsPowerMonitorEnabled = true,
        };
        StartupDiagnostics.Mark("hardware.sources.configured: cpu,gpu,memory,motherboard,controller,network,storage,psu,battery,powermonitor");

        _ = Task.Run(() =>
        {
            try
            {
                IReadOnlyList<SensorReading> early = RustMonitorBridge.Collect(out _);
                if (!token.IsCancellationRequested && early.Count > 0)
                {
                    StartupDiagnostics.Mark($"rust.first.snapshot ({early.Count} sensors)");
                    SnapshotReady?.Invoke(early, DateTime.Now);
                }
            }
            catch
            {
                // Полный сбор через основной backend продолжится независимо.
            }
        });

        try
        {
            StartupDiagnostics.Mark("librehardwaremonitor.open.begin");
            computer.Open();
            StartupDiagnostics.Mark("librehardwaremonitor.open.end");
            StartupDiagnostics.Mark("monitor.ready");
        }
        catch (Exception ex)
        {
            try
            {
                computer.Close();
            }
            catch
            {
                // Освобождаем ресурсы backend, который мог открыться частично.
            }
            ReportFailure(LocalizationKeys.SensorInitializationFailed, ex.Message);
            return;
        }

        try
        {
            Started?.Invoke();
        }
        catch (Exception ex)
        {
            Failed?.Invoke(ex.Message);
            FailedLocalized?.Invoke(ex.Message, ex.Message);
        }

        bool extendedOpened = true;
        var stopwatch = new Stopwatch();
        while (!token.IsCancellationRequested)
        {
            if (_paused)
            {
                RustMonitorBridge.Stop();
                ReleaseFanHardware();
                if (token.WaitHandle.WaitOne(TimeSpan.FromMilliseconds(150))) break;
                continue;
            }

            stopwatch.Restart();
            IReadOnlyList<SensorReading> readings;
            try
            {
                readings = Collect(computer);
                if (extendedOpened && Interlocked.Exchange(ref _firstFullSnapshotLogged, 1) == 0)
                {
                    StartupDiagnostics.Mark($"first.full.hardware.snapshot ({readings.Count} sensors)");
                    int valued = readings.Count(static reading => reading.Value.HasValue);
                    int unique = readings.Select(static reading => reading.Id).Distinct(StringComparer.Ordinal).Count();
                    string groups = string.Join(",", readings
                        .GroupBy(static reading => reading.HardwareType)
                        .OrderBy(static group => group.Key.ToString(), StringComparer.Ordinal)
                        .Select(static group => $"{group.Key}={group.Count()}"));
                    StartupDiagnostics.Mark($"hardware.snapshot.stats: valued={valued};unique={unique};duplicates={readings.Count - unique};types={groups}");
                    string duplicates = string.Join(" | ", readings
                        .GroupBy(static reading => reading.Id, StringComparer.Ordinal)
                        .Where(static group => group.Count() > 1)
                        .Select(static group => $"{group.Key}=[{string.Join(" + ", group.Select(static reading => reading.Hardware))}]"));
                    if (duplicates.Length > 0)
                        StartupDiagnostics.Mark($"hardware.snapshot.duplicate.ids: {duplicates}");
                }
            }
            catch (Exception ex)
            {
                ReportFailure(LocalizationKeys.SensorReadFailed, ex.Message);
                break;
            }

            try
            {
                SnapshotReady?.Invoke(readings, DateTime.Now);
            }
            catch
            {
                // Ошибки подписчика не должны останавливать опрос.
            }

            TimeSpan wait = Interval - stopwatch.Elapsed;
            if (wait > TimeSpan.FromMilliseconds(10))
            {
                if (token.WaitHandle.WaitOne(wait)) break;
            }
            else
            {
                if (token.WaitHandle.WaitOne(5)) break;
            }
        }

        try
        {
            lock (_controlSync)
            {
                RestoreAllFans();
                computer.Close();
                _controls.Clear();
            }
        }
        catch
        {
            // Игнорируем ошибки закрытия драйвера.
        }
    }

    private List<SensorReading> Collect(Computer computer)
    {
        var list = new List<SensorReading>(512);
        var controls = new List<(IHardware Hardware, ISensor Sensor)>();

        lock (_controlSync)
        {
            foreach (IHardware hardware in computer.Hardware)
                CollectHardware(hardware, list, null, controls);
            TrackControls(controls);
            ApplyFanProfiles(list);
        }

        // Показания Rust добавляются к исходному драйверному источнику до переноса
        // полного набора аппаратных датчиков и управления вентиляторами.
        IReadOnlyList<SensorReading> rustReadings = RustMonitorBridge.Collect(out string? rustError);
        list.AddRange(rustReadings);
        if (rustError is not null && Interlocked.Exchange(ref _rustBridgeWarningReported, 1) == 0)
        {
            try { Warning?.Invoke(rustError); }
            catch { /* Диагностический подписчик не должен останавливать сбор данных. */ }
        }

        // Список управляемых вентиляторов обновляем на каждом опросе: он нужен
        // для прямого управления оборотами из интерфейса и из авто-теста.
        return list;
    }

    private void CollectHardware(IHardware hardware, List<SensorReading> list, string? parentName,
        List<(IHardware Hardware, ISensor Sensor)>? controls)
    {
        string hardwareName = string.IsNullOrWhiteSpace(hardware.Name) ? LocalizationManager.Get(LocalizationKeys.MonitorUnknownDevice) : hardware.Name;
        string fullName = parentName is null ? hardwareName : parentName + " · " + hardwareName;
        string group = SensorCatalog.HardwareGroupName(hardware.HardwareType);

        try
        {
            hardware.Accept(UpdateVisitor.Instance);
        }
        catch
        {
            // Часть устройств может быть недоступна без прав администратора — продолжаем.
        }

        foreach (ISensor sensor in hardware.Sensors)
        {
            string sensorName = "Unknown sensor";
            string sensorId = $"{hardwareName}/{sensorName}";
            try
            {
                sensorName = string.IsNullOrWhiteSpace(sensor.Name) ? sensor.SensorType.ToString() : sensor.Name;
                sensorId = sensor.Identifier.ToString();
                float? value = sensor.Value;
                if (value.HasValue && (float.IsNaN(value.Value) || float.IsInfinity(value.Value)))
                    value = null;

                if (sensor.Control is not null) controls?.Add((hardware, sensor));

                list.Add(new SensorReading
                {
                    Id = sensorId,
                    Hardware = fullName,
                    OwnName = hardwareName,
                    HardwareGroup = group,
                    HardwareType = hardware.HardwareType,
                    SensorType = sensor.SensorType,
                    SensorName = sensorName,
                    Value = value,
                    Min = sensor.Min ?? 0,
                    Max = sensor.Max ?? 0,
                });
                _reportedSensorReadFailures.Remove(sensorId);
            }
            catch (Exception exception)
            {
                ReportSensorReadFailure(sensorId, hardwareName, sensorName, exception);
            }
        }

        foreach (IHardware sub in hardware.SubHardware)
            CollectHardware(sub, list, fullName, controls);
    }

    private void ReportFailure(string key, string reason)
    {
        try
        {
            string english = LocalizationManager.Format(key, "en-US", reason);
            string localized = LocalizationManager.Format(key, LocalizationManager.Language, reason);
            Failed?.Invoke(localized);
            FailedLocalized?.Invoke(english, localized);
        }
        catch
        {
            // Diagnostic listeners must not interrupt monitoring.
        }
    }

    private void ReportSensorReadFailure(string sensorId, string hardware, string sensor, Exception exception)
    {
        if (!_reportedSensorReadFailures.Add(sensorId)) return;
        try
        {
            SensorReadFailed?.Invoke(hardware, sensor, $"{exception.GetType().Name}: {exception.Message}");
        }
        catch
        {
            // Diagnostic listeners must not interrupt sensor collection.
        }
    }

    public void Dispose() => Stop();
}
