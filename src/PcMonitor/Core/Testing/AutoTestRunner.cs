using PcMonitor.Core;
using System.Diagnostics;
using LibreHardwareMonitor.Hardware;
using PcMonitor.Core.Stress;

namespace PcMonitor.Core.Testing;

/// <summary>Текущее состояние авто-теста для интерфейса.</summary>
public sealed record AutoTestProgress(string Phase, int PhaseIndex, int PhaseCount, double Percent, string Status);

/// <summary>
/// Авто-тест компьютера: инвентаризация, замер в простое, нагрузочные фазы
/// (процессор, память, видеокарта, накопители, комбинированная нагрузка),
/// сбор мин/сред/макс по датчикам и вывод вердиктов.
/// </summary>
public sealed class AutoTestRunner
{
    private readonly MonitorContext _context;
    private readonly AutoTestOptions _options;
    private AutoTestReport _report = new();
    private AutoTestPhase? _active;

    public AutoTestRunner(MonitorContext context, AutoTestOptions options)
    {
        _context = context;
        _options = options;
    }

    /// <summary>Внешняя нагрузка на видеокарту (реализуется интерфейсом или Direct3D-движком).</summary>
    public Func<TimeSpan, CancellationToken, (long Errors, string Details)>? GpuWorkload { get; set; }

    /// <summary>Сообщения для журнала интерфейса.</summary>
    public event Action<string>? LogLine;

    /// <summary>Фаза завершена (для отображения в интерфейсе).</summary>
    public event Action<AutoTestPhase>? PhaseCompleted;

    public async Task<AutoTestReport> RunAsync(IProgress<AutoTestProgress>? progress, CancellationToken token)
    {
        _report = new AutoTestReport
        {
            Started = DateTime.Now,
            Operator = Environment.UserName,
            Elevated = _context.Service.IsElevated,
            Machine = $"{Environment.MachineName} · {Environment.OSVersion.VersionString}",
            SelectedComponents = _options.Components,
        };

        _context.Updated += OnSensorsUpdated;
        var total = Stopwatch.StartNew();

        try
        {
            Log(LocalizationManager.Get("autotest.runner.text.8ad76e26f604"));

            // 1. Инвентаризация
            var inventory = new AutoTestPhase(LocalizationManager.Get("autotest.runner.text.074ca0b40485"), LocalizationManager.Get("autotest.runner.text.ba6dbb6084f9"));
            _active = inventory;
            Report(inventory, LocalizationManager.Get("autotest.runner.text.a3fa61c26bdc"));
            List<ComponentInfo> components = await Task.Run(() => ComponentInventory.Collect(_context.Rows.ToList()), token);
            _report.Components.AddRange(components);
            foreach (ComponentInfo component in components)
            {
                Report(inventory, $"{component.Name}: {component.Details}" + (component.Present ? string.Empty : LocalizationManager.Get("autotest.runner.text.b3b3c7e91c8d")));
            }

            inventory.Duration = TimeSpan.Zero;
            Finish(inventory);
            progress?.Report(new AutoTestProgress(inventory.Name, 1, 1, 0.05, LocalizationManager.Get("autotest.runner.text.4027485534ac")));

            var phases = BuildPhasePlan();
            int index = 0;
            foreach ((string name, string description, Func<CancellationToken, Task<string>> workload) in phases)
            {
                if (token.IsCancellationRequested) break;

                var phase = new AutoTestPhase(name, description);
                _active = phase;
                double phaseStart = (double)index / phases.Count;
                double phaseSpan = 1.0 / phases.Count;

                Report(phase, LocalizationManager.Format(LocalizationKeys.AutoTestPhaseStarted, null, name, description));
                progress?.Report(new AutoTestProgress(name, index + 1, phases.Count, phaseStart,
                    LocalizationManager.Format(LocalizationKeys.AutoTestPhaseInProgress, null, description)));

                var watch = Stopwatch.StartNew();
                string notes = string.Empty;
                try
                {
                    notes = await workload(token);
                }
                catch (OperationCanceledException)
                {
                    notes = LocalizationManager.Get("autotest.runner.text.2651049d3a44");
                }
                catch (Exception ex)
                {
                    notes = LocalizationManager.Get("autotest.runner.text.355d75603a67") + ex.Message;
                    phase.Errors++;
                }

                watch.Stop();
                phase.Duration = watch.Elapsed;
                phase.Notes = notes;
                Finish(phase);

                index++;
                progress?.Report(new AutoTestProgress(name, index, phases.Count, phaseStart + phaseSpan,
                    LocalizationManager.Get("autotest.runner.text.15465696c6c9")));
            }

            _active = null;
            total.Stop();
            _report.Duration = total.Elapsed;

            Log(LocalizationManager.Get("autotest.runner.text.678aa73650f7"));
            VerdictEngine.Evaluate(_report, _context.Rows.ToList(), _options);
            Log(LocalizationManager.Format(LocalizationKeys.AutoTestSummary, null, _report.Summary));

            if (_options.SaveReport)
            {
                try
                {
                    string path = HtmlReportWriter.Save(_report);
                    Log(LocalizationManager.Get("autotest.runner.text.74d2e8446ff9") + path);
                }
                catch (Exception ex)
                {
                    Log(LocalizationManager.Get("autotest.runner.text.c2e6e8d27e9e") + ex.Message);
                }
            }

            return _report;
        }
        finally
        {
            _active = null;
            _context.Updated -= OnSensorsUpdated;
        }
    }

