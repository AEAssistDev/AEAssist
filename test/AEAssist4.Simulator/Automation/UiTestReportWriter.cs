using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

namespace AEAssist4.Simulator.Automation;

// 将 UI 自动化测试报告渲染为机器可读的 report.json 与可交互视觉画廊 report.html。
internal static class UiTestReportWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static void WriteAll(UiTestRunReport report, string outputDir)
    {
        Directory.CreateDirectory(outputDir);
        File.WriteAllText(Path.Combine(outputDir, "report.json"), JsonSerializer.Serialize(report, JsonOptions), Encoding.UTF8);
        File.WriteAllText(Path.Combine(outputDir, "report.html"), BuildHtml(report), Encoding.UTF8);
    }

    private static string BuildHtml(UiTestRunReport report)
    {
        var sb = new StringBuilder(16_384);
        var statusText = report.AllPassed ? "PASS" : "FAIL";
        var statusClass = report.AllPassed ? "pass" : "fail";

        sb.Append("""
            <!DOCTYPE html>
            <html lang="en">
            <head>
            <meta charset="utf-8" />
            <title>AEAssist4 ImGui UI Automation Report</title>
            <style>
              body { font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", sans-serif; background: #11141a; color: #e6ebf2; margin: 0; padding: 24px; }
              h1, h2, h3 { margin-top: 0; }
              .summary { display: flex; gap: 12px; flex-wrap: wrap; margin-bottom: 24px; }
              .card { background: #1a1f29; border: 1px solid #2b3242; border-radius: 10px; padding: 14px 18px; min-width: 140px; }
              .card .k { font-size: 12px; color: #9aa6bd; }
              .card .v { font-size: 22px; font-weight: 700; margin-top: 4px; }
              .pass { color: #4ade80; }
              .fail { color: #f87171; }
              table { width: 100%; border-collapse: collapse; margin-bottom: 24px; background: #1a1f29; border-radius: 8px; overflow: hidden; }
              th, td { border-bottom: 1px solid #2b3242; padding: 8px 12px; text-align: left; font-size: 13px; }
              th { background: #222938; color: #cbd5e1; }
              .gallery { display: grid; grid-template-columns: repeat(auto-fill, minmax(420px, 1fr)); gap: 16px; }
              .shot { background: #1a1f29; border: 1px solid #2b3242; border-radius: 10px; padding: 12px; }
              .shot img { width: 100%; height: auto; border-radius: 6px; border: 1px solid #2f384a; background: #0b0d12; cursor: zoom-in; }
              .meta { font-size: 12px; color: #9aa6bd; margin-top: 8px; }
              .err { color: #fca5a5; white-space: pre-wrap; font-family: Consolas, monospace; font-size: 12px; }
            </style>
            </head>
            <body>
            """);

        sb.Append($"<h1>AEAssist4 ImGui UI Automation Report <span class=\"{statusClass}\">[{statusText}]</span></h1>");
        sb.Append($"<p class=\"meta\">Lang: {Encode(report.Language)} | Suite: {Encode(report.SuiteFilter)} | Viewport: {report.ViewportWidth}x{report.ViewportHeight} | Duration: {(report.FinishedAtUtc - report.StartedAtUtc).TotalSeconds:F2}s</p>");

        sb.Append("<div class=\"summary\">");
        AppendSummaryCard(sb, "Steps", $"{report.PassedSteps}/{report.TotalSteps}", report.FailedSteps == 0 ? "pass" : "fail");
        AppendSummaryCard(sb, "Screenshots", report.Screenshots.Count.ToString(CultureInfo.InvariantCulture), report.Screenshots.All(s => s.SanityPassed && s.BaselinePassed) ? "pass" : "fail");
        AppendSummaryCard(sb, "Layout Errors", report.ErrorFindings.ToString(CultureInfo.InvariantCulture), report.ErrorFindings == 0 ? "pass" : "fail");
        AppendSummaryCard(sb, "Total Findings", report.LayoutFindings.Count.ToString(CultureInfo.InvariantCulture), string.Empty);
        sb.Append("</div>");

        sb.Append("<h2>Suites &amp; Interactive Steps</h2>");
        foreach (var suite in report.Suites)
        {
            sb.Append($"<h3>{Encode(suite.Title)} (<code>{Encode(suite.Key)}</code>)</h3><table><tr><th>Step</th><th>Status</th><th>Time</th><th>Detail</th></tr>");
            foreach (var step in suite.Steps)
            {
                var cls = step.Passed ? "pass" : "fail";
                var label = step.Passed ? "PASS" : "FAIL";
                sb.Append($"<tr><td>{Encode(step.Name)}</td><td class=\"{cls}\">{label}</td><td>{step.ElapsedMs} ms</td><td class=\"err\">{Encode(step.ErrorMessage ?? "-")}</td></tr>");
            }
            sb.Append("</table>");
        }

        sb.Append("<h2>Layout Audit Findings</h2>");
        if (report.LayoutFindings.Count == 0)
        {
            sb.Append("<p class=\"pass\">No layout, overflow, sibling overlap, zero-size, or loc-key issues detected.</p>");
        }
        else
        {
            sb.Append("<table><tr><th>Severity</th><th>Rule</th><th>Window</th><th>Message</th></tr>");
            foreach (var f in report.LayoutFindings)
            {
                var sev = f.IsError ? "ERROR" : "WARN";
                var cls = f.IsError ? "fail" : string.Empty;
                sb.Append($"<tr><td class=\"{cls}\">{sev}</td><td>{Encode(f.Rule)}</td><td>{Encode(f.WindowName)}</td><td>{Encode(f.Message)}</td></tr>");
            }
            sb.Append("</table>");
        }

        sb.Append("<h2>Targeted Screenshots</h2><div class=\"gallery\">");
        foreach (var shot in report.Screenshots)
        {
            var rel = shot.RelativePath.Replace('\\', '/');
            var ok = shot.SanityPassed && shot.BaselinePassed;
            var cls = ok ? "pass" : "fail";
            sb.Append("<div class=\"shot\">");
            sb.Append($"<div><strong>{Encode(shot.Name)}</strong> <span class=\"{cls}\">[{(ok ? "OK" : "FAIL")}]</span></div>");
            sb.Append($"<a href=\"{Encode(rel)}\" target=\"_blank\"><img src=\"{Encode(rel)}\" alt=\"{Encode(shot.Name)}\" /></a>");
            sb.Append(string.Create(CultureInfo.InvariantCulture,
                $"<div class=\"meta\">{shot.Width}x{shot.Height} | nonBg={shot.NonBackgroundRatio:P1} | colors={shot.ColorBuckets}"));
            if (!string.IsNullOrEmpty(shot.AnnotatedRelativePath))
                sb.Append($" | <a href=\"{Encode(shot.AnnotatedRelativePath.Replace('\\', '/'))}\" target=\"_blank\">annotated</a>");
            if (!string.IsNullOrEmpty(shot.DiffRelativePath))
                sb.Append($" | <a href=\"{Encode(shot.DiffRelativePath.Replace('\\', '/'))}\" target=\"_blank\">diff</a>");
            if (!string.IsNullOrEmpty(shot.Note))
                sb.Append($"<div class=\"err\">{Encode(shot.Note)}</div>");
            sb.Append("</div></div>");
        }
        sb.Append("</div></body></html>");
        return sb.ToString();
    }

    private static void AppendSummaryCard(StringBuilder sb, string label, string value, string valueClass)
        => sb.Append($"<div class=\"card\"><div class=\"k\">{Encode(label)}</div><div class=\"v {valueClass}\">{Encode(value)}</div></div>");

    private static string Encode(string value) => WebUtility.HtmlEncode(value);
}
