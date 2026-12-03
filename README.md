# Vacation Request (Electron + C#)

Desktop app (Windows / macOS / Linux). It builds the HR vacation email (two tables + subject),
calculates your balance, and opens a new draft in Outlook. **It never sends mail itself**:
you add To / CC / From and press Send in Outlook.

## How it is built

| Part | Technology | Where |
|---|---|---|
| Window / desktop shell | Electron (via Electron.NET Core) | `app/Program.cs` |
| Logic, calculations, drafts, database | **C# (.NET 9)** | `app/*.cs` |
| Screens | HTML + CSS + JS (display only, no calculations) | `app/wwwroot/` |
| Storage | SQLite (`Microsoft.Data.Sqlite`) | `app/Store.cs` |
| Tests | xUnit | `tests/` |

Reading order: `VacationCalculator.cs` (the maths) → `EmailTemplate.cs` (the two HR tables)
→ `Store.cs` (SQLite) → `Services.cs` (validation + opening the draft) → `Program.cs` (API + window).

## Flow
1. Settings: full name, annual days (28), days already used, weekend days.
2. New request: From date / To date. Weekdays are listed; remove holidays or set Half day.
3. C# calculates days and the balance table; the preview shows the exact email.
4. **Open in Outlook** creates a new unsent email (subject + tables). Add To/CC/From, send it.
5. Back in the app click **I sent it**: only then the request is saved and the balance reduced.
   (**I did not send it** records nothing.)

How the draft is opened:
* Windows with classic Outlook: Outlook automation (your signature is kept).
* Otherwise (new Outlook, macOS, Linux): an `.eml` draft (`X-Unsent: 1`) is opened with Outlook (macOS) or the default mail app.
* **Copy email** always works: it copies the formatted tables to paste into any email.

## Run (development)
Requires .NET 9 SDK and Node.js 22+.

    cd app
    dotnet run

Tests: `dotnet test tests`

## Build installers
Per OS (see Electron.NET docs), from `app/`: `dotnet publish -c Release -r win-x64` (or `linux-x64`, `osx-arm64`, `osx-x64`).
A GitHub Actions workflow to build all three is planned.

## Data & security
* No passwords or mail accounts are stored; the app has no network access to mail servers.
* Data: `%APPDATA%\VacationRequest` (Windows), `~/Library/Application Support/VacationRequest` (macOS), `~/.config/VacationRequest` (Linux). One DB per user.
* Draft `.eml` files (they contain your dates) are kept in the `drafts` subfolder and deleted after a day.
* The local API only accepts localhost Host headers and requires a custom header on writes. All user text is HTML-encoded in the email.