    // ============================ План фаз ============================

    private List<(string Name, string Description, Func<CancellationToken, Task<string>> Workload)> BuildPhasePlan()
    {
        var plan = new List<(string, string, Func<CancellationToken, Task<string>>)>();

        plan.Add((LocalizationManager.Get("autotest.runner.text.4c282f571a5e"), LocalizationManager.Get("autotest.runner.text.27a118ab33e1"),
            async ct =>
            {
                await Task.Delay(_options.IdleDuration, ct);
                return LocalizationManager.Format(LocalizationKeys.AutoTestIdleMeasure, null, _options.IdleDuration.TotalSeconds);
            }));

        if (_options.Has(ComponentKind.Cpu))
        {
            plan.Add((LocalizationManager.Get("autotest.runner.text.ef345abf2031"), LocalizationManager.Get("autotest.runner.text.3c6451e38cfe"),
                async ct =>
                {
                    CpuRenderResult result = await Task.Run(
                        () => CpuRenderBenchmark.RunMulti(_options.PhaseDuration, null, null, ct), ct);
                    _report.Log.Add(LocalizationManager.Format(LocalizationKeys.AutoTestCpuBenchLog, null, result.ScoreText, result.Details));
                    return LocalizationManager.Format(LocalizationKeys.AutoTestCpuBenchResult, null, result.ScoreText, result.Details);
                }));
        }

        if (_options.Has(ComponentKind.Ram))
        {
            plan.Add((LocalizationManager.Get("autotest.runner.text.f63c10e017ba"), LocalizationManager.Get("autotest.runner.text.73ec9cdac671"),
                async ct =>
                {
                    List<IStressTest> patterns = StressTestCatalog.ByCategory(StressCategory.Memory).ToList();
                    if (patterns.Count == 0) return LocalizationManager.Get("autotest.runner.text.7e33cce76bd7");

                    var options = new StressOptions
                    {
                        MemoryMegabytes = _options.MemoryMegabytes,
                        DiskPath = _options.DiskPath,
                        DiskBytes = (long)_options.DiskMegabytes * 1024 * 1024,
                        Seed = Environment.TickCount,
                    };

                    var runner = new StressTestRunner();
                    long totalErrors = 0;
                    var notes = new List<string>();

                    foreach (IStressTest test in patterns)
                    {
                        if (ct.IsCancellationRequested) break;

                        // Каждый шаблон идёт своим ходом до истечения отведённого времени,
                        // поэтому проверяются все схемы, а не одна (как было раньше).
                        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        cts.CancelAfter(TimeSpan.FromSeconds(Math.Max(3, _options.MemorySecondsPerPattern)));

                        StressTestResult result = await Task.Run(
                            () => runner.RunAsync(test, options, null, cts.Token), CancellationToken.None);

                        totalErrors += result.TotalErrors;
                        _report.MemoryPatterns.Add(new MemoryPatternResult(
                            test.Name, result.TotalErrors, result.AverageThroughput, result.Duration,
                            result.TotalErrors == 0 ? LocalizationManager.Get("autotest.runner.text.789a34b71712") : LocalizationManager.Get("autotest.runner.text.8b68e2638ca7")));

                        Report(_active!, LocalizationManager.Format(LocalizationKeys.AutoTestMemoryProgress, null, test.Name, result.TotalErrors, result.AverageThroughput));
                    }

                    notes.Add(LocalizationManager.Format(LocalizationKeys.AutoTestMemoryPatternCount, null, _report.MemoryPatterns.Count));
                    AutoTestPhase? phase = _active;
                    if (phase is not null) phase.Errors = totalErrors;

                    return LocalizationManager.Format(LocalizationKeys.AutoTestMemorySummary, null, _report.MemoryPatterns.Count, totalErrors, string.Join(", ", notes));
                }));
        }

        if (_options.Has(ComponentKind.Gpu))
        {
            plan.Add((LocalizationManager.Get("autotest.runner.text.ec2d93ea1ee4"), LocalizationManager.Get("autotest.runner.text.4fb1ad8658ea"),
                async ct =>
                {
                    if (GpuWorkload is null) return LocalizationManager.Get("autotest.runner.text.4a89de3e986d");

                    (long errors, string details) = await Task.Run(
                        () => GpuWorkload(_options.PhaseDuration, ct), ct);

                    AutoTestPhase? phase = _active;
                    if (phase is not null) phase.Errors += errors;
                    return details;
                }));
        }

        if (_options.HasAnyStorage)
        {
            plan.Add((LocalizationManager.Get("autotest.runner.text.41dbd2e98ac0"), LocalizationManager.Get("autotest.runner.text.309ce4aceb17"),
                async ct =>
                {
                    List<StorageDisk> disks = StorageInventory.Collect().ToList();
                    if (_options.RestrictStorageToSelectedDisks)
                        disks = disks.Where(d => _options.StorageDiskIndexes.Contains(d.Index)).ToList();
                    disks = disks.Where(d => d.KindFor(_options.StorageTypeOverrides) switch
                    {
                        StorageDeviceKind.Nvme => _options.Has(ComponentKind.StorageNvme),
                        StorageDeviceKind.Sata => _options.Has(ComponentKind.StorageSata),
                        StorageDeviceKind.Hdd => _options.Has(ComponentKind.StorageHdd),
                        StorageDeviceKind.UsbFlash => _options.Has(ComponentKind.StorageUsb),
                        _ => _options.Has(ComponentKind.StorageOther),
                    }).ToList();

                    if (disks.Count == 0) return LocalizationManager.Get("autotest.runner.text.61a20f1bc067");

                    int megabytes = Math.Clamp(_options.DiskMegabytes, 32, 4096);
                    var summary = new List<string>();

                    foreach (StorageDisk disk in disks)
                    {
                        if (ct.IsCancellationRequested) break;

                        StorageDeviceKind kind = disk.KindFor(_options.StorageTypeOverrides);
                        string deviceLabel = kind switch
                        {
                            StorageDeviceKind.Nvme => "NVMe SSD",
                            StorageDeviceKind.Sata => "SATA SSD",
                            StorageDeviceKind.Hdd => "HDD",
                            StorageDeviceKind.UsbFlash => LocalizationManager.Get("autotest.runner.text.ca5b6bbd1fc7"),
                            _ => LocalizationManager.Get("autotest.runner.text.ff65711ff597"),
                        };

                        string? folder = StorageInventory.TestPathFor(disk);
                        if (folder is null)
                        {
                            _report.DiskResults.Add(new StorageDiskResult($"{disk.Model} [{deviceLabel}]", "—", 0, 0, 0, 0, null, 0,
                                LocalizationManager.Get("autotest.runner.text.8084b1401b68")));
                            continue;
                        }

                        string file = BenchmarkSuite.CreateTempFile(folder, "autotest");
                        var notes = new List<string>();
                        double write = 0, read = 0, randomRead = 0, randomWrite = 0;
                        long errors = 0;

                        try
                        {
                            BenchmarkResult writeResult = await Task.Run(
                                () => BenchmarkSuite.DiskSequentialWrite(file, megabytes, ct), ct);
                            write = writeResult.Value;
                            notes.Add(LocalizationManager.Format(LocalizationKeys.AutoTestDiskWrite, null, writeResult.ValueText, writeResult.Unit));

                            BenchmarkResult readResult = await Task.Run(
                                () => BenchmarkSuite.DiskSequentialRead(file, megabytes, ct), ct);
                            read = readResult.Value;
                            notes.Add(LocalizationManager.Format(LocalizationKeys.AutoTestDiskRead, null, readResult.ValueText, readResult.Unit));

                            BenchmarkResult randomReadResult = await Task.Run(
                                () => BenchmarkSuite.DiskRandom(file, write: false, operations: 2000, ct), ct);
                            randomRead = randomReadResult.Value;
                            notes.Add(LocalizationManager.Format(LocalizationKeys.AutoTestDiskRandomRead, null, randomReadResult.ValueText, randomReadResult.Unit));

                            BenchmarkResult randomWriteResult = await Task.Run(
                                () => BenchmarkSuite.DiskRandom(file, write: true, operations: 1000, ct), ct);
                            randomWrite = randomWriteResult.Value;
                            notes.Add(LocalizationManager.Format(LocalizationKeys.AutoTestDiskRandomWrite, null, randomWriteResult.ValueText, randomWriteResult.Unit));
                        }
                        catch (Exception ex)
                        {
                            errors = 1;
                            notes.Add(LocalizationManager.Get("autotest.runner.text.57e3dab19fd0") + ex.Message);
                        }
                        finally
                        {
                            try
                            {
                                if (File.Exists(file)) File.Delete(file);
                            }
                            catch
                            {
                                // Временный файл мог остаться — не критично.
                            }
                        }

                        double? temperature = TemperatureFor(disk);
                        _report.DiskResults.Add(new StorageDiskResult($"{disk.Model} [{deviceLabel}]",
                            disk.WritableVolumeLetter ?? "—", write, read, randomRead, randomWrite,
                            temperature, errors, string.Join(", ", notes)));

                        summary.Add($"{disk.Model}: {string.Join(", ", notes)}");
                        Report(_active!, $"{disk.Model}: {string.Join(", ", notes)}");

                        AutoTestPhase? phase = _active;
                        if (phase is not null) phase.Errors += errors;
                    }

                    return string.Join(" | ", summary);
                }));
        }

        if (_options.IncludeCombinedLoad && _options.Has(ComponentKind.Cpu) && _options.Has(ComponentKind.Gpu))
        {
            plan.Add((LocalizationManager.Get("autotest.runner.text.2104a3d5fe66"), LocalizationManager.Get("autotest.runner.text.a5599ed6fd3f"),
                async ct =>
                {
                    Task<string> cpuTask = Task.Run(() =>
                    {
                        CpuRenderResult result = CpuRenderBenchmark.RunMulti(_options.PhaseDuration, null, null, ct);
                        return LocalizationManager.Format(LocalizationKeys.AutoTestCpuRenderScore, null, result.ScoreText);
                    }, ct);

                    Task<string> gpuTask = Task.Run(() =>
                    {
                        if (GpuWorkload is null) return LocalizationManager.Get("autotest.runner.text.4a89de3e986d");
                        (long errors, string details) = GpuWorkload(_options.PhaseDuration, ct);
                        AutoTestPhase? phase = _active;
                        if (phase is not null) phase.Errors += errors;
                        return details;
                    }, ct);

                    await Task.WhenAll(cpuTask, gpuTask);
                    return $"{cpuTask.Result}; {gpuTask.Result}";
                }));
        }

        if (_options.Has(ComponentKind.Npu))
        {
            plan.Add((LocalizationManager.Get("autotest.runner.text.56475ba1c483"), LocalizationManager.Get("autotest.runner.text.3c376793e63e"),
                async ct =>
                {
                    bool present = _report.Components.Any(c => c.Kind == ComponentKind.Npu && c.Present);
                    if (!present) return LocalizationManager.Get("autotest.runner.text.30b96b6015f1");

                    double gflops = await Task.Run(() => NpuBenchmark.Run(TimeSpan.FromSeconds(10), ct), ct);
                    return LocalizationManager.Format(LocalizationKeys.AutoTestNpuResult, null, gflops);
                }));
        }

        if (_options.Has(ComponentKind.Fans))
        {
            plan.Add((LocalizationManager.Get("autotest.runner.text.ab83db4aafff"), LocalizationManager.Get("autotest.runner.text.af58eff7765a"),
                async ct =>
                {
                    Dictionary<string, double> idle = FanSnapshot();
                    await Task.Delay(TimeSpan.FromSeconds(5), ct);

                    using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    cts.CancelAfter(TimeSpan.FromSeconds(Math.Max(8, _options.FanLoadSeconds)));

                    Task<string> load = Task.Run(() =>
                    {
                        CpuRenderResult result = CpuRenderBenchmark.RunMulti(
                            TimeSpan.FromSeconds(Math.Max(8, _options.FanLoadSeconds)), null, null, cts.Token);
                        return result.ScoreText;
                    }, cts.Token);

                    var underLoad = new Dictionary<string, double>(StringComparer.Ordinal);
                    while (!load.IsCompleted && !ct.IsCancellationRequested)
                    {
                        foreach ((string fan, double rpm) in FanSnapshot())
                        {
                            underLoad[fan] = underLoad.TryGetValue(fan, out double current)
                                ? Math.Max(current, rpm)
                                : rpm;
                        }

                        await Task.Delay(1000, CancellationToken.None);
                    }

                    try
                    {
                        await load;
                    }
                    catch (OperationCanceledException)
                    {
                        // Нагрузка прервана — используем то, что успели собрать.
                    }

                    var fans = idle.Keys.Union(underLoad.Keys, StringComparer.Ordinal).ToList();
                    int responding = 0;
                    int applicable = 0;

                    foreach (string fan in fans)
                    {
                        double idleRpm = idle.TryGetValue(fan, out double i) ? i : 0;
                        double loadRpm = underLoad.TryGetValue(fan, out double l) ? l : 0;
                        double maximum = Math.Max(idleRpm, loadRpm);

                        bool spins = maximum > 30;
                        bool gpuFan = fan.Contains("GPU", StringComparison.OrdinalIgnoreCase) ||
                                      fan.Contains("Видеокарта", StringComparison.OrdinalIgnoreCase);
                        bool responds = loadRpm > Math.Max(30, idleRpm * 1.05) || (idleRpm <= 1 && loadRpm > 30);

                        // Неподключённые разъёмы и остановленные вентиляторы видеокарты
                        // (режим «нулевых оборотов») — это не неисправность.
                        bool expected = spins || !gpuFan;
                        if (responds) responding++;
                        if (expected) applicable++;

                        string note = !spins
                            ? gpuFan
                                ? LocalizationManager.Get("autotest.runner.text.b00e0f141c02")
                                : LocalizationManager.Get("autotest.runner.text.db8e33a67b2d")
                            : responds
                                ? LocalizationManager.Format(LocalizationKeys.AutoTestFanUp, null, idleRpm, loadRpm)
                                : LocalizationManager.Format(LocalizationKeys.AutoTestFanUnchanged, null, idleRpm, loadRpm);

                        _report.FanResponses.Add(new FanResponse(fan, gpuFan ? LocalizationManager.Get("autotest.runner.text.ec2d93ea1ee4") : LocalizationManager.Get("autotest.runner.text.6675978f1f78"),
                            idleRpm, loadRpm, maximum, responds, expected, note));
                        Report(_active!, $"{fan}: {note}");
                    }

                    return fans.Count == 0
                        ? LocalizationManager.Get("autotest.runner.text.2d3e56ff5225")
                        : LocalizationManager.Format(LocalizationKeys.AutoTestFanSummary, null, fans.Count, applicable, responding);
                }));
        }

        plan.Add((LocalizationManager.Get("autotest.runner.text.df29e62acef3"), LocalizationManager.Get("autotest.runner.text.ce8d5df1e700"),
            async ct =>
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(5, _options.IdleDuration.TotalSeconds / 2)), ct);
                return LocalizationManager.Get("autotest.runner.text.db23713f6ae4");
            }));

        return plan;
    }

    // ============================ Сбор метрик ============================

    /// <summary>Текущие обороты всех вентиляторов: имя датчика — обороты.</summary>
    private Dictionary<string, double> FanSnapshot()
    {
        var result = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (SensorRow row in _context.Rows)
        {
            if (row.Type != SensorType.Fan || !row.DisplayValue.HasValue) continue;

            string name = $"{row.Hardware} · {row.DisplayName}";
            result[name] = result.TryGetValue(name, out double current)
                ? Math.Max(current, row.DisplayValue.Value)
                : row.DisplayValue.Value;
        }

        return result;
    }

    /// <summary>Температура накопителя по модели диска.</summary>
    private double? TemperatureFor(StorageDisk disk)
    {
        string shortModel = disk.Model.Length > 10 ? disk.Model[..10] : disk.Model;

        foreach (SensorRow row in _context.Rows)
        {
            if (row.Type != SensorType.Temperature || !row.IsMeasurement || !row.DisplayValue.HasValue) continue;
            if (row.HardwareGroup != SummaryBuilder.Storage) continue;
            if (row.Hardware.Contains(shortModel, StringComparison.OrdinalIgnoreCase))
                return row.DisplayValue.Value;
        }

        return null;
    }

    private void OnSensorsUpdated()
    {
        if (_active is null) return;
        SampleInto(_active, _context.Rows.ToList());
    }

    private static void SampleInto(AutoTestPhase phase, IReadOnlyList<SensorRow> rows)
    {
        Add(phase, LocalizationManager.Get("autotest.runner.text.b6d6aae3aa4c"), "°C", Max(rows, SummaryBuilder.Cpu, SensorType.Temperature));
        Add(phase, LocalizationManager.Get("autotest.runner.text.9f0945a25736"), "%", First(rows, SummaryBuilder.Cpu, SensorType.Load, "CPU Total"));
        Add(phase, LocalizationManager.Get("autotest.runner.text.51313e5a8280"), LocalizationManager.Get("autotest.runner.text.b6fe8f49e971"), First(rows, SummaryBuilder.Cpu, SensorType.Clock, "Cores (Average)")
            ?? Max(rows, SummaryBuilder.Cpu, SensorType.Clock));
        Add(phase, LocalizationManager.Get("autotest.runner.text.87c01e77fb78"), LocalizationManager.Get("autotest.runner.text.93480c93832a"), First(rows, SummaryBuilder.Cpu, SensorType.Power, "Package"));
        Add(phase, LocalizationManager.Get("autotest.runner.text.8840db9a06d9"), LocalizationManager.Get("autotest.runner.text.b25cd718340a"), Max(rows, SummaryBuilder.Cpu, SensorType.Voltage));

        Add(phase, LocalizationManager.Get("autotest.runner.text.571324022b3f"), "°C", First(rows, SummaryBuilder.Gpu, SensorType.Temperature, "GPU Core")
            ?? Max(rows, SummaryBuilder.Gpu, SensorType.Temperature));
        Add(phase, LocalizationManager.Get("autotest.runner.text.b33e10f24e85"), "°C", First(rows, SummaryBuilder.Gpu, SensorType.Temperature, "Hot Spot"));
        Add(phase, LocalizationManager.Get("autotest.runner.text.51edd88afc55"), "%", First(rows, SummaryBuilder.Gpu, SensorType.Load, "GPU Core"));
        Add(phase, LocalizationManager.Get("autotest.runner.text.ad135b2ebecc"), LocalizationManager.Get("autotest.runner.text.93480c93832a"), First(rows, SummaryBuilder.Gpu, SensorType.Power, "GPU Package"));
        Add(phase, LocalizationManager.Get("autotest.runner.text.f4f95c1b59de"), LocalizationManager.Get("autotest.runner.text.b6fe8f49e971"), First(rows, SummaryBuilder.Gpu, SensorType.Clock, "GPU Core"));
        Add(phase, LocalizationManager.Get("autotest.runner.text.6fada4cb110c"), LocalizationManager.Get("autotest.runner.text.ea7ec2e4f9be"), Max(rows, SummaryBuilder.Gpu, SensorType.Fan));

        Add(phase, LocalizationManager.Get("autotest.runner.text.4bb009171464"), "%", First(rows, SummaryBuilder.Ram, SensorType.Load, "Memory"));
        Add(phase, LocalizationManager.Get("autotest.runner.text.34eab5aaa5e2"), LocalizationManager.Get("autotest.runner.text.e872c7ba83ac"), First(rows, SummaryBuilder.Ram, SensorType.Data, "Memory Used"));

        Add(phase, LocalizationManager.Get("autotest.runner.text.704c743cba2d"), "°C", Max(rows, SummaryBuilder.Storage, SensorType.Temperature));
        Add(phase, LocalizationManager.Get("autotest.runner.text.440b755a33a1"), LocalizationManager.Get("autotest.runner.text.de80c7e22d07"), Divide(Max(rows, SummaryBuilder.Storage, SensorType.Throughput, "Read"), 1024 * 1024));
        Add(phase, LocalizationManager.Get("autotest.runner.text.1dd00eb2f82a"), LocalizationManager.Get("autotest.runner.text.de80c7e22d07"), Divide(Max(rows, SummaryBuilder.Storage, SensorType.Throughput, "Write"), 1024 * 1024));

        Add(phase, LocalizationManager.Get("autotest.runner.text.037fa6814fe0"), "°C", Max(rows, SummaryBuilder.Board, SensorType.Temperature));
        Add(phase, LocalizationManager.Get("autotest.runner.text.992e9d63b7e7"), LocalizationManager.Get("autotest.runner.text.ea7ec2e4f9be"), Max(rows, null, SensorType.Fan));
        Add(phase, LocalizationManager.Get("autotest.runner.text.d746378cbbce"), LocalizationManager.Get("autotest.runner.text.b25cd718340a"), Voltage(rows, 12.0, "+12", "12V"));
        Add(phase, LocalizationManager.Get("autotest.runner.text.a4e7ad1b5432"), LocalizationManager.Get("autotest.runner.text.b25cd718340a"), Voltage(rows, 5.0, "+5V", "5VSB"));
        Add(phase, LocalizationManager.Get("autotest.runner.text.858225f1d72a"), LocalizationManager.Get("autotest.runner.text.b25cd718340a"), Voltage(rows, 3.3, "+3.3", "3.3V", "3VCC"));

        Add(phase, LocalizationManager.Get("autotest.runner.text.ae40a8af7da7"), LocalizationManager.Get("autotest.runner.text.f58701a2be66"), Divide(MaxThroughput(rows, "Download"), 1024));
        Add(phase, LocalizationManager.Get("autotest.runner.text.f424a3ffa35a"), LocalizationManager.Get("autotest.runner.text.f58701a2be66"), Divide(MaxThroughput(rows, "Upload"), 1024));
    }

    private static void Add(AutoTestPhase phase, string name, string unit, double? value)
    {
        if (value is { } v) phase.Metric(name, unit).Add(v);
    }

    private static double? Divide(double? value, double divisor) =>
        value.HasValue ? value.Value / divisor : null;

    private static double? Max(IReadOnlyList<SensorRow> rows, string? group, SensorType type, string? nameContains = null)
    {
        double? max = null;
        foreach (SensorRow row in rows)
        {
            if (!row.IsMeasurement || row.Type != type || !row.DisplayValue.HasValue) continue;
            if (group is not null && row.HardwareGroup != group) continue;
            if (nameContains is not null && !row.Sensor.Contains(nameContains, StringComparison.OrdinalIgnoreCase)) continue;
            if (max is null || row.DisplayValue.Value > max) max = row.DisplayValue.Value;
        }

        return max;
    }

    private static double? First(IReadOnlyList<SensorRow> rows, string group, SensorType type, string nameContains)
    {
        foreach (SensorRow row in rows)
        {
            if (!row.IsMeasurement || row.Type != type || row.HardwareGroup != group) continue;
            if (row.DisplayValue.HasValue && row.Sensor.Contains(nameContains, StringComparison.OrdinalIgnoreCase))
                return row.DisplayValue.Value;
        }

        return null;
    }

    private static double? MaxThroughput(IReadOnlyList<SensorRow> rows, string nameContains)
    {
        double max = 0;
        bool any = false;
        foreach (SensorRow row in rows)
        {
            if (!row.IsMeasurement || row.Type != SensorType.Throughput || !row.DisplayValue.HasValue) continue;
            if (!row.Sensor.Contains(nameContains, StringComparison.OrdinalIgnoreCase)) continue;
            max = Math.Max(max, row.DisplayValue.Value);
            any = true;
        }

        return any ? max : null;
    }

    /// <summary>
    /// Ищет напряжение платы. Сначала по величине (датчики часто называются AVCC,
    /// Voltage #3 и подобным), и только потом по названию — при этом значение
    /// по названию тоже должно быть правдоподобным для этой шины.
    /// </summary>
    private static double? Voltage(IReadOnlyList<SensorRow> rows, double nominal, params string[] nameHints)
    {
        SensorRow? byValue = null;
        SensorRow? byName = null;
        double lower = nominal * 0.82;
        double upper = nominal * 1.18;

        foreach (SensorRow row in rows)
        {
            if (!row.IsMeasurement || row.Type != SensorType.Voltage || !row.DisplayValue.HasValue) continue;
            if (row.HardwareGroup != SummaryBuilder.Board) continue;

            double value = row.DisplayValue.Value;
            if (value >= lower && value <= upper) byValue ??= row;

            string name = row.Sensor.Replace(" ", string.Empty).ToUpperInvariant();
            foreach (string hint in nameHints)
            {
                string clean = hint.Replace(" ", string.Empty).ToUpperInvariant();
                if (name.Contains(clean) && value >= nominal * 0.6 && value <= nominal * 1.4) byName ??= row;
            }
        }

        return (byName ?? byValue)?.DisplayValue;
    }

    // ============================ Служебное ============================

    private void Finish(AutoTestPhase phase)
    {
        _report.Phases.Add(phase);
        _active = null;
        PhaseCompleted?.Invoke(phase);
        Log(phase.Errors > 0
            ? LocalizationManager.Format(LocalizationKeys.AutoTestPhaseCompletedErrors, null, phase.Name, phase.Duration.TotalSeconds, phase.Errors)
            : LocalizationManager.Format(LocalizationKeys.AutoTestPhaseCompleted, null, phase.Name, phase.Duration.TotalSeconds));
    }

    private void Report(AutoTestPhase phase, string message)
    {
        phase.Log.Add(message);
        Log($"[{phase.Name}] {message}");
    }

    private void Log(string message)
    {
        _report.Log.Add($"{DateTime.Now:HH:mm:ss}  {message}");
        LogLine?.Invoke(message);
    }
}

