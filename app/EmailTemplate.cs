using System.Net;
using System.Text;
using static VacationRequest.VacationCalculator;

namespace VacationRequest;

/// <summary>Builds the email body in the HR template: table 1 (dates) and table 2 (balance).</summary>
public static class EmailTemplate
{
    private const string Td = "border:1px solid #000;padding:2px 6px;font-family:Calibri,Arial,sans-serif;font-size:11pt;";

    private static string E(string s) => WebUtility.HtmlEncode(s); // all user text is encoded

    public static string BuildHtml(string greeting, IEnumerable<DayRow> rows, Balance b, string name)
    {
        var sb = new StringBuilder();
        sb.Append("<div style=\"font-family:Calibri,Arial,sans-serif;font-size:11pt;\">");
        sb.Append("<p>").Append(E(greeting).Replace("\r\n", "\n").Replace("\n", "<br>")).Append("</p>");

        // Table 1 - blue header
        sb.Append("<table style=\"border-collapse:collapse;width:480px;\">");
        sb.Append($"<tr><td colspan=\"3\" style=\"{Td}background:#BDD7EE;font-weight:bold;text-align:center;\">1. Requested Vacation Dates</td></tr>");
        sb.Append($"<tr><td style=\"{Td}font-weight:bold;text-align:center;\">Date</td>" +
                  $"<td style=\"{Td}font-weight:bold;text-align:center;\">Full Day / Half Day</td>" +
                  $"<td style=\"{Td}font-weight:bold;text-align:center;\">Days Requested</td></tr>");
        foreach (var r in rows)
            sb.Append($"<tr><td style=\"{Td}\">{ToDmy(ParseDate(r.Date))}</td>" +
                      $"<td style=\"{Td}text-align:center;\">{r.Type} Day</td>" +
                      $"<td style=\"{Td}text-align:center;\">{Num(r.Days)}</td></tr>");
        sb.Append("</table><p>&nbsp;</p>");

        // Table 2 - green header
        sb.Append("<table style=\"border-collapse:collapse;width:480px;\">");
        sb.Append($"<tr><td colspan=\"2\" style=\"{Td}background:#E2EFDA;font-weight:bold;text-align:center;\">2. Vacation Balance</td></tr>");
        sb.Append($"<tr><td style=\"{Td}font-weight:bold;text-align:center;\">Description</td><td style=\"{Td}font-weight:bold;text-align:center;\">Days</td></tr>");
        void Line(string label, decimal v, bool bold = false)
        {
            var w = bold ? "font-weight:bold;" : "";
            sb.Append($"<tr><td style=\"{Td}{w}\">{label}</td><td style=\"{Td}{w}text-align:center;\">{Num(v)}</td></tr>");
        }
        Line("Total annual vacation", b.Total);
        Line("Vacation days already consumed", b.Consumed);
        Line("Balance before this request", b.Before);
        Line("Days requested now", b.Requested);
        Line("Remaining balance after this request", b.Remaining, bold: true);
        sb.Append("</table>");

        sb.Append("<p>Thanks,<br>").Append(E(name)).Append("</p></div>");
        return sb.ToString();
    }

    public static string BuildText(string greeting, IEnumerable<DayRow> rows, Balance b, string name)
    {
        var sb = new StringBuilder();
        sb.AppendLine(greeting).AppendLine();
        sb.AppendLine("1. Requested Vacation Dates");
        sb.AppendLine("Date\tFull Day / Half Day\tDays Requested");
        foreach (var r in rows) sb.AppendLine($"{ToDmy(ParseDate(r.Date))}\t{r.Type} Day\t{Num(r.Days)}");
        sb.AppendLine().AppendLine("2. Vacation Balance");
        sb.AppendLine($"Total annual vacation\t{Num(b.Total)}");
        sb.AppendLine($"Vacation days already consumed\t{Num(b.Consumed)}");
        sb.AppendLine($"Balance before this request\t{Num(b.Before)}");
        sb.AppendLine($"Days requested now\t{Num(b.Requested)}");
        sb.AppendLine($"Remaining balance after this request\t{Num(b.Remaining)}");
        sb.AppendLine().AppendLine("Thanks,").Append(name);
        return sb.ToString();
    }
}
