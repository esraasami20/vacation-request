using VacationRequest;
using Xunit;
using static VacationRequest.VacationCalculator;

public class CalculatorTests
{
    [Fact]
    public void Subject_SameYear_MatchesHrExample() =>
        Assert.Equal("Vacation Request \u2013 Ahmed Zidan \u2013 10 Nov to 14 Nov 2026",
            BuildSubject("Ahmed Zidan", new DateOnly(2026, 11, 10), new DateOnly(2026, 11, 14)));

    [Fact]
    public void Subject_AcrossYears_ShowsBothYears() =>
        Assert.Equal("Vacation Request \u2013 A \u2013 28 Dec 2026 to 2 Jan 2027",
            BuildSubject("A", new DateOnly(2026, 12, 28), new DateOnly(2027, 1, 2)));

    [Fact]
    public void Expand_SkipsFridayAndSaturday()
    {
        // Sun 8 Nov 2026 .. Sat 14 Nov 2026 -> 5 working days (Fri/Sat skipped)
        var d = ExpandDates(new DateOnly(2026, 11, 8), new DateOnly(2026, 11, 14), ParseWeekend("Friday,Saturday"));
        Assert.Equal(5, d.Count);
        Assert.DoesNotContain(d, x => x.DayOfWeek is DayOfWeek.Friday or DayOfWeek.Saturday);
    }

    [Fact]
    public void Rows_HalfDayCountsHalf_AndBalanceAddsUp()
    {
        var rows = NormaliseRows([new("2026-11-11", "Half"), new("2026-11-10", "Full")]);
        Assert.Equal("2026-11-10", rows[0].Date);
        var b = ComputeBalance(28, 10, rows.Sum(r => r.Days));
        Assert.Equal(new Balance(28, 10, 18, 1.5m, 16.5m), b);
    }

    [Fact]
    public void FixedVacation_24to31Dec_CountsWorkingDaysOnly()
    {
        var s = new SettingsDto(); // default 24/12 - 31/12, weekend Fri/Sat
        // 2026: 24 Thu, 25 Fri(w), 26 Sat(w), 27 Sun, 28 Mon, 29 Tue, 30 Wed, 31 Thu -> 6 working days
        Assert.Equal(6, FixedDays(2026, s).Count);
        Assert.DoesNotContain(FixedDays(2026, s), d => d.Day is 25 or 26);
        s.FixedEnabled = false;
        Assert.Empty(FixedDays(2026, s));
    }

    [Fact]
    public void FixedVacation_BadDate_Rejected() =>
        Assert.Throws<UserException>(() => FixedRange(2026, new SettingsDto { FixedStartDay = 31, FixedStartMonth = 2 }));

    [Fact]
    public void Rows_Duplicate_Rejected() =>
        Assert.Throws<UserException>(() => NormaliseRows([new("2026-11-10", "Full"), new("2026-11-10", "Half")]));

    [Fact]
    public void Email_EncodesHtml_AndContainsBothTables()
    {
        var html = EmailTemplate.BuildHtml("Hi <script>", [new("2026-11-10", "Full", 1)], ComputeBalance(28, 0, 1), "A & B");
        Assert.DoesNotContain("<script>", html);
        Assert.Contains("10/11/2026", html);
        Assert.Contains("Remaining balance after this request", html);
        Assert.Contains("A &amp; B", html);
    }

    [Fact]
    public void Draft_Eml_IsUnsent_HasSubjectAndTables()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        var rows = new List<DayRow> { new("2026-11-10", "Full", 1) };
        var p = new PreparedRequest("Vacation Request – A – 10 Nov 2026",
            EmailTemplate.BuildHtml("Hi", rows, ComputeBalance(28, 0, 1), "A"), "text", rows, ComputeBalance(28, 0, 1));
        var path = OutlookService.WriteEml(p, dir);
        var content = File.ReadAllText(path);
        Assert.Contains("X-Unsent: 1", content);
        var msg = MimeKit.MimeMessage.Load(path);
        Assert.Equal(p.Subject, msg.Subject);
        Assert.Contains("1. Requested Vacation Dates", msg.HtmlBody);
    }

    [Fact]
    public void Store_BalanceOnlyCountsRecordedRequests()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        var s = new Store(dir);
        Assert.Equal(0, s.SentDaysInYear(2026));
        s.RecordRequest("subj", [new("2026-11-10", "Full", 1), new("2026-11-11", "Half", 0.5m)], 26.5m);
        Assert.Equal(1.5m, s.SentDaysInYear(2026));
        Assert.Single(s.AlreadyRequested(["2026-11-10", "2026-11-12"]));
        s.DeleteRequest(s.ListRequests()[0].Id);
        Assert.Equal(0, s.SentDaysInYear(2026));
    }
}
