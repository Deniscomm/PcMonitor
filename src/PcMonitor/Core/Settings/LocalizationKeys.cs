namespace PcMonitor.Core;

/// <summary>
/// Stable localization keys used by application code.
/// Values belong in Localization/*.json; do not use translated sentences as code keys.
/// </summary>
public static class LocalizationKeys
{
    public const string AppTitle = "ui.app.title";
    public const string ModeEasy = "ui.mode.easy";
    public const string ModePro = "ui.mode.pro";
    public const string NavOverview = "ui.nav.overview";
    public const string NavSensors = "ui.nav.sensors";
    public const string NavSystem = "ui.nav.system";
    public const string NavAutoTest = "ui.nav.auto_test";
    public const string NavStress = "ui.nav.stress";
    public const string NavRenders = "ui.nav.renders";
    public const string NavSettings = "ui.nav.settings";
    public const string NavAbout = "ui.nav.about";
    public const string Disclaimer = "ui.disclaimer";
    public const string MonitoringOnly = "status.monitoring_only";
    public const string TestingEnabled = "status.testing_enabled";
    public const string FullscreenOff = "status.fullscreen.off";
    public const string FullscreenOn = "status.fullscreen.on";
    public const string OsdEnabled = "status.osd.enabled";
    public const string OsdHidden = "status.osd.hidden";
    public const string TestsStopped = "status.tests.stopped";
    public const string Paused = "status.monitoring.paused";
    public const string MonitoringSummary = "status.monitoring.summary";
    public const string TemperaturesNormal = "status.temperature.normal";
    public const string TemperatureExceeded = "status.temperature.exceeded";
    public const string SensorTileAdded = "status.tile.sensor_added";
    public const string ActionResume = "ui.action.resume";
    public const string ActionPause = "ui.action.pause";
    public const string PollingPaused = "status.polling.paused";
    public const string PollingResumed = "status.polling.resumed";
    public const string MinMaxReset = "status.minmax.reset";
    public const string SensorExportTitle = "dialog.export.title";
    public const string SensorExported = "dialog.export.completed";
    public const string SaveFileFailed = "error.file.save";
    public const string StartCsvFailed = "error.csv.start";
    public const string OpenFolderFailed = "error.folder.open";
    public const string RestartAdminFailed = "error.restart.admin";
    public const string TrayOpen = "tray.open";
    public const string TrayExit = "tray.exit";
    public const string TrayOsd = "tray.osd";
    public const string TrayTitle = "tray.title";
    public const string TrayUnavailable = "tray.unavailable";
    public const string TrayHint = "tray.hint";
    public const string CsvStopped = "error.csv.stopped";
    public const string SensorError = "error.sensor";
    public const string ChangeLanguageFailed = "error.language.change";
    public const string ApplySettingsFailed = "error.settings.apply";
    public const string Safety = "ui.safety";

    public const string UpdatesRelease101Title = "updates.release.1_0_1.title";
    public const string UpdatesRelease101Body = "updates.release.1_0_1.body";

    /// <summary>Заголовок окна предупреждения о нагрузочных тестах.</summary>
    public const string ConsentTitle = "consent.title";

    /// <summary>Заголовок блока согласия.</summary>
    public const string ConsentHeader = "consent.header";

    /// <summary>Заголовок блока справки о безопасности.</summary>
    public const string ConsentHeaderInfo = "consent.headerInfo";

    /// <summary>Текст предупреждения о рисках.</summary>
    public const string ConsentMessage = "consent.message";

    /// <summary>Отказ от ответственности.</summary>
    public const string ConsentDisclaimer = "consent.disclaimer";

    /// <summary>Пояснение о последствиях принятия и отказа.</summary>
    public const string ConsentRestriction = "consent.restriction";

    /// <summary>Подтверждение принятой ответственности.</summary>
    public const string ConsentAccepted = "consent.accepted";

    /// <summary>Кнопка принятия условий.</summary>
    public const string ConsentAccept = "consent.accept";

    /// <summary>Кнопка отказа от условий.</summary>
    public const string ConsentDecline = "consent.decline";

