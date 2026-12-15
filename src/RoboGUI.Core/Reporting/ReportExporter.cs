using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RoboGUI.Core.Reporting;

/// <summary>把报告导出为 CSV / HTML / JSON。</summary>
public static class ReportExporter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string KindText(Robocopy.CopyItemKind kind) => kind switch
    {
        Robocopy.CopyItemKind.NewFile => Localization.Loc.Get("Kind.NewFile"),
        Robocopy.CopyItemKind.Newer => Localization.Loc.Get("Kind.Newer"),
        Robocopy.CopyItemKind.Older => Localization.Loc.Get("Kind.Older"),
        Robocopy.CopyItemKind.Changed => Localization.Loc.Get("Kind.Changed"),
        Robocopy.CopyItemKind.Tweaked => Localization.Loc.Get("Kind.Tweaked"),
        Robocopy.CopyItemKind.Same => Localization.Loc.Get("Kind.Same"),
        Robocopy.CopyItemKind.Skipped => Localization.Loc.Get("Kind.Skipped"),
        Robocopy.CopyItemKind.Extra => Localization.Loc.Get("Kind.Extra"),
        Robocopy.CopyItemKind.Mismatch => Localization.Loc.Get("Kind.Mismatch"),
        Robocopy.CopyItemKind.Failed => Localization.Loc.Get("Kind.Failed"),
        Robocopy.CopyItemKind.Directory => Localization.Loc.Get("Kind.Directory"),
        _ => Localization.Loc.Get("Kind.Unknown"),
    };

    public static string ToJson(CopyReport report) => JsonSerializer.Serialize(report, JsonOptions);

    public static string ToCsv(IEnumerable<ReportItem> items)
    {
        var builder = new StringBuilder();
        builder.AppendLine("类型,大小(字节),路径,作业单元");

        foreach (var item in items)
        {
            builder.Append(CsvField(KindText(item.Kind))).Append(',')
                .Append(item.Bytes.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(',')
                .Append(CsvField(item.Path)).Append(',')
                .AppendLine(CsvField(item.UnitName));
        }

        return builder.ToString();
    }

    public static string ToHtml(CopyReport report)
    {
        var builder = new StringBuilder(16 * 1024);
        builder.AppendLine("<!DOCTYPE html><html lang=\"zh-CN\"><head><meta charset=\"utf-8\"/>");
        builder.AppendLine("<title>RoboGUI 拷贝报告</title>");
        builder.AppendLine("<style>body{font-family:'Microsoft YaHei',Segoe UI,sans-serif;margin:24px;color:#1b2430;background:#f6f7f9}" +
                           "h1{font-size:20px}h2{font-size:15px;margin-top:24px}table{border-collapse:collapse;width:100%;background:#fff;font-size:13px}" +
                           "th,td{border:1px solid #e2e6ec;padding:5px 8px;text-align:left}th{background:#eef1f6;font-weight:600}" +
                           ".cards{display:flex;gap:12px;flex-wrap:wrap;margin:14px 0}.card{background:#fff;border:1px solid #e2e6ec;border-radius:8px;padding:10px 16px;min-width:110px}" +
                           ".card b{display:block;font-size:18px}.card span{color:#6b7280;font-size:12px}" +
                           ".k-Failed,.k-Mismatch{color:#b42318;font-weight:600}.k-Extra{color:#b45309}.k-Same,.k-Skipped{color:#6b7280}" +
                           "td.path{word-break:break-all}</style></head><body>");
        builder.AppendLine("<h1>RoboGUI 拷贝报告</h1>");
        builder.AppendLine($"<p>开始：{report.StartedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss} · 结束：{report.FinishedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss} · 耗时 {report.ElapsedSeconds:0.0}s · 模式：{ModeText(report)} · 结果：{(report.Cancelled ? "已取消" : report.Success ? "成功" : "存在失败")}{(report.DryRun ? "（预演 /L）" : string.Empty)}</p>");
        builder.AppendLine($"<p>源：{string.Join("；", report.Sources.Select(E))}</p>");

        builder.AppendLine("<div class=\"cards\">");
        Card(builder, "已复制", report.CopiedFiles);
        Card(builder, "已跳过", report.SkippedFiles);
        Card(builder, "目标多余", report.CountOf(Robocopy.CopyItemKind.Extra));
        Card(builder, "失败/不匹配", report.CountOf(Robocopy.CopyItemKind.Failed, Robocopy.CopyItemKind.Mismatch));
        Card(builder, "复制字节", SizeFormatter.Format(report.CopiedBytes));
        Card(builder, "清理半成品", report.CleanedPartialFiles);
        builder.AppendLine("</div>");

        if (report.Units.Count > 0)
        {
            builder.AppendLine("<h2>作业单元汇总</h2><table><tr><th>单元</th><th>目标</th><th>目录(总/复制/跳过/失败)</th><th>文件(总/复制/跳过/不匹配/失败/其他)</th><th>字节(总/复制)</th><th>退出</th></tr>");
            foreach (var unit in report.Units)
            {
                var t = unit.SummaryTable;
                builder.Append("<tr>")
                    .Append($"<td>{E(unit.Unit.Name)}</td><td class=\"path\">{E(unit.Unit.DestRoot)}</td>");

                if (t is null)
                {
                    builder.Append($"<td colspan=\"2\">{E(unit.Summary)}</td><td>-</td><td>{unit.ExitCode}</td>");
                }
                else
                {
                    builder.Append($"<td>{t.DirsTotal} / {t.DirsCopied} / {t.DirsSkipped} / {t.DirsFailed}</td>");
                    builder.Append($"<td>{t.FilesTotal} / {t.FilesCopied} / {t.FilesSkipped} / {t.FilesMismatch} / {t.FilesFailed} / {t.FilesExtras}</td>");
                    builder.Append($"<td>{t.BytesTotal} / {t.BytesCopied}</td>");
                    builder.Append($"<td>{unit.ExitCode}</td>");
                }

                builder.AppendLine("</tr>");
            }

            builder.AppendLine("</table>");
        }

        builder.AppendLine($"<h2>文件明细（{report.Items.Count:N0} 条{(report.ItemsTruncated ? "，已截断" : string.Empty)}）</h2>");
        builder.AppendLine("<table><tr><th>类型</th><th>大小(字节)</th><th>路径</th><th>作业单元</th></tr>");
        foreach (var item in report.Items)
        {
            builder.Append("<tr>")
                .Append($"<td class=\"k-{item.Kind}\">{E(KindText(item.Kind))}</td>")
                .Append($"<td>{item.Bytes}</td>")
                .Append($"<td class=\"path\">{E(item.Path)}</td>")
                .Append($"<td>{E(item.UnitName)}</td>")
                .AppendLine("</tr>");
        }

        builder.AppendLine("</table></body></html>");
        return builder.ToString();
    }

    private static string ModeText(CopyReport report) => report.Mode == Models.CopyMode.Mirror ? "镜像 /MIR" : "复制 /E";

    private static void Card(StringBuilder builder, string label, object value)
        => builder.AppendLine($"<div class=\"card\"><b>{E(value.ToString() ?? string.Empty)}</b><span>{E(label)}</span></div>");

    private static string E(string? text) => System.Net.WebUtility.HtmlEncode(text ?? string.Empty);

    private static string CsvField(string? value)
    {
        var text = value ?? string.Empty;
        if (text.IndexOfAny([',', '"', '\r', '\n']) < 0)
        {
            return text;
        }

        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }
}
