using System.Text;
using BreakFix.Core.Checks;
using BreakFix.Core.Infrastructure;

namespace BreakFix.Core.Reporting;

/// <summary>
/// Renders a <see cref="ScanReport"/> as a retro, monospace terminal report. Drives both
/// the in-app REPORT preview and the plaintext (.txt) export, so what a tech sees on screen
/// is exactly what lands in the file.
/// </summary>
public static class TextReportGenerator
{
    private const int Width = 62;          // total frame width in columns
    private const int Inner = Width - 2;   // space between the ║ borders

    public static string Generate(ScanReport report)
    {
        var sb = new StringBuilder();

        // ---- banner ----
        string edge = new string('═', Inner);
        sb.AppendLine("╔" + edge + "╗");
        sb.AppendLine(Center("PC DEPLOYMENT TOOLKIT  ::  MIGRATION REPORT"));
        sb.AppendLine("╚" + edge + "╝");
        sb.AppendLine();

        // ---- machine ----
        sb.AppendLine($"  DEVICE    : {report.MachineName}");
        sb.AppendLine($"  USER      : {report.UserName}");
        sb.AppendLine($"  WINDOWS   : {report.WindowsVersion}");
        sb.AppendLine($"  GENERATED : {report.GeneratedAt:yyyy-MM-dd HH:mm}");
        sb.AppendLine();

        // ---- summary ----
        Rule(sb);
        sb.AppendLine("  SUMMARY");
        SummaryLine(sb, "need attention", "[!!]", report.Count(CheckStatus.Warning));
        SummaryLine(sb, "ok", "[OK]", report.Count(CheckStatus.Ok));
        SummaryLine(sb, "info", "[i ]", report.Count(CheckStatus.Info));
        SummaryLine(sb, "not present", "[--]", report.Count(CheckStatus.NotApplicable));
        int errors = report.Count(CheckStatus.Error);
        if (errors > 0) SummaryLine(sb, "errors", "[XX]", errors);
        Rule(sb);
        sb.AppendLine();

        // ---- results (warnings / errors first) ----
        sb.AppendLine("  RESULTS");
        sb.AppendLine();
        foreach (var r in report.Results.OrderBy(SortKey))
        {
            sb.AppendLine($"  {Glyph(r.Status)} {r.Title}");
            if (!string.IsNullOrWhiteSpace(r.Headline))
                sb.AppendLine($"       {r.Headline}");
            foreach (var d in r.Details)
                sb.AppendLine($"         - {d.Label}: {d.Value}");
            if (r.Status == CheckStatus.Warning && !string.IsNullOrWhiteSpace(r.Recommendation))
                sb.AppendLine($"       >> {r.Recommendation}");
            sb.AppendLine();
        }

        // ---- action required ----
        Rule(sb);
        var warnings = report.Results.Where(r => r.Status == CheckStatus.Warning).ToList();
        if (warnings.Count > 0)
        {
            sb.AppendLine($"  ACTION REQUIRED  ({warnings.Count})");
            foreach (var r in warnings)
                sb.AppendLine($"    > {r.Title}: {r.Recommendation ?? r.Headline}");
        }
        else
        {
            sb.AppendLine("  ACTION REQUIRED  : none — no blockers found.");
        }
        Rule(sb);

        // ---- backup ----
        if (report.Backup is { } b)
        {
            sb.AppendLine();
            sb.AppendLine("  BACKUP COLLECTED");
            sb.AppendLine($"    Location : {b.FolderPath}");
            sb.AppendLine($"    Items    : {b.Items.Count}   Size: {Format.Bytes(b.TotalBytes)}");
        }

        sb.AppendLine();
        sb.AppendLine("  PC Deployment Toolkit · pre-wipe verification & migration helper");
        return sb.ToString();
    }

    private static void SummaryLine(StringBuilder sb, string label, string glyph, int count) =>
        sb.AppendLine($"    {label.PadRight(16)}{glyph}  {count,2}");

    private static void Rule(StringBuilder sb) =>
        sb.AppendLine("  " + new string('─', Inner - 2));

    private static string Center(string text)
    {
        if (text.Length > Inner) text = text[..Inner];
        int pad = Inner - text.Length;
        int left = pad / 2;
        return "║" + new string(' ', left) + text + new string(' ', pad - left) + "║";
    }

    private static string Glyph(CheckStatus s) => s switch
    {
        CheckStatus.Ok => "[OK]",
        CheckStatus.Warning => "[!!]",
        CheckStatus.Info => "[i ]",
        CheckStatus.Error => "[XX]",
        _ => "[--]"
    };

    private static int SortKey(CheckResult r) => r.Status switch
    {
        CheckStatus.Warning => 0,
        CheckStatus.Error => 1,
        CheckStatus.Ok => 2,
        CheckStatus.Info => 3,
        CheckStatus.NotApplicable => 4,
        _ => 5
    };
}