    /// <summary>Подпись кнопки переключения языка в окне согласия.</summary>
    public const string ConsentLanguage = "consent.language";
    public const string StressDescriptionFallback = "localization.stress.fallback.description";
    public const string StressNameFallback = "localization.stress.fallback.name";
    public const string IntervalSeconds = "localization.interval.seconds";
    public const string TemperatureDisplay = "localization.temperature.display";
    public const string DateTimeFormat = "localization.date_time.format";
    public const string SensorCountOne = "localization.sensors.count.one";
    public const string SensorCountFew = "localization.sensors.count.few";
    public const string SensorCountMany = "localization.sensors.count.many";
    public const string SensorCountDefault = "localization.sensors.count.default";
    public const string SensorCountChinese = "localization.sensors.count.chinese";
    public const string SensorChartSelected = "localization.sensors.chart.selected";
    public const string ReportTitle = "report.autotest.title";
    public const string ReportHtmlSubtitle = "report.autotest.html_subtitle";
    public const string ReportGoodCounts = "report.autotest.good_counts";
    public const string ReportConclusions = "report.autotest.conclusions";
    public const string ReportStatus = "report.autotest.status";
    public const string ReportComponent = "report.autotest.component";
    public const string ReportSubject = "report.autotest.subject";
    public const string ReportDetails = "report.autotest.details";
    public const string ReportAction = "report.autotest.action";
    public const string ReportSystem = "report.autotest.system";
    public const string ReportModel = "report.autotest.model";
    public const string ReportCharacteristics = "report.autotest.characteristics";
    public const string ReportDetected = "report.autotest.detected";
    public const string ReportMeasurements = "report.autotest.measurements";
    public const string ReportDuration = "report.autotest.duration";
    public const string ReportErrors = "report.autotest.errors";
    public const string ReportSensor = "report.autotest.sensor";
    public const string ReportMinimum = "report.autotest.minimum";
    public const string ReportAverage = "report.autotest.average";
    public const string ReportMaximum = "report.autotest.maximum";
    public const string ReportNoMeasurements = "report.autotest.no_measurements";
    public const string ReportPhaseDetails = "report.autotest.phase_details";
    public const string ReportLog = "report.autotest.log";
    public const string ReportCreated = "report.autotest.created";
    public const string ReportDateLine = "report.autotest.date_line";
    public const string ReportMachineLine = "report.autotest.machine_line";
    public const string ReportScoreLine = "report.autotest.score_line";
    public const string ReportVerdictLine = "report.autotest.verdict_line";
    public const string ReportAdviceLine = "report.autotest.advice_line";
    public const string ReportPhaseLine = "report.autotest.phase_line";
    public const string ReportMetricLine = "report.autotest.metric_line";
    public const string ReportAdminYes = "report.autotest.admin_yes";
    public const string ReportAdminNo = "report.autotest.admin_no";
    public const string ReportComponentCpu = "report.component.cpu";
    public const string ReportComponentGpu = "report.component.gpu";
    public const string ReportComponentRam = "report.component.ram";
    public const string ReportComponentNvme = "report.component.storage_nvme";
    public const string ReportComponentSata = "report.component.storage_sata";
    public const string ReportComponentHdd = "report.component.storage_hdd";
    public const string ReportComponentMotherboard = "report.component.motherboard";
    public const string ReportComponentFans = "report.component.fans";
    public const string ReportComponentNpu = "report.component.npu";
    public const string ReportComponentNetwork = "report.component.network";
    public const string ReportComponentRgb = "report.component.rgb";
    public const string CliAutoTestHelp = "cli.autotest.help";
    public const string CliInitSensors = "cli.autotest.init_sensors";
    public const string CliSensorSummary = "cli.autotest.sensor_summary";
    public const string CliPhaseStart = "cli.autotest.phase_start";
    public const string CliPhaseProgress = "cli.autotest.phase_progress";
    public const string CliFailure = "cli.autotest.failure";
    public const string CliScore = "cli.autotest.score";
    public const string CliVerdict = "cli.autotest.verdict";
    public const string CliAdvice = "cli.autotest.advice";
    public const string CliDetailLine = "cli.autotest.detail_line";
    public const string BenchHelp = "cli.benchmark.help";
    public const string BenchCpuSingle = "cli.benchmark.progress.cpu_single";
    public const string BenchCpuMulti = "cli.benchmark.progress.cpu_multi";
    public const string BenchMemoryBandwidth = "cli.benchmark.progress.memory_bandwidth";
    public const string BenchMemoryLatency = "cli.benchmark.progress.memory_latency";
    public const string BenchDiskWrite = "cli.benchmark.progress.disk_write";
    public const string BenchDiskRead = "cli.benchmark.progress.disk_read";
    public const string BenchDiskRandomRead = "cli.benchmark.progress.disk_random_read";
    public const string BenchDiskRandomWrite = "cli.benchmark.progress.disk_random_write";
    public const string BenchReportTitle = "cli.benchmark.report.title";
    public const string BenchReportDate = "cli.benchmark.report.date";
    public const string BenchReportProcessor = "cli.benchmark.report.processor";
    public const string BenchReportHeader = "cli.benchmark.report.header";
    public const string BenchReportSaved = "cli.benchmark.report.saved";
    public const string BenchReportSaveFailed = "cli.benchmark.report.save_failed";
    public const string BenchTableTest = "cli.benchmark.table.test";
    public const string BenchTableValue = "cli.benchmark.table.value";
    public const string BenchTableUnit = "cli.benchmark.table.unit";
    public const string BenchTableScore = "cli.benchmark.table.score";
    public const string DumpHelp = "cli.dump.help";
    public const string DumpPolling = "cli.dump.polling";
    public const string DumpError = "cli.dump.error";
    public const string DumpSaved = "cli.dump.saved";
    public const string DumpSaveFailed = "cli.dump.save_failed";
    public const string DumpTitle = "cli.dump.report.title";
    public const string DumpDate = "cli.dump.report.date";
    public const string DumpAdmin = "cli.dump.report.admin";
    public const string DumpCounts = "cli.dump.report.counts";
    public const string DumpHeader = "cli.dump.report.header";
    public const string DumpTotals = "cli.dump.report.totals";
    public const string DumpAdminLimited = "cli.dump.report.admin_limited";
    public const string DumpHeaderType = "cli.dump.report.header.type";
    public const string DumpHeaderSensor = "cli.dump.report.header.sensor";
    public const string DumpHeaderValue = "cli.dump.report.header.value";
    public const string DumpHeaderMinimum = "cli.dump.report.header.minimum";
    public const string DumpHeaderMaximum = "cli.dump.report.header.maximum";

