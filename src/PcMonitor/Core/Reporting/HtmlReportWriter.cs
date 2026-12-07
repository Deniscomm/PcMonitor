using PcMonitor.Core;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

namespace PcMonitor.Core.Testing;

/// <summary>Краткая запись для истории авто-тестов.</summary>
public sealed record AutoTestHistoryEntry(
    DateTime Started,
    double DurationSeconds,
    int Score,
    int Good,
    int Attention,
    int Bad,
    string Summary);

/// <summary>Запись отчётов авто-теста: HTML, текстовый файл и история.</summary>
public static class HtmlReportWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string HistoryPath => Path.Combine(AppSettings.HistoryDirectory, "autotests.json");

    /// <summary>Сохраняет отчёт в HTML и текстовом виде, добавляет запись в историю.</summary>
    public static string Save(AutoTestReport report)
    {
        string stamp = report.Started.ToString("yyyyMMdd-HHmmss");
        string htmlPath = Path.Combine(AppSettings.ReportsDirectory, $"autotest-{stamp}.html");
        string textPath = Path.Combine(AppSettings.ReportsDirectory, $"autotest-{stamp}.txt");

        File.WriteAllText(htmlPath, BuildHtml(report), new UTF8Encoding(true));
        File.WriteAllText(textPath, BuildText(report), new UTF8Encoding(true));
        AppendHistory(report);
        return htmlPath;
    }

    private static void AppendHistory(AutoTestReport report)
    {
        try
        {
            List<AutoTestHistoryEntry> history = LoadHistory();
            history.Insert(0, new AutoTestHistoryEntry(report.Started, report.Duration.TotalSeconds,
                report.Score, report.GoodCount, report.AttentionCount, report.BadCount, report.Summary));

            File.WriteAllText(HistoryPath, JsonSerializer.Serialize(history.Take(50).ToList(), JsonOptions));
        }
        catch
        {
            // История — не критичные данные.
        }
    }

    public static List<AutoTestHistoryEntry> LoadHistory()
    {
        try
        {
            if (File.Exists(HistoryPath))
                return JsonSerializer.Deserialize<List<AutoTestHistoryEntry>>(File.ReadAllText(HistoryPath), JsonOptions)
                       ?? new List<AutoTestHistoryEntry>();
        }
        catch
        {
            // Повреждённая история игнорируется.
        }

        return new List<AutoTestHistoryEntry>();
    }

    // ============================ HTML ============================

    private static string BuildHtml(AutoTestReport report)
    {
        var sb = new StringBuilder();
        string language = LocalizationManager.Language switch
        {
            "zh-CN" => "zh-CN",
            "en-GB" => "en-GB",
            "ru" or "ru-RU" => "ru",
            _ => "en-US",
        };
        string admin = report.Elevated
            ? LocalizationManager.Get(LocalizationKeys.ReportAdminYes)
            : LocalizationManager.Get(LocalizationKeys.ReportAdminNo);

        sb.AppendLine("<!DOCTYPE html>");
        sb.AppendLine($"<html lang=\"{language}\"><head><meta charset=\"utf-8\">");
        sb.AppendLine($"<title>{E(T(LocalizationKeys.ReportTitle))} — PC Monitor</title>");
        sb.AppendLine("<style>");
        sb.AppendLine("body{background:#0f1117;color:#e8ecf4;font-family:Segoe UI,Arial,sans-serif;margin:0;padding:28px;}");
        sb.AppendLine("h1{font-size:22px;margin:0 0 6px;} h2{font-size:17px;margin:26px 0 10px;color:#bcd0f0;}");
        sb.AppendLine(".sub{color:#8c97ac;font-size:13px;margin-bottom:18px;}");
        sb.AppendLine(".card{background:#191d27;border:1px solid #2c3344;border-radius:10px;padding:16px;margin:12px 0;}");
        sb.AppendLine("table{border-collapse:collapse;width:100%;font-size:13px;}");
        sb.AppendLine("th,td{text-align:left;padding:7px 10px;border-bottom:1px solid #232a3a;}");
        sb.AppendLine("th{color:#8c97ac;font-weight:600;}");
        sb.AppendLine(".badge{display:inline-block;padding:2px 9px;border-radius:10px;font-size:12px;font-weight:600;}");
        sb.AppendLine(".good{background:#123a28;color:#41d18a;} .attention{background:#3a2a10;color:#ffb020;}");
        sb.AppendLine(".bad{background:#3a1418;color:#ff5f6d;} .info{background:#1d2735;color:#8fb6ff;}");
        sb.AppendLine(".score{font-size:44px;font-weight:700;color:#4c9aff;}");
        sb.AppendLine(".muted{color:#8c97ac;} pre{white-space:pre-wrap;font-size:12px;color:#9aa5bb;}");
        sb.AppendLine("details{margin-top:8px;} summary{cursor:pointer;color:#8c97ac;}");
        sb.AppendLine("</style></head><body>");
        sb.AppendLine($"<h1>{E(T(LocalizationKeys.ReportTitle))}</h1>");
        sb.AppendLine($"<div class=\"sub\">{E(F(LocalizationKeys.ReportHtmlSubtitle, E(report.Machine), E(report.Operator), report.Started.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.CurrentCulture), report.Duration.ToString("mm\\:ss", CultureInfo.CurrentCulture), admin))}</div>");
        sb.AppendLine("<div class=\"card\">");
        sb.AppendLine($"<div class=\"score\">{report.Score}/100</div>");
        sb.AppendLine($"<div>{E(report.Summary)}</div>");
        sb.AppendLine($"<div class=\"muted\" style=\"margin-top:8px\">{E(F(LocalizationKeys.ReportGoodCounts, report.GoodCount, report.AttentionCount, report.BadCount))}</div>");
        sb.AppendLine("</div>");

        sb.AppendLine($"<h2>{E(T(LocalizationKeys.ReportConclusions))}</h2>");
        sb.AppendLine($"<div class=\"card\"><table><tr><th>{E(T(LocalizationKeys.ReportStatus))}</th><th>{E(T(LocalizationKeys.ReportComponent))}</th><th>{E(T(LocalizationKeys.ReportSubject))}</th><th>{E(T(LocalizationKeys.ReportDetails))}</th><th>{E(T(LocalizationKeys.ReportAction))}</th></tr>");
        foreach (Verdict verdict in report.Verdicts)
        {
            sb.AppendLine($"<tr><td><span class=\"badge {Class(verdict.Level)}\">{E(T(verdict.LevelText))}</span></td>" +
                          $"<td>{E(verdict.Component)}</td><td>{E(verdict.Title)}</td>" +
                          $"<td>{E(verdict.Detail)}</td><td>{E(verdict.Recommendation)}</td></tr>");
        }
        sb.AppendLine("</table></div>");

        sb.AppendLine($"<h2>{E(T(LocalizationKeys.ReportSystem))}</h2>");
        sb.AppendLine($"<div class=\"card\"><table><tr><th>{E(T(LocalizationKeys.ReportComponent))}</th><th>{E(T(LocalizationKeys.ReportModel))}</th><th>{E(T(LocalizationKeys.ReportCharacteristics))}</th><th>{E(T(LocalizationKeys.ReportDetected))}</th></tr>");
        foreach (ComponentInfo component in report.Components)
            sb.AppendLine($"<tr><td>{E(KindName(component.Kind))}</td><td>{E(component.Name)}</td><td>{E(component.Details)}</td><td>{(component.Present ? E(T(LocalizationKeys.ReportAdminYes)) : E(T(LocalizationKeys.ReportAdminNo)))}</td></tr>");
        sb.AppendLine("</table></div>");

        sb.AppendLine($"<h2>{E(T(LocalizationKeys.ReportMeasurements))}</h2>");
        foreach (AutoTestPhase phase in report.Phases)
        {
            sb.AppendLine("<div class=\"card\">");
            string phaseErrors = phase.Errors > 0 ? $", <span class=\"badge bad\">{E(F(LocalizationKeys.ReportErrors, phase.Errors))}</span>" : string.Empty;
            sb.AppendLine($"<b>{E(phase.Name)}</b> <span class=\"muted\">— {E(phase.Description)}, {phase.Duration.TotalSeconds:0} s{phaseErrors}</span>");
            if (!string.IsNullOrWhiteSpace(phase.Notes)) sb.AppendLine($"<div class=\"muted\" style=\"margin:6px 0 10px\">{E(phase.Notes)}</div>");
            if (phase.Metrics.Count > 0)
            {
                sb.AppendLine($"<table><tr><th>{E(T(LocalizationKeys.ReportSensor))}</th><th>{E(T(LocalizationKeys.ReportMinimum))}</th><th>{E(T(LocalizationKeys.ReportAverage))}</th><th>{E(T(LocalizationKeys.ReportMaximum))}</th></tr>");
                foreach (MetricSummary metric in phase.Metrics.Values.Where(m => m.HasData))
                    sb.AppendLine($"<tr><td>{E(metric.Name)}</td><td>{E(metric.MinText)}</td><td>{E(metric.AverageText)}</td><td>{E(metric.MaxText)}</td></tr>");
                sb.AppendLine("</table>");
            }
            else sb.AppendLine($"<div class=\"muted\">{E(T(LocalizationKeys.ReportNoMeasurements))}</div>");
            if (phase.Log.Count > 0)
            {
                sb.AppendLine($"<details><summary>{E(T(LocalizationKeys.ReportPhaseDetails))}</summary><pre>");
                foreach (string line in phase.Log) sb.AppendLine(E(line));
                sb.AppendLine("</pre></details>");
            }
            sb.AppendLine("</div>");
        }
        sb.AppendLine($"<h2>{E(T(LocalizationKeys.ReportLog))}</h2><div class=\"card\"><pre>");
        foreach (string line in report.Log) sb.AppendLine(E(line));
        sb.AppendLine("</pre></div>");
        sb.AppendLine($"<div class=\"sub\">{E(T(LocalizationKeys.ReportCreated))}</div>");
        sb.AppendLine("</body></html>");
        return sb.ToString();
    }

    internal static string BuildText(AutoTestReport report)
    {
        var sb = new StringBuilder();
        string yesNo = report.Elevated
            ? LocalizationManager.Get(LocalizationKeys.ReportAdminYes)
            : LocalizationManager.Get(LocalizationKeys.ReportAdminNo);
        sb.AppendLine(T(LocalizationKeys.ReportTitle).ToUpperInvariant());
        sb.AppendLine(new string('=', 100));
        sb.AppendLine(F(LocalizationKeys.ReportDateLine, report.Started.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.CurrentCulture), report.Duration.ToString("mm\\:ss", CultureInfo.CurrentCulture)));
        sb.AppendLine(F(LocalizationKeys.ReportMachineLine, report.Machine, yesNo));
        sb.AppendLine(F(LocalizationKeys.ReportScoreLine, report.Score, report.Summary));
        sb.AppendLine();
        sb.AppendLine(T(LocalizationKeys.ReportConclusions).ToUpperInvariant());
        sb.AppendLine(new string('-', 100));
        foreach (Verdict verdict in report.Verdicts)
        {
            sb.AppendLine(F(LocalizationKeys.ReportVerdictLine, T(verdict.LevelText).ToUpperInvariant(), verdict.Component, verdict.Title));
            sb.AppendLine($"    {verdict.Detail}");
            sb.AppendLine(F(LocalizationKeys.ReportAdviceLine, verdict.Recommendation));
        }
        sb.AppendLine();
        sb.AppendLine(T(LocalizationKeys.ReportSystem).ToUpperInvariant());
        sb.AppendLine(new string('-', 100));
        foreach (ComponentInfo component in report.Components)
            sb.AppendLine($"{KindName(component.Kind),-16}{component.Name,-40}{component.Details}");
        foreach (AutoTestPhase phase in report.Phases)
        {
            sb.AppendLine();
            sb.AppendLine(F(LocalizationKeys.ReportPhaseLine, phase.Name, phase.Description, phase.Duration.TotalSeconds.ToString("0", CultureInfo.CurrentCulture), phase.Errors));
            sb.AppendLine(new string('-', 100));
            if (!string.IsNullOrWhiteSpace(phase.Notes)) sb.AppendLine(phase.Notes);
            foreach (MetricSummary metric in phase.Metrics.Values.Where(m => m.HasData))
                sb.AppendLine(F(LocalizationKeys.ReportMetricLine, metric.Name, metric.MinText, metric.AverageText, metric.MaxText));
        }
        sb.AppendLine();
        sb.AppendLine(T(LocalizationKeys.ReportLog).ToUpperInvariant());
        sb.AppendLine(new string('-', 100));
        foreach (string line in report.Log) sb.AppendLine(line);
        return sb.ToString();
    }

    private static string T(string key) => LocalizationManager.Get(key);

    private static string F(string key, params object[] args) => LocalizationManager.Format(key, null, args);

    private static string Class(VerdictLevel level) => level switch
    {
        VerdictLevel.Good => "good",
        VerdictLevel.Attention => "attention",
        VerdictLevel.Bad => "bad",
        _ => "info",
    };

    private static string KindName(ComponentKind kind) => LocalizationManager.Get(kind switch
    {
        ComponentKind.Cpu => LocalizationKeys.ReportComponentCpu,
        ComponentKind.Gpu => LocalizationKeys.ReportComponentGpu,
        ComponentKind.Ram => LocalizationKeys.ReportComponentRam,
        ComponentKind.StorageNvme => LocalizationKeys.ReportComponentNvme,
        ComponentKind.StorageSata => LocalizationKeys.ReportComponentSata,
        ComponentKind.StorageHdd => LocalizationKeys.ReportComponentHdd,
        ComponentKind.Motherboard => LocalizationKeys.ReportComponentMotherboard,
        ComponentKind.Fans => LocalizationKeys.ReportComponentFans,
        ComponentKind.Npu => LocalizationKeys.ReportComponentNpu,
        ComponentKind.Network => LocalizationKeys.ReportComponentNetwork,
        ComponentKind.Rgb => LocalizationKeys.ReportComponentRgb,
        _ => kind.ToString(),
    });

    private static string E(string? text) => WebUtility.HtmlEncode(text ?? string.Empty);

    private static string E(double value) => value.ToString("0.##", CultureInfo.CurrentCulture);
}
