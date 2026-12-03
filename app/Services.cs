using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using MimeKit;
using static VacationRequest.VacationCalculator;

namespace VacationRequest;

/// <summary>Reads/writes settings, converting between the DB's key/value rows and SettingsDto.</summary>
public class SettingsService(Store store)
{
    public SettingsDto Get()
    {
        var r = store.GetSettingsRaw();
        string S(string k, string def = "") => r.TryGetValue(k, out var v) ? v : def;
        decimal D(string k, decimal def) => decimal.TryParse(S(k), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : def;
        return new SettingsDto
        {
            FullName = S("fullName"),
            AnnualTotal = D("annualTotal", 28),
            OpeningConsumed = D("openingConsumed", 0),
            OpeningYear = (int)D("openingYear", DateTime.Now.Year),
            Weekend = S("weekend", "Friday,Saturday"),
            FixedEnabled = S("fixedEnabled", "1") == "1",
            FixedStartDay = (int)D("fixedStartDay", 24), FixedStartMonth = (int)D("fixedStartMonth", 12),
            FixedEndDay = (int)D("fixedEndDay", 31), FixedEndMonth = (int)D("fixedEndMonth", 12),
        };
    }

    public void Save(SettingsDto s)
    {
        if (string.IsNullOrWhiteSpace(s.FullName)) throw new UserException("Full name is required.");
        if (s.AnnualTotal is < 0 or > 366) throw new UserException("Annual vacation total is invalid.");
        if (s.OpeningConsumed < 0) throw new UserException("Days already consumed cannot be negative.");
        ParseWeekend(s.Weekend); // validates
        if (s.FixedEnabled) FixedRange(2024, s); // validates day/month and order (2024 is a leap year)

        store.SaveSettingsRaw(new Dictionary<string, string>
        {
            ["fixedEnabled"] = s.FixedEnabled ? "1" : "0",
            ["fixedStartDay"] = s.FixedStartDay.ToString(CultureInfo.InvariantCulture),
            ["fixedStartMonth"] = s.FixedStartMonth.ToString(CultureInfo.InvariantCulture),
            ["fixedEndDay"] = s.FixedEndDay.ToString(CultureInfo.InvariantCulture),
            ["fixedEndMonth"] = s.FixedEndMonth.ToString(CultureInfo.InvariantCulture),
            ["fullName"] = s.FullName.Trim(),
            ["annualTotal"] = s.AnnualTotal.ToString(CultureInfo.InvariantCulture),
            ["openingConsumed"] = s.OpeningConsumed.ToString(CultureInfo.InvariantCulture),
            ["openingYear"] = s.OpeningYear.ToString(CultureInfo.InvariantCulture),
            ["weekend"] = s.Weekend,
        });
    }
}

/// <summary>
/// Opens a new, unsent email in the user's mail app with the subject and tables filled in.
/// The user adds To / CC / From and presses Send themselves. Nothing is sent by this app.
///  - Windows + classic Outlook: Outlook automation (keeps the user's signature).
///  - Otherwise: an .eml draft (header "X-Unsent: 1") opened with Outlook (macOS) or the default mail app.
/// </summary>
public class OutlookService(ILogger<OutlookService> log)
{
    /// <summary>PasteBody = true means the body could not be filled in automatically: the caller must put it on the clipboard.</summary>
    public record DraftResult(string App, bool PasteBody);

    public DraftResult OpenDraft(PreparedRequest r, string draftsDir)
    {
        // 1) Windows + classic Outlook: full automation, body filled in.
        if (OperatingSystem.IsWindows() && TryOutlookCom(r)) return new("Outlook", false);

        // 2) macOS / Linux: .eml draft (Outlook for Mac, Thunderbird...). Windows is skipped here because
        //    "new Outlook" / Mail have no .eml association and fail.
        if (!OperatingSystem.IsWindows())
        {
            try
            {
                OpenFile(WriteEml(r, draftsDir));
                return new(OperatingSystem.IsMacOS() ? "Outlook (or your default mail app)" : "your default mail app", false);
            }
            catch (Exception ex) { log.LogWarning(ex, ".eml draft could not be opened, using mailto"); }
        }

        // 3) Universal fallback (new Outlook, any mail app): new email with the subject; body is pasted by the user.
        OpenMailto(r.Subject);
        return new("your default mail app", true);
    }

    /// <summary>mailto: can only carry plain text, so only the subject goes in the link.</summary>
    private static void OpenMailto(string subject)
    {
        var url = "mailto:?subject=" + Uri.EscapeDataString(subject); // fully escaped: no injection possible
        if (OperatingSystem.IsWindows()) Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        else if (OperatingSystem.IsMacOS()) Run("open", url);
        else if (Run("xdg-open", url) != 0) throw new UserException("No mail app found. Use 'Copy email' and paste it into your email.");
    }

    [SupportedOSPlatform("windows")]
    private bool TryOutlookCom(PreparedRequest r)
    {
        try
        {
            var type = Type.GetTypeFromProgID("Outlook.Application"); // only classic Outlook registers this
            if (type is null) return false;
            dynamic app = Activator.CreateInstance(type)!;
            dynamic mail = app.CreateItem(0); // olMailItem
            mail.Subject = r.Subject;
            mail.Display();                    // show first so Outlook adds the user's signature
            string existing = mail.HTMLBody ?? "";
            var m = Regex.Match(existing, "<body[^>]*>", RegexOptions.IgnoreCase);
            mail.HTMLBody = m.Success
                ? existing.Insert(m.Index + m.Length, r.Html)   // our tables above the signature
                : r.Html + existing;
            return true;
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Outlook automation unavailable, falling back to .eml draft");
            return false;
        }
    }