    public const string FansHelp = "cli.fans.help";
    public const string FansCount = "cli.fans.count";
    public const string FansAdmin = "cli.fans.admin";
    public const string FansRpmBefore = "cli.fans.rpm_before";
    public const string FansUnavailable = "cli.fans.unavailable";
    public const string FansSet = "cli.fans.set";
    public const string FansRpmAfterDelay = "cli.fans.rpm_after_delay";
    public const string FansResults = "cli.fans.results";
    public const string FansChanged = "cli.fans.result.changed";
    public const string FansUnchanged = "cli.fans.result.unchanged";
    public const string FansRpmAfter = "cli.fans.rpm_after";
    public const string FansReportSaved = "cli.fans.report.saved";
    public const string FansReportSaveFailed = "cli.fans.report.save_failed";
    public const string FansNoReadings = "cli.fans.no_readings";
    public const string SysInfoHelp = "cli.sysinfo.help";
    public const string SysInfoTitle = "cli.sysinfo.report.title";
    public const string SysInfoHeader = "cli.sysinfo.report.header";
    public const string SysInfoSections = "cli.sysinfo.sections";
    public const string SysInfoReportSaved = "cli.sysinfo.report.saved";
    public const string SysInfoReportSaveFailed = "cli.sysinfo.report.save_failed";
    public const string GpuTuneHelp = "cli.gpu_tuning.help";
    public const string GpuTunePowerHeader = "cli.gpu_tuning.power_header";
    public const string GpuTuneAvailable = "cli.gpu_tuning.available";
    public const string GpuTunePowerLimit = "cli.gpu_tuning.power_limit";
    public const string GpuTuneClocks = "cli.gpu_tuning.clocks";
    public const string GpuTuneTitle = "cli.gpu_tuning.title";
    public const string GpuTuneControl = "cli.gpu_tuning.control";
    public const string GpuTuneGpu = "cli.gpu_tuning.gpu";
    public const string GpuTuneLimit = "cli.gpu_tuning.limit";
    public const string GpuTuneTemperature = "cli.gpu_tuning.temperature";
    public const string GpuTuneFan = "cli.gpu_tuning.fan";
    public const string GpuTuneReportSaved = "cli.gpu_tuning.report.saved";
    public const string GpuTuneReportSaveFailed = "cli.gpu_tuning.report.save_failed";
    public const string GpuTuneApplied = "cli.gpu_tuning.applied";
    public const string RgbHelp = "cli.rgb.help";
    public const string RgbTitle = "cli.rgb.title";
    public const string RgbPath = "cli.rgb.path";
    public const string RgbServer = "cli.rgb.server";
    public const string RgbNoDevices = "cli.rgb.no_devices";
    public const string RgbNoDevicesHint = "cli.rgb.no_devices_hint";
    public const string RgbDevices = "cli.rgb.devices";
    public const string RgbModes = "cli.rgb.modes";
    public const string RgbReportSaved = "cli.rgb.report.saved";
    public const string RgbReportSaveFailed = "cli.rgb.report.save_failed";
    public const string RgbPathNotFound = "cli.rgb.path.not_found";
    public const string RgbModesUnknown = "cli.rgb.modes.unknown";
    public const string RgbServerRunning = "cli.rgb.server.running";
    public const string RgbServerStopped = "cli.rgb.server.stopped";
    public const string GpuBenchHelp = "cli.gpu_benchmark.help";
    public const string GpuBenchStart = "cli.gpu_benchmark.start";
    public const string GpuBenchWindowTitle = "cli.gpu_benchmark.window_title";
    public const string GpuBenchNoArtifacts = "cli.gpu_benchmark.artifacts.none";
    public const string GpuBenchArtifactCount = "cli.gpu_benchmark.artifacts.count";
    public const string GpuBenchTitle = "cli.gpu_benchmark.report.title";
    public const string GpuBenchDate = "cli.gpu_benchmark.report.date";
    public const string GpuBenchDuration = "cli.gpu_benchmark.report.duration";
    public const string GpuBenchFps = "cli.gpu_benchmark.report.fps";
    public const string GpuBenchScore = "cli.gpu_benchmark.report.score";
    public const string GpuBenchTemperature = "cli.gpu_benchmark.report.temperature";
    public const string GpuBenchPower = "cli.gpu_benchmark.report.power";
    public const string GpuBenchClock = "cli.gpu_benchmark.report.clock";
    public const string GpuBenchFrameCheck = "cli.gpu_benchmark.report.frame_check";
    public const string GpuBenchHistory = "cli.gpu_benchmark.report.history";
    public const string GpuBenchProgress = "cli.gpu_benchmark.progress";
    public const string GpuBenchStability = "cli.gpu_benchmark.stability";
    public const string GpuBenchDirectStart = "cli.gpu_benchmark.direct.start";
    public const string GpuBenchDirectTitle = "cli.gpu_benchmark.direct.report.title";
    public const string GpuBenchAdapter = "cli.gpu_benchmark.direct.adapter";
    public const string GpuBenchDevice = "cli.gpu_benchmark.direct.device";
    public const string GpuBenchPreset = "cli.gpu_benchmark.direct.preset";
    public const string GpuBenchStableResult = "cli.gpu_benchmark.direct.stability_result";
    public const string GpuBenchSceneHeader = "cli.gpu_benchmark.direct.scene_header";
    public const string GpuBenchFinalScore = "cli.gpu_benchmark.direct.final_score";
    public const string GpuBenchSummaryFps = "cli.gpu_benchmark.direct.summary_fps";
    public const string GpuBenchFrames = "cli.gpu_benchmark.direct.frames";
    public const string GpuBenchNote1 = "cli.gpu_benchmark.direct.note1";
    public const string GpuBenchNote2 = "cli.gpu_benchmark.direct.note2";
    public const string GpuBenchD3DError = "cli.gpu_benchmark.direct.error";
    public const string GpuBenchReportSaved = "cli.gpu_benchmark.report.saved";
    public const string GpuBenchReportSaveFailed = "cli.gpu_benchmark.report.save_failed";









