namespace VacationRequest;

/// <summary>One requested day. Type is "Full" or "Half".</summary>
public record DayRow(string Date, string Type, decimal Days = 0);

/// <summary>The "2. Vacation Balance" table from the HR template.</summary>
public record Balance(decimal Total, decimal Consumed, decimal Before, decimal Requested, decimal Remaining);

/// <summary>What the UI sends when previewing, opening a draft, or confirming a request.</summary>
public record RequestInput(string Greeting, List<DayRow> Rows, bool AllowOverdraw = false);

public record ExpandInput(string Start, string End);

/// <summary>Result of validating + calculating a request.</summary>
public record PreparedRequest(string Subject, string Html, string Text, List<DayRow> Rows, Balance Balance);

/// <summary>Settings as seen by the UI.</summary>
public class SettingsDto
{
    public string FullName { get; set; } = "";
    public decimal AnnualTotal { get; set; } = 28;
    public decimal OpeningConsumed { get; set; } = 0;
    public int OpeningYear { get; set; } = DateTime.Now.Year;
    public string Weekend { get; set; } = "Friday,Saturday";

    // Fixed vacation taken every year (e.g. office Christmas closure). Always counted as consumed.
    public bool FixedEnabled { get; set; } = true;
    public int FixedStartDay { get; set; } = 24;
    public int FixedStartMonth { get; set; } = 12;
    public int FixedEndDay { get; set; } = 31;
    public int FixedEndMonth { get; set; } = 12;
}

public record HistoryItem(long Id, string SentAt, string Subject,
                          string StartDate, string EndDate, decimal Days, decimal Remaining);

/// <summary>Error that is safe to show to the user.</summary>
public class UserException(string message) : Exception(message);
