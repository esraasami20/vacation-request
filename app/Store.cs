using System.Globalization;
using Microsoft.Data.Sqlite;

namespace VacationRequest;

/// <summary>
/// SQLite storage. One database file per user (in their own profile folder), so every
/// person running the app has their own settings and vacation history.
/// </summary>
public class Store
{
    private readonly string _connStr;
    private readonly object _lock = new();

    public Store(string dir)
    {
        Directory.CreateDirectory(dir);
        _connStr = new SqliteConnectionStringBuilder { DataSource = Path.Combine(dir, "vacation.db") }.ToString();
        Exec("""
            CREATE TABLE IF NOT EXISTS settings (key TEXT PRIMARY KEY, value TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS requests (
              id INTEGER PRIMARY KEY AUTOINCREMENT,
              sent_at TEXT NOT NULL, subject TEXT NOT NULL,
              start_date TEXT NOT NULL, end_date TEXT NOT NULL,
              days REAL NOT NULL, remaining REAL NOT NULL);
            CREATE TABLE IF NOT EXISTS request_days (
              request_id INTEGER NOT NULL REFERENCES requests(id) ON DELETE CASCADE,
              date TEXT NOT NULL, type TEXT NOT NULL, days REAL NOT NULL);
            CREATE INDEX IF NOT EXISTS idx_rd_date ON request_days(date);
            """);
    }

    private SqliteConnection Open()
    {
        var c = new SqliteConnection(_connStr);
        c.Open();
        using var p = c.CreateCommand();
        p.CommandText = "PRAGMA foreign_keys = ON;";
        p.ExecuteNonQuery();
        return c;
    }

    private void Exec(string sql)
    {
        lock (_lock) { using var c = Open(); using var cmd = c.CreateCommand(); cmd.CommandText = sql; cmd.ExecuteNonQuery(); }
    }

    // ---- settings (all queries are parameterised) ----
    public Dictionary<string, string> GetSettingsRaw()
    {
        lock (_lock)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT key, value FROM settings";
            using var r = cmd.ExecuteReader();
            var d = new Dictionary<string, string>();
            while (r.Read()) d[r.GetString(0)] = r.GetString(1);
            return d;
        }
    }

    public void SaveSettingsRaw(Dictionary<string, string> values)
    {
        lock (_lock)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            foreach (var (k, v) in values)
            {
                using var cmd = c.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT INTO settings(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=excluded.value";
                cmd.Parameters.AddWithValue("$k", k);
                cmd.Parameters.AddWithValue("$v", v);
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    // ---- vacation data ----

    /// <summary>Sum of all days already sent in the given calendar year.</summary>
    public decimal SentDaysInYear(int year)
    {
        lock (_lock)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT COALESCE(SUM(days),0) FROM request_days WHERE substr(date,1,4)=$y";
            cmd.Parameters.AddWithValue("$y", year.ToString(CultureInfo.InvariantCulture));
            return Convert.ToDecimal(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
    }

    /// <summary>Which of these dates were already requested before (avoid double booking).</summary>
    public List<string> AlreadyRequested(IEnumerable<string> dates)
    {
        var found = new List<string>();
        lock (_lock)
        {
            using var c = Open();
            foreach (var d in dates)
            {
                using var cmd = c.CreateCommand();
                cmd.CommandText = "SELECT 1 FROM request_days WHERE date=$d LIMIT 1";
                cmd.Parameters.AddWithValue("$d", d);
                if (cmd.ExecuteScalar() is not null) found.Add(d);
            }
        }
        return found;
    }

    /// <summary>Called ONLY after the user confirms they sent the email.</summary>
    public long RecordRequest(string subject, IReadOnlyList<DayRow> rows, decimal remaining)
    {
        lock (_lock)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            using var ins = c.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = """
                INSERT INTO requests(sent_at,subject,start_date,end_date,days,remaining)
                VALUES($sent,$subj,$s,$e,$days,$rem); SELECT last_insert_rowid();
                """;
            ins.Parameters.AddWithValue("$sent", DateTime.UtcNow.ToString("o"));
            ins.Parameters.AddWithValue("$subj", subject);
            ins.Parameters.AddWithValue("$s", rows[0].Date);
            ins.Parameters.AddWithValue("$e", rows[^1].Date);
            ins.Parameters.AddWithValue("$days", (double)rows.Sum(r => r.Days));
            ins.Parameters.AddWithValue("$rem", (double)remaining);
            var id = (long)ins.ExecuteScalar()!;
            foreach (var r in rows)
            {
                using var d = c.CreateCommand();
                d.Transaction = tx;
                d.CommandText = "INSERT INTO request_days(request_id,date,type,days) VALUES($id,$date,$t,$days)";
                d.Parameters.AddWithValue("$id", id);
                d.Parameters.AddWithValue("$date", r.Date);
                d.Parameters.AddWithValue("$t", r.Type);
                d.Parameters.AddWithValue("$days", (double)r.Days);
                d.ExecuteNonQuery();
            }
            tx.Commit();
            return id;
        }
    }

    public List<HistoryItem> ListRequests()
    {
        lock (_lock)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT id,sent_at,subject,start_date,end_date,days,remaining FROM requests ORDER BY id DESC";
            using var r = cmd.ExecuteReader();
            var list = new List<HistoryItem>();
            while (r.Read())
                list.Add(new HistoryItem(r.GetInt64(0), r.GetString(1), r.GetString(2),
                    r.GetString(3), r.GetString(4), (decimal)r.GetDouble(5), (decimal)r.GetDouble(6)));
            return list;
        }
    }

    /// <summary>Delete a history entry (e.g. request cancelled) - the days return to the balance.</summary>
    public void DeleteRequest(long id)
    {
        lock (_lock)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "DELETE FROM requests WHERE id=$id";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
    }
}