/// <summary>Простая нагрузка на нейромодуль (или на процессор, если NPU нет).</summary>
internal static class NpuBenchmark
{
    public static double Run(TimeSpan duration, CancellationToken token)
    {
        const int size = 256;
        float[,] a = new float[size, size];
        float[,] b = new float[size, size];
        float[,] c = new float[size, size];
        var random = new Random(1234);

        for (int i = 0; i < size; i++)
        {
            for (int j = 0; j < size; j++)
            {
                a[i, j] = (float)random.NextDouble();
                b[i, j] = (float)random.NextDouble();
            }
        }

        var stopwatch = Stopwatch.StartNew();
        long operations = 0;
        while (stopwatch.Elapsed < duration && !token.IsCancellationRequested)
        {
            Multiply(a, b, c, size);
            operations += 2L * size * size * size;
        }

        stopwatch.Stop();
        double gflops = operations / Math.Max(0.001, stopwatch.Elapsed.TotalSeconds) / 1e9;
        return gflops;
    }

    private static void Multiply(float[,] a, float[,] b, float[,] c, int size)
    {
        System.Threading.Tasks.Parallel.For(0, size, i =>
        {
            for (int j = 0; j < size; j++)
            {
                float sum = 0;
                for (int k = 0; k < size; k++) sum += a[i, k] * b[k, j];
                c[i, j] = sum;
            }
        });
    }
}