    public const string AutoTestPhaseStarted = "autotest.runner.phase.started";
    public const string AutoTestPhaseInProgress = "autotest.runner.phase.in_progress";
    public const string AutoTestSummary = "autotest.runner.summary";
    public const string AutoTestIdleMeasure = "autotest.runner.idle.measure";
    public const string AutoTestCpuBenchLog = "autotest.runner.cpu.benchmark.log";
    public const string AutoTestCpuBenchResult = "autotest.runner.cpu.benchmark.result";
    public const string AutoTestMemoryProgress = "autotest.runner.memory.progress";
    public const string AutoTestMemoryPatternCount = "autotest.runner.memory.pattern_count";
    public const string AutoTestMemorySummary = "autotest.runner.memory.summary";
    public const string AutoTestDiskWrite = "autotest.runner.disk.write";
    public const string AutoTestDiskRead = "autotest.runner.disk.read";
    public const string AutoTestDiskRandomRead = "autotest.runner.disk.random_read";
    public const string AutoTestDiskRandomWrite = "autotest.runner.disk.random_write";
    public const string AutoTestCpuRenderScore = "autotest.runner.cpu.render_score";
    public const string AutoTestNpuResult = "autotest.runner.npu.result";
    public const string AutoTestFanUp = "autotest.runner.fan.up";
    public const string AutoTestFanUnchanged = "autotest.runner.fan.unchanged";
    public const string AutoTestFanSummary = "autotest.runner.fan.summary";
    public const string AutoTestPhaseCompleted = "autotest.runner.phase.completed";
    public const string AutoTestPhaseCompletedErrors = "autotest.runner.phase.completed_errors";

