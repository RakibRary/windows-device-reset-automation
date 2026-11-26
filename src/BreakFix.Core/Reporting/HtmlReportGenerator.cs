using System.Net;
using System.Text;
using BreakFix.Core.Checks;
using BreakFix.Core.Infrastructure;

namespace BreakFix.Core.Reporting;

/// <summary>
/// Renders a <see cref="ScanReport"/> to a self-contained HTML file, styled as a retro
/// black terminal to match the toolkit's command-prompt look (Campbell colors, monospace,
/// a faint scanline, and a fake console title bar).
/// </summary>
public static class HtmlReportGenerator
{
    public static string Generate(ScanReport report)
    {
        var sb = new StringBuilder();
        sb.Append("""
        <!DOCTYPE html>
        <html lang="en">
        <head>
        <meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <title>BreakFix Migration Report</title>
        <style>
          :root {
            --bg:#0c0c0c; --panel:#141414; --panel2:#181818; --line:#2a2a2a;
            --fg:#cccccc; --dim:#7a7a7a; --bright:#f2f2f2;
            --ok:#16c60c; --warn:#f9f1a5; --info:#61d6d6; --na:#767676; --err:#e74856;
          }
          * { box-sizing:border-box; }
          html { -webkit-print-color-adjust:exact; print-color-adjust:exact; }
          body {
            font-family:"Cascadia Mono",Consolas,"Courier New",monospace;
            color:var(--fg); margin:0; background:var(--bg); line-height:1.5; font-size:14px;
            /* faint CRT scanline */
            background-image:repeating-linear-gradient(0deg,
              rgba(255,255,255,0.02) 0, rgba(255,255,255,0.02) 1px,
              transparent 1px, transparent 3px);
          }
          .wrap { max-width:880px; margin:0 auto; padding:28px 18px 64px; }

          /* fake console window */
          .term { border:1px solid var(--line); background:var(--panel); }
          .titlebar {
            display:flex; align-items:center; gap:8px; padding:8px 12px;
            background:#171717; border-bottom:1px solid var(--line); color:var(--dim); font-size:12px;
          }
          .dot { width:11px; height:11px; border-radius:50%; display:inline-block; }
          .dot.r{background:#e74856;} .dot.y{background:#f9f1a5;} .dot.g{background:#16c60c;}
          .titlebar .path { margin-left:6px; }
          .screen { padding:20px 22px; }

          .prompt { color:var(--ok); }
          h1 { font-size:18px; margin:2px 0 2px; color:var(--bright); letter-spacing:1px; }
          .sub { color:var(--dim); font-size:12.5px; margin-bottom:18px; }
          .cursor { display:inline-block; width:9px; height:15px; background:var(--ok);
                    vertical-align:-2px; margin-left:3px; animation:blink 1s steps(1) infinite; }
          @keyframes blink { 50% { opacity:0; } }

          .meta { margin:14px 0 20px; }
          .meta div { padding:2px 0; }
          .meta .k { color:var(--dim); display:inline-block; width:120px; }

          .rule { color:var(--line); white-space:nowrap; overflow:hidden; margin:14px 0; user-select:none; }

          .summary { display:flex; flex-wrap:wrap; gap:8px; margin:8px 0 24px; }
          .tag { border:1px solid; padding:3px 10px; font-size:12.5px; font-weight:700; white-space:nowrap; }
          .tag.ok{color:var(--ok);border-color:var(--ok);} .tag.warn{color:var(--warn);border-color:var(--warn);}
          .tag.info{color:var(--info);border-color:var(--info);} .tag.na{color:var(--na);border-color:var(--na);}
          .tag.err{color:var(--err);border-color:var(--err);}

          .card { border:1px solid var(--line); border-left-width:3px; background:var(--panel2);
                  margin:0 0 12px; }
          .card.ok{border-left-color:var(--ok);} .card.warn{border-left-color:var(--warn);}
          .card.info{border-left-color:var(--info);} .card.na{border-left-color:var(--na);}
          .card.err{border-left-color:var(--err);}
          .card-head { display:flex; align-items:center; gap:10px; padding:10px 14px;
                       border-bottom:1px solid var(--line); }
          .card-head .glyph { font-weight:700; }
          .card.ok .glyph{color:var(--ok);} .card.warn .glyph{color:var(--warn);}
          .card.info .glyph{color:var(--info);} .card.na .glyph{color:var(--na);}
          .card.err .glyph{color:var(--err);}
          .card-head .title { color:var(--bright); font-weight:700; flex:1; }
          .card-head .status { font-size:11.5px; color:var(--dim); letter-spacing:1px; }
          .card-body { padding:10px 14px 12px; }
          .headline { margin:0 0 8px; }
          .rec { color:var(--warn); margin:8px 0; }
          table.details { width:100%; border-collapse:collapse; font-size:13px; }
          table.details td { padding:3px 0; vertical-align:top; }
          table.details td.k { color:var(--dim); width:44%; padding-right:12px; }

          h3.section { color:var(--info); font-size:14px; margin:26px 0 12px; letter-spacing:1px; }
          footer { color:var(--dim); font-size:12px; margin-top:30px; }
        </style>
        </head>
        <body>
        <div class="wrap">
        <div class="term">
        """);

        // Fake console title bar
        sb.Append("""
        <div class="titlebar">
          <span class="dot r"></span><span class="dot y"></span><span class="dot g"></span>
          <span class="path">C:\BreakFix&gt; migration-report</span>
        </div>
        <div class="screen">
        """);

        // Header, like a typed command + banner
        sb.Append("<div><span class=\"prompt\">C:\\BreakFix&gt;</span> generate-report</div>");
        sb.Append("<h1>PC DEPLOYMENT TOOLKIT :: PRE-WIPE MIGRATION REPORT</h1>");
        sb.Append($"<div class=\"sub\">Generated {Enc(report.GeneratedAt.ToString("dddd, dd MMM yyyy HH:mm"))}"
                  + "<span class=\"cursor\"></span></div>");

        // Machine meta
        sb.Append("<div class=\"meta\">");
        sb.Append(MetaRow("DEVICE", report.MachineName));
        sb.Append(MetaRow("USER", report.UserName));
        sb.Append(MetaRow("WINDOWS", report.WindowsVersion));
        sb.Append("</div>");

        sb.Append(Rule());

        // Summary tags
        sb.Append("<div class=\"summary\">");
        sb.Append(Tag("warn", report.Count(CheckStatus.Warning), "NEED ATTENTION"));
        sb.Append(Tag("ok", report.Count(CheckStatus.Ok), "OK"));
        sb.Append(Tag("info", report.Count(CheckStatus.Info), "INFO"));
        sb.Append(Tag("na", report.Count(CheckStatus.NotApplicable), "NOT PRESENT"));
        if (report.Count(CheckStatus.Error) > 0)
            sb.Append(Tag("err", report.Count(CheckStatus.Error), "ERRORS"));
        sb.Append("</div>");

        // Results, warnings and errors first.
        foreach (var r in report.Results.OrderBy(SortKey))
            sb.Append(RenderCard(r));

        // Backup section
        if (report.Backup is { } backup)
        {
            sb.Append("<h3 class=\"section\">// BACKUP COLLECTED</h3>");
            sb.Append("<div class=\"card ok\"><div class=\"card-body\">");
            sb.Append($"<p class=\"headline\"><span class=\"prompt\">&gt;</span> Location: {Enc(backup.FolderPath)}<br>");
            sb.Append($"<span class=\"prompt\">&gt;</span> Items: {backup.Items.Count} &nbsp; Size: {Enc(Format.Bytes(backup.TotalBytes))}</p>");

            if (backup.Items.Count > 0)
            {
                sb.Append("<table class=\"details\">");
                foreach (var item in backup.Items)
                    sb.Append($"<tr><td class=\"k\">{Enc(item.Description)}</td><td>{Enc(item.RelativePath)} ({Enc(Format.Bytes(item.SizeBytes))})</td></tr>");
                sb.Append("</table>");
            }
            foreach (var note in backup.Notes)
                sb.Append($"<p class=\"rec\">! {Enc(note)}</p>");
            sb.Append("</div></div>");
        }

        sb.Append(Rule());
        sb.Append("<footer>PC Deployment Toolkit &middot; pre-wipe verification &amp; migration helper "
                  + "&mdash; <span class=\"prompt\">EOF</span></footer>");
        sb.Append("</div></div></div></body></html>");
        return sb.ToString();
    }

