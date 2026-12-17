using System.Globalization;
using System.Net;
using System.Text;

namespace NetSwitch.Core;

public sealed record ReportAdapterRow(
    string Name,
    string Kind,
    string Health,
    int? Score,
    double? LatencyMs,
    double? LossPct,
    double? SpeedMbps,
    double UptimePct,
    long UsedBytes);

public sealed record ReportData(
    DateTimeOffset GeneratedAt,
    string AppVersion,
    string ActiveConnection,
    string ModeName,
    ReportAdapterRow[] Adapters,
    DnsBenchmarkResult[] DnsResults,
    AppUsageRow[] TopApps,
    DiagnosticFinding[] Findings,
    SwitchRecord[] RecentSwitches);

public static class HtmlReportBuilder
{
    public static string Build(ReportData data)
    {
        static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
        var sb = new StringBuilder(8192);
        sb.AppendLine("<!DOCTYPE html>");
        sb.AppendLine("<html lang=\"en\"><head><meta charset=\"utf-8\"><title>NetSwitch Network Quality Report</title>");
        sb.AppendLine("<style>");
        sb.AppendLine("body{font-family:'Segoe UI',system-ui,sans-serif;background:#0c111c;color:#f4f7fb;margin:0;padding:28px;line-height:1.5}");
        sb.AppendLine(".wrap{max-width:960px;margin:0 auto}h1{margin:0 0 4px;font-size:24px}h2{margin:24px 0 10px;font-size:15px;color:#60a5fa;text-transform:uppercase;letter-spacing:.05em}");
        sb.AppendLine(".meta{color:#8b9bb4;font-size:13px;margin-bottom:20px}.card{background:#121927;border:1px solid #1e293d;border-radius:12px;padding:16px;margin-bottom:16px}");
        sb.AppendLine("table{width:100%;border-collapse:collapse;font-size:13px}th,td{padding:8px 10px;text-align:left;border-bottom:1px solid #1e293d}");
        sb.AppendLine("th{color:#8b9bb4;font-weight:600}.num{text-align:right}.pill{display:inline-block;padding:2px 8px;border-radius:99px;font-size:11px;font-weight:600;background:#182a4a;color:#60a5fa}");
        sb.AppendLine("@media print{body{background:#fff;color:#0f172a;padding:12px}.card{background:#fff;border-color:#cbd5e1}th,td{border-color:#e2e8f0}h2{color:#2563eb}}");
        sb.AppendLine("</style></head><body><div class=\"wrap\">");
        sb.AppendLine($"<h1>NetSwitch Network Quality Report</h1>");
        sb.AppendLine($"<div class=\"meta\">Generated {E(data.GeneratedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture))} • Version {E(data.AppVersion)} • Active: <strong>{E(data.ActiveConnection)}</strong> • Mode: {E(data.ModeName)}</div>");

        sb.AppendLine("<div class=\"card\"><h2>Network Connections &amp; 24h Uptime</h2><table><thead><tr><th>Connection</th><th>Type</th><th>Health</th><th class=\"num\">Score</th><th class=\"num\">Latency</th><th class=\"num\">Loss</th><th class=\"num\">Speed</th><th class=\"num\">24h Uptime</th><th class=\"num\">Usage</th></tr></thead><tbody>");
        foreach (var a in data.Adapters)
        {
            sb.AppendLine($"<tr><td>{E(a.Name)}</td><td>{E(a.Kind)}</td><td><span class=\"pill\">{E(a.Health)}</span></td>" +
                $"<td class=\"num\">{(a.Score.HasValue ? a.Score.Value.ToString(CultureInfo.InvariantCulture) : "—")}</td>" +
                $"<td class=\"num\">{(a.LatencyMs.HasValue ? $"{a.LatencyMs.Value:0.#} ms" : "—")}</td>" +
                $"<td class=\"num\">{(a.LossPct.HasValue ? $"{a.LossPct.Value:0.#}%" : "—")}</td>" +
                $"<td class=\"num\">{(a.SpeedMbps.HasValue ? $"{a.SpeedMbps.Value:0.#} Mb/s" : "—")}</td>" +
                $"<td class=\"num\">{(a.UptimePct > 0 ? $"{a.UptimePct:0.#}%" : "—")}</td>" +
                $"<td class=\"num\">{E(TrafficFormat.Volume(a.UsedBytes))}</td></tr>");
        }
        sb.AppendLine("</tbody></table></div>");

        if (data.DnsResults.Length > 0)
        {
            sb.AppendLine("<div class=\"card\"><h2>DNS Benchmark</h2><table><thead><tr><th>DNS Provider</th><th>Category</th><th>Primary</th><th>Status</th><th class=\"num\">Avg Latency</th></tr></thead><tbody>");
            foreach (var d in data.DnsResults)
            {
                sb.AppendLine($"<tr><td>{E(d.Preset.Name)}</td><td>{E(d.Preset.Category)}</td><td>{E(d.Preset.PrimaryV4)}</td>" +
                    $"<td>{(d.Reachable ? "Reachable" : "Failed")}</td><td class=\"num\">{(d.AvgMs.HasValue ? $"{d.AvgMs.Value:0.#} ms" : "—")}</td></tr>");
            }
            sb.AppendLine("</tbody></table></div>");
        }

        if (data.TopApps.Length > 0)
        {
            sb.AppendLine("<div class=\"card\"><h2>Top Applications by Usage</h2><table><thead><tr><th>Application</th><th class=\"num\">Download</th><th class=\"num\">Upload</th><th class=\"num\">Total</th><th class=\"num\">Share</th></tr></thead><tbody>");
            foreach (var app in data.TopApps.Take(15))
            {
                sb.AppendLine($"<tr><td>{E(app.AppName)}</td><td class=\"num\">{E(TrafficFormat.Volume(app.RxBytes))}</td>" +
                    $"<td class=\"num\">{E(TrafficFormat.Volume(app.TxBytes))}</td><td class=\"num\">{E(TrafficFormat.Volume(app.TotalBytes))}</td>" +
                    $"<td class=\"num\">{app.SharePercent:0.#}%</td></tr>");
            }
            sb.AppendLine("</tbody></table></div>");
        }

        if (data.Findings.Length > 0)
        {
            sb.AppendLine("<div class=\"card\"><h2>Diagnostics Findings</h2><table><thead><tr><th>Severity</th><th>Title</th><th>Recommendation</th></tr></thead><tbody>");
            foreach (var f in data.Findings)
                sb.AppendLine($"<tr><td>{E(f.Severity.ToString())}</td><td>{E(f.Title)}</td><td>{E(f.Recommendation)}</td></tr>");
            sb.AppendLine("</tbody></table></div>");
        }

        if (data.RecentSwitches.Length > 0)
        {
            sb.AppendLine("<div class=\"card\"><h2>Recent Switch History</h2><table><thead><tr><th>Time</th><th>Connection</th><th>Outcome</th></tr></thead><tbody>");
            foreach (var s in data.RecentSwitches.TakeLast(20).Reverse())
                sb.AppendLine($"<tr><td>{E(s.At.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture))}</td><td>{E(s.Connection)}</td><td>{E(s.Outcome)}</td></tr>");
            sb.AppendLine("</tbody></table></div>");
        }

        sb.AppendLine("</div></body></html>");
        return sb.ToString();
    }
}