    public static string WriteEml(PreparedRequest r, string dir)
    {
        Directory.CreateDirectory(dir);
        foreach (var old in Directory.GetFiles(dir, "*.eml")) // drafts hold vacation data: don't keep them
            if (File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddDays(-1)) File.Delete(old);

        var msg = new MimeMessage { Subject = r.Subject };
        msg.Headers.Add("X-Unsent", "1"); // tells Outlook/Thunderbird to open it as an editable draft
        msg.Body = new BodyBuilder { HtmlBody = r.Html, TextBody = r.Text }.ToMessageBody();
        var path = Path.Combine(dir, $"Vacation-Request-{Guid.NewGuid():N}.eml");
        using (var fs = File.Create(path)) msg.WriteTo(fs);
        return path;
    }

    private static void OpenFile(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        else if (OperatingSystem.IsMacOS())
        {
            if (Run("open", "-a", "Microsoft Outlook", path) != 0) Run("open", path);
        }
        else
        {
            if (Run("xdg-open", path) != 0) throw new UserException("No default mail app found to open the draft. Use 'Copy email' instead.");
        }
    }

    private static int Run(string exe, params string[] args)
    {
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, RedirectStandardError = true };
        foreach (var a in args) psi.ArgumentList.Add(a); // no shell, so no injection
        try
        {
            using var p = Process.Start(psi)!;
            p.WaitForExit(10_000);
            return p.HasExited ? p.ExitCode : 0;
        }
        catch { return -1; }
    }
}

/// <summary>Puts the formatted email on the clipboard (HTML + plain text) so it pastes with its tables.</summary>
public class ClipboardService
{
    public void Copy(PreparedRequest p) =>
        ElectronNET.API.Electron.Clipboard.Write(new ElectronNET.API.Entities.Data { Text = p.Text, Html = p.Html });
}

/// <summary>Validates input and does ALL calculations on the C# side (the UI is only a display).</summary>
public class RequestService(Store store, SettingsService settings)
{
    public List<DayRow> Expand(ExpandInput i)
    {
        var s = settings.Get();
        var start = ParseDate(i.Start); var end = ParseDate(i.End);
        if (end < start) throw new UserException("End date is before start date.");
        if (end.DayNumber - start.DayNumber > 120) throw new UserException("Range is too long (max 120 days).");
        // days inside the fixed yearly vacation are already deducted, so they are not offered again
        var fixedDays = Enumerable.Range(start.Year, end.Year - start.Year + 1).SelectMany(y => FixedDays(y, s)).ToHashSet();
        return ExpandDates(start, end, ParseWeekend(s.Weekend)).Where(d => !fixedDays.Contains(d))
            .Select(d => new DayRow(d.ToString("yyyy-MM-dd"), "Full", 1)).ToList();
    }

    /// <summary>Current balance for a year, including the days reserved for the fixed yearly vacation.</summary>
    public object Summary(int year)
    {
        var s = settings.Get();
        var fixedDays = FixedDays(year, s);
        var used = store.SentDaysInYear(year) + (year == s.OpeningYear ? s.OpeningConsumed : 0);
        var consumed = used + fixedDays.Count;
        string? label = null;
        if (s.FixedEnabled)
        {
            var (a, b) = FixedRange(year, s);
            label = $"{ToDmy(a)} to {ToDmy(b)}";
        }
        return new { year, total = s.AnnualTotal, reserved = fixedDays.Count, reservedLabel = label,
                     consumed, remaining = s.AnnualTotal - consumed };
    }

    public PreparedRequest Prepare(RequestInput input, bool enforceBalance)
    {
        var s = settings.Get();
        if (s.FullName == "") throw new UserException("Please enter your full name in Settings first.");

        if (input.Rows is null || input.Rows.Count == 0) throw new UserException("No vacation dates selected.");
        if (input.Rows.Count > 120) throw new UserException("Too many days in one request.");
        var rows = NormaliseRows(input.Rows);
        var year = ParseDate(rows[0].Date).Year;
        if (ParseDate(rows[^1].Date).Year != year)
            throw new UserException("A request cannot span two calendar years. Please send two requests.");

        var dup = store.AlreadyRequested(rows.Select(r => r.Date)).ToList();
        if (dup.Count > 0)
            throw new UserException("Already requested before: " + string.Join(", ", dup.Select(d => ToDmy(ParseDate(d)))));

        var fixedDays = FixedDays(year, s);
        var clash = rows.Where(r => fixedDays.Contains(ParseDate(r.Date))).ToList();
        if (clash.Count > 0)
            throw new UserException("Already covered by your fixed yearly vacation (already deducted): " +
                string.Join(", ", clash.Select(r => ToDmy(ParseDate(r.Date)))));

        // consumed = days entered as already used + confirmed requests + the fixed yearly vacation (always taken)
        var consumed = store.SentDaysInYear(year) + (year == s.OpeningYear ? s.OpeningConsumed : 0) + fixedDays.Count;
        var requested = rows.Sum(r => r.Days);
        var balance = ComputeBalance(s.AnnualTotal, consumed, requested);
        if (enforceBalance && balance.Remaining < 0 && !input.AllowOverdraw)
            throw new UserException("This request exceeds your remaining balance.");

        var greeting = string.IsNullOrWhiteSpace(input.Greeting) ? "Dear all," : input.Greeting.Trim();
        var subject = BuildSubject(s.FullName, ParseDate(rows[0].Date), ParseDate(rows[^1].Date));
        return new PreparedRequest(subject,
            EmailTemplate.BuildHtml(greeting, rows, balance, s.FullName),
            EmailTemplate.BuildText(greeting, rows, balance, s.FullName),
            rows, balance);
    }
}