    private static string RenderCard(CheckResult r)
    {
        string cls = StatusClass(r.Status);
        var sb = new StringBuilder();
        sb.Append($"<div class=\"card {cls}\">");
        sb.Append("<div class=\"card-head\">");
        sb.Append($"<span class=\"glyph\">{Glyph(r.Status)}</span>");
        sb.Append($"<span class=\"title\">{Enc(r.Title)}</span>");
        sb.Append($"<span class=\"status\">{StatusLabel(r.Status)}</span>");
        sb.Append("</div><div class=\"card-body\">");

        if (!string.IsNullOrWhiteSpace(r.Headline))
            sb.Append($"<p class=\"headline\">{Enc(r.Headline)}</p>");

        if (r.Status == CheckStatus.Warning && !string.IsNullOrWhiteSpace(r.Recommendation))
            sb.Append($"<p class=\"rec\">&gt;&gt; {Enc(r.Recommendation!)}</p>");

        if (r.Details.Count > 0)
        {
            sb.Append("<table class=\"details\">");
            foreach (var d in r.Details)
                sb.Append($"<tr><td class=\"k\">{Enc(d.Label)}</td><td>{Enc(d.Value)}</td></tr>");
            sb.Append("</table>");
        }

        sb.Append("</div></div>");
        return sb.ToString();
    }

    private static string MetaRow(string label, string value) =>
        $"<div><span class=\"k\">{Enc(label)}</span>{Enc(value)}</div>";

    private static string Tag(string cls, int count, string label) =>
        $"<span class=\"tag {cls}\">[ {count} {Enc(label)} ]</span>";

    private static string Rule() =>
        "<div class=\"rule\">" + new string('=', 96) + "</div>";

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

    private static string StatusClass(CheckStatus s) => s switch
    {
        CheckStatus.Ok => "ok",
        CheckStatus.Warning => "warn",
        CheckStatus.Info => "info",
        CheckStatus.NotApplicable => "na",
        CheckStatus.Error => "err",
        _ => "na"
    };

    private static string StatusLabel(CheckStatus s) => s switch
    {
        CheckStatus.Ok => "OK",
        CheckStatus.Warning => "NEEDS ATTENTION",
        CheckStatus.Info => "INFO",
        CheckStatus.NotApplicable => "NOT PRESENT",
        CheckStatus.Error => "ERROR",
        _ => "INFO"
    };

    private static string Enc(string? s) => WebUtility.HtmlEncode(s ?? string.Empty);
}
