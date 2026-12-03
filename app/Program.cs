using ElectronNET;
using ElectronNET.API;
using ElectronNET.API.Entities;
using VacationRequest;

var builder = WebApplication.CreateBuilder(args);

// ---------- where the user's private data lives ----------
// Windows: %APPDATA%\VacationRequest   macOS: ~/Library/Application Support/VacationRequest   Linux: ~/.config/VacationRequest
var dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VacationRequest");
Directory.CreateDirectory(dataDir);
if (!OperatingSystem.IsWindows())
    File.SetUnixFileMode(dataDir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); // 700
var draftsDir = Path.Combine(dataDir, "drafts");

builder.Services.AddElectron();
builder.Services.AddSingleton(new Store(dataDir));
builder.Services.AddSingleton<SettingsService>();
builder.Services.AddSingleton<OutlookService>();
builder.Services.AddSingleton<ClipboardService>();
builder.Services.AddSingleton<RequestService>();

// ---------- Electron window ----------
builder.UseElectron(args, async () =>
{
    var window = await Electron.WindowManager.CreateWindowAsync(new BrowserWindowOptions
    {
        Width = 1100, Height = 820, Show = false, Title = "Vacation Request",
        WebPreferences = new WebPreferences { NodeIntegration = false, ContextIsolation = true },
    });
    window.OnReadyToShow += () => window.Show();
});

var app = builder.Build();

// ---------- local API guard ----------
// The UI talks to this local server. Block anything that is not our own page:
// wrong Host (DNS rebinding) or missing custom header on writes (cross-site requests from a browser).
app.Use(async (ctx, next) =>
{
    var host = ctx.Request.Host.Host;
    if (host is not ("localhost" or "127.0.0.1" or "[::1]" or "::1")) { ctx.Response.StatusCode = 403; return; }
    if (ctx.Request.Path.StartsWithSegments("/api") && ctx.Request.Method != "GET"
        && ctx.Request.Headers["X-Requested-With"] != "VacationApp") { ctx.Response.StatusCode = 403; return; }
    ctx.Response.Headers["Content-Security-Policy"] =
        "default-src 'self'; style-src 'self' 'unsafe-inline'; frame-src 'self'; img-src 'self' data:; base-uri 'none'; form-action 'none'";
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    await next();
});

app.UseDefaultFiles();
app.UseStaticFiles();

var api = app.MapGroup("/api");

// UserException messages are safe to show; anything else is logged and hidden.
api.AddEndpointFilter(async (ctx, next) =>
{
    try { return await next(ctx); }
    catch (UserException ex) { return Results.BadRequest(new { error = ex.Message }); }
    catch (Exception ex)
    {
        ctx.HttpContext.RequestServices.GetRequiredService<ILogger<Program>>().LogError(ex, "Unhandled error");
        return Results.Json(new { error = "Unexpected error." }, statusCode: 500);
    }
});

api.MapGet("/settings", (SettingsService s) => s.Get());
api.MapPut("/settings", (SettingsDto dto, SettingsService s) => { s.Save(dto); return Results.Ok(s.Get()); });

api.MapGet("/summary", (int? year, RequestService r) => r.Summary(year ?? DateTime.Now.Year));

api.MapPost("/expand", (ExpandInput i, RequestService r) => r.Expand(i));

// Preview: subject + email HTML + balance. Nothing is opened or saved.
api.MapPost("/preview", (RequestInput i, RequestService r) =>
{
    var p = r.Prepare(i, enforceBalance: false);
    return Results.Ok(new { p.Subject, p.Html, p.Balance });
});

// Open a new unsent draft in Outlook. The balance is NOT changed yet.
api.MapPost("/open-draft", (RequestInput i, RequestService r, OutlookService o, ClipboardService clip) =>
{
    var p = r.Prepare(i, enforceBalance: true);
    var res = o.OpenDraft(p, draftsDir);
    if (res.PasteBody) clip.Copy(p);      // body goes on the clipboard; the user pastes it into the new email
    return Results.Ok(new { p.Subject, p.Balance, openedIn = res.App, pasteBody = res.PasteBody });
});

// Copy the formatted email (tables as real tables) to the clipboard.
api.MapPost("/copy", (RequestInput i, RequestService r, ClipboardService clip) =>
{
    var p = r.Prepare(i, enforceBalance: false);
    clip.Copy(p);
    return Results.Ok(new { p.Subject });
});

// User says "I sent it": only now is the request saved and the balance reduced.
api.MapPost("/confirm", (RequestInput i, RequestService r, Store store) =>
{
    var p = r.Prepare(i, enforceBalance: true);
    var id = store.RecordRequest(p.Subject, p.Rows, p.Balance.Remaining);
    return Results.Ok(new { id, p.Subject, p.Balance });
});

api.MapGet("/history", (Store s) => s.ListRequests());
api.MapDelete("/history/{id:long}", (long id, Store s) => { s.DeleteRequest(id); return Results.NoContent(); });

app.Run();