    public const string CliReportSaved = "cli.autotest.report_saved";
    public const string CliReportSaveFailed = "cli.autotest.report_save_failed";
    public const string CliGpuDetails = "cli.autotest.gpu_details";
    public const string CliGpuFailed = "cli.autotest.gpu_failed";


    public const string GpuBenchScene = "cli.gpu_benchmark.direct.header.scene";
    public const string GpuBenchResolution = "cli.gpu_benchmark.direct.header.resolution";
    public const string GpuBenchAverageFps = "cli.gpu_benchmark.direct.header.average_fps";
    public const string GpuBenchHeaderMinimum = "cli.gpu_benchmark.direct.header.minimum";
    public const string GpuBenchHeaderMaximum = "cli.gpu_benchmark.direct.header.maximum";
    public const string GpuBenchHeaderScore = "cli.gpu_benchmark.direct.header.score";
    public const string GpuBenchRendererHardware = "cli.gpu_benchmark.direct.renderer.hardware";
    public const string GpuBenchRendererSoftware = "cli.gpu_benchmark.direct.renderer.software";
    public const string GpuBenchPresetLow = "cli.gpu_benchmark.preset.low";
    public const string GpuBenchPresetMedium = "cli.gpu_benchmark.preset.medium";
    public const string GpuBenchPresetHigh = "cli.gpu_benchmark.preset.high";
    public const string GpuBenchPresetExtreme = "cli.gpu_benchmark.preset.extreme";
    public const string FansEntry = "cli.fans.entry";
    public const string FansModeManual = "fans.mode.manual";
    public const string FansModeAutomatic = "fans.mode.automatic";
    public const string GpuTuneTemperatureUnavailable = "cli.gpu_tuning.temperature.unavailable";
    public const string GpuAdapterMemoryUnknown = "gpu.adapter.memory.unknown";
    public const string GpuAdapterMemoryText = "gpu.adapter.memory.text";
    public const string GpuAdapterPrimary = "gpu.adapter.primary";
    public const string GpuAdapterGeneric = "gpu.adapter.generic";
    public const string GpuDiagnosticsDeviceCreated = "gpu.diagnostics.device_created";
    public const string GpuDiagnosticsSelectedAdapter = "gpu.diagnostics.selected_adapter";
    public const string GpuDiagnosticsHardwareD3d = "gpu.diagnostics.hardware_d3d";
    public const string GpuDiagnosticsAdapterInfo = "gpu.diagnostics.adapter_info";
    public const string GpuErrorAdapterNotFound = "gpu.error.adapter_not_found";
    public const string GpuErrorDeviceCreate = "gpu.error.device_create";
    public const string GpuErrorUnknownScene = "gpu.error.unknown_scene";
    public const string GpuErrorWarpNotGpu = "gpu.error.warp_not_gpu";
    public const string GpuErrorTimeout = "gpu.error.timeout";
    public const string GpuProgressFrames = "gpu.progress.frames";
    public const string GpuProgressStability = "gpu.progress.stability";
    public const string GpuProgressErrorsUnit = "gpu.progress.errors_unit";
    public const string GpuProgressArtifactStatus = "gpu.progress.artifact_status";
    public const string GpuResultSceneTitle = "gpu.result.scene_title";
    public const string GpuResultScenePassed = "gpu.result.scene_passed";
    public const string GpuResultNoFrames = "gpu.result.no_frames";
    public const string GpuResultBenchmarkTitle = "gpu.result.benchmark_title";
    public const string GpuResultNoScene = "gpu.result.no_scene";
    public const string GpuResultCancelled = "gpu.result.cancelled";
    public const string GpuResultAllScenes = "gpu.result.all_scenes";
    public const string GpuResultSceneDetail = "gpu.result.scene_detail";
    public const string GpuResultSummary = "gpu.result.summary";
    public const string GpuResultTestDetails = "gpu.result.test_details";
    public const string GpuResultBenchmarkTitleSimple = "gpu.result.benchmark_title_simple";
    public const string FansModeOther = "fans.mode.other";
    public const string FanUnavailableAdmin = "monitor.fan.unavailable_admin";
    public const string FanInvalidPwm = "monitor.fan.invalid_pwm";
    public const string FanSetSuccess = "monitor.fan.set_success";
    public const string FanSetFailed = "monitor.fan.set_failed";
    public const string FanUnavailable = "monitor.fan.unavailable";
    public const string FanRestoreSuccess = "monitor.fan.restore_success";
    public const string FanRestoreFailed = "monitor.fan.restore_failed";
    public const string FanRestoreAllSuccess = "monitor.fan.restore_all_success";
    public const string FanRestoreAllPartial = "monitor.fan.restore_all_partial";
    public const string SensorInitializationFailed = "error.sensor.initialize_failed";
    public const string SensorReadFailed = "error.sensor.read_failed";
    public const string RustMonitorUnavailable = "error.sensor.rust_unavailable";
    public const string MonitorUnknownDevice = "monitor.device.unknown";
    public const string MonitorUnknownFan = "monitor.fan.unknown";
    public const string LogApplicationStarted = "log.application.started";
    public const string LogApplicationStopped = "log.application.stopped";
    public const string LogLanguageChanged = "log.settings.language_changed";
    public const string LogDispatcherFailure = "log.error.dispatcher";
    public const string LogUnhandledFailure = "log.error.unhandled";
    public const string LogBackgroundFailure = "log.error.background_task";
    public const string LogMonitoringSnapshot = "log.monitoring.snapshot";
    public const string LogCsvStarted = "log.csv.started";
    public const string LogCsvStopped = "log.csv.stopped";
    public const string LogCsvStartFailed = "log.error.csv_start";
    public const string LogHardwareInventory = "log.hardware.inventory";
    public const string LogSensorInventoryChanged = "log.sensor.inventory.changed";
    public const string LogSensorReadFailed = "log.error.sensor.read_failed";
    public const string LogMonitoringFailed = "log.error.monitoring";
    public const string LogRustMonitorUnavailable = "log.warning.rust_monitor_unavailable";
    public const string LogRustMonitorMissingExecutable = "log.error.rust_monitor_missing_executable";
    public const string LogSettingsChanged = "log.settings.changed";
    public const string LogAlertTriggered = "log.alert.triggered";
    public const string LogAlertSeverityChanged = "log.alert.severity_changed";
    public const string LogAlertRecovered = "log.alert.recovered";
    public const string LogCsvWriteFailed = "log.error.csv_write";
    public const string LogDiskSpaceLow = "log.warning.disk_space_low";
    public const string LogDiskSpaceRecovered = "log.disk_space.recovered";
    public const string LogDiskSpaceCheckFailed = "log.error.disk_space_check";
    public const string LogPreviousCrash = "log.session.previous_crash";
    public const string LogPreviousUnclean = "log.session.previous_unclean";
    public const string LogTruncated = "log.retention.truncated";
    public const string LogExitNormal = "log.exit.reason.normal";
    public const string LogEnabled = "log.value.enabled";
    public const string LogDisabled = "log.value.disabled";
    public const string LogSeverityCritical = "log.severity.critical";
    public const string LogSeverityWarning = "log.severity.warning";
    public const string LogSeverityNormal = "log.severity.normal";
    public const string LogMetricCpuLoad = "log.metric.cpu_load";
    public const string LogMetricGpuLoad = "log.metric.gpu_load";
    public const string LogMetricRamLoad = "log.metric.ram_load";
    public const string LogDuration = "log.duration";
}
