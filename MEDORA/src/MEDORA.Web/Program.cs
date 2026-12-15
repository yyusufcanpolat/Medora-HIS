using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;
using MEDORA.Core.Localization;
using MEDORA.Data.App;
using MEDORA.Data.Infrastructure;
using MEDORA.Web.Infrastructure;
using Microsoft.AspNetCore.RateLimiting;

// MEDORA kurumsal web sitesi: tanıtım, iletişim, randevu talebi ve canlı sohbet. Yalnızca 127.0.0.1 (loopback) üzerinde dinler; dış erişim açılmaz.
Console.OutputEncoding = System.Text.Encoding.UTF8;
var cfg = MedoraConfig.Load(args.SkipWhile(a => a != "--config").Skip(1).FirstOrDefault());
var portArg = args.SkipWhile(a => a != "--port").Skip(1).FirstOrDefault();
if (int.TryParse(portArg, out var p) && p is >= 1024 and <= 65535) cfg.WebPort = p;
try
{
    if (cfg.ProjectDatabase)
    {
        MEDORA.Data.Setup.ProjectDatabaseFiles.Prepare(cfg, false);
        MEDORA.Data.Setup.ProjectDatabaseFiles.VerifyKey(cfg);
    }
    else MEDORA.Data.Setup.LocalDb.EnsureStarted(cfg.Server);
}
catch (Exception ex) { Console.Error.WriteLine("MEDORA: " + ex.Message); return 2; }

// Port doluysa anlaşılır uyarı ver ve çık (başka bir servise bağlanmayı önlemek için sessizce başka porta geçilmez)
if (!WebRuntime.PortIsFree(cfg.WebPort))
{
    Console.Error.WriteLine(L.Get("tr", "err.port", cfg.WebPort));
    return 3;
}

var baseDir = AppContext.BaseDirectory;
var published = Directory.Exists(Path.Combine(baseDir, "wwwroot"));
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = published ? baseDir : null,
    EnvironmentName = Environments.Production,
});
if (!published) builder.WebHost.UseStaticWebAssets();
builder.WebHost.ConfigureKestrel(o =>
{
    o.Listen(IPAddress.Loopback, cfg.WebPort);
    o.AddServerHeader = false;
    o.Limits.MaxRequestBodySize = 10 * 1024 * 1024;
});

builder.Services.Configure<Microsoft.Extensions.WebEncoders.WebEncoderOptions>(o => o.TextEncoderSettings = new System.Text.Encodings.Web.TextEncoderSettings(System.Text.Unicode.UnicodeRanges.All));
builder.Services.AddSingleton(cfg);
builder.Services.AddSingleton(sp => new MedoraServices(cfg));
builder.Services.AddHostedService<MEDORA.Web.MaintenanceWorker>();
builder.Services.AddSingleton<MEDORA.Web.SupportChangeFeed>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<MEDORA.Web.SupportChangeFeed>());
builder.Services.AddRazorPages(o =>
{
    o.Conventions.AddPageRoute("/Yazilar", "/duyurular/{slug?}");
});
builder.Services.AddAntiforgery(o => { o.HeaderName = "X-CSRF-TOKEN"; o.Cookie.Name = "MEDORA.Csrf"; o.Cookie.SameSite = SameSiteMode.Strict; });
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    string Ip(HttpContext h) => h.Connection.RemoteIpAddress?.ToString() ?? "local";
    // Sınır yalnız form gönderimlerine (POST) uygulanır; sayfa gezinmesi (GET) sınırlanmaz.
    o.AddPolicy("forms", h => HttpMethods.IsGet(h.Request.Method) ? RateLimitPartition.GetNoLimiter("get") : RateLimitPartition.GetFixedWindowLimiter(Ip(h), _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) }));
    o.AddPolicy("poll", h => RateLimitPartition.GetFixedWindowLimiter(Ip(h), _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();
var services = app.Services.GetRequiredService<MedoraServices>();

app.UseExceptionHandler(e => e.Run(async ctx =>
{
    var ex = ctx.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()?.Error;
    if (ex != null) try { services.Audit.Error("Web", ex); } catch { }
    ctx.Response.StatusCode = 500;
    ctx.Response.ContentType = "text/plain; charset=utf-8";
    await ctx.Response.WriteAsync("MEDORA — " + (WebContext.Lang(ctx) == "en" ? "Service temporarily unavailable." : "Hizmet geçici olarak kullanılamıyor."));
}));
app.UseStatusCodePagesWithReExecute("/hata", "?code={0}");
app.Use(async (ctx, next) =>
{
    var h = ctx.Response.Headers;
    h["X-Content-Type-Options"] = "nosniff";
    h["X-Frame-Options"] = "DENY";
    h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
    h["Referrer-Policy"] = "same-origin";
    h["X-MEDORA-Service"] = "MEDORA.Web";
    h["Content-Security-Policy"] = $"default-src 'self'; connect-src 'self' ws://{ctx.Request.Host}; img-src 'self' data:; style-src 'self' 'unsafe-inline'; script-src 'self'; frame-src https://www.google.com https://maps.google.com; form-action 'self'; frame-ancestors 'none'; base-uri 'self'; object-src 'none'";
    await next();
});
app.UseStaticFiles(new StaticFileOptions { OnPrepareResponse = c => c.Context.Response.Headers["Cache-Control"] = "public,max-age=3600" });
app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });
app.UseRouting();
app.UseRateLimiter();
app.MapRazorPages();

// Canlı sohbet: WebSocket ile anlık iletim (istemci bağlanamazsa kısa aralıklı yoklamaya düşer)
app.Map(MEDORA.Web.SupportSocket.Path, (HttpContext ctx, MEDORA.Web.SupportChangeFeed feed, IHostApplicationLifetime life) => MEDORA.Web.SupportSocket.Handle(ctx, services, feed, life));

// Sağlık kontrolü: BAT dosyaları ve masaüstü bu uç noktayla doğru servise bağlandığını doğrular
app.MapGet("/health", () =>
{
    var sw = Stopwatch.StartNew();
    bool db;
    try { db = services.Db.Scalar<int>("SELECT 1") == 1; } catch { db = false; }
    return Results.Json(new { service = "MEDORA.Web", status = db ? "ok" : "degraded", database = db, latencyMs = sw.ElapsedMilliseconds, time = DateTime.UtcNow, pid = Environment.ProcessId },
        statusCode: db ? 200 : 503);
});

MEDORA.Web.Infrastructure.Photos.MediaExists = f => MEDORA.Core.Imaging.FileSniffer.SafeFileName(f) == f && File.Exists(Path.Combine(services.Web.ImageDirectory, f));

// Web görselleri: yalnızca kayıtlı ve bütünlüğü doğrulanmış dosyalar
app.MapGet("/media/{file}", (string file, HttpContext ctx) =>
{
    var img = services.Web.PublicImage(file);
    if (img == null) return Results.NotFound();
    ctx.Response.Headers["Cache-Control"] = "public,max-age=600";
    return Results.File(img.Value.Data, img.Value.ContentType);
});

app.MapGet("/logo", (HttpContext ctx) =>
{
    var data = services.System.Logo();
    if (data == null || data.Length == 0) return Results.Redirect("/img/medora-logo.svg");
    var kind = MEDORA.Core.Imaging.FileSniffer.Detect(data);
    return Results.File(data, MEDORA.Core.Imaging.FileSniffer.ContentType(kind));
});

app.MapGet("/dil/{lang}", async (string lang, string r, HttpContext ctx) =>
{
    lang = lang == "en" ? "en" : "tr";
    ctx.Response.Cookies.Append(WebContext.LangCookie, lang, new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Lax, MaxAge = TimeSpan.FromDays(365) });
    await Task.CompletedTask;
    return Results.LocalRedirect(WebContext.SafeReturn(r));
});

app.MapGet("/tema", async (string r, HttpContext ctx) =>
{
    var dark = WebContext.Theme(ctx) != "dark";
    ctx.Response.Cookies.Append(WebContext.ThemeCookie, dark ? "dark" : "light", new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Lax, MaxAge = TimeSpan.FromDays(365) });
    await Task.CompletedTask;
    return Results.LocalRedirect(WebContext.SafeReturn(r));
});

app.Lifetime.ApplicationStarted.Register(() =>
{
    WebRuntime.WritePidFile(cfg);
    Console.WriteLine($"MEDORA web sitesi hazır: {cfg.WebUrl}  (yalnız bu bilgisayardan erişilebilir)");
});
app.Lifetime.ApplicationStopping.Register(() => WebRuntime.DeletePidFile(cfg));

try
{
    app.Run();
    return 0;
}
catch (IOException ex) when (ex.InnerException is SocketException || ex is IOException)
{
    Console.Error.WriteLine(L.Get("tr", "err.port", cfg.WebPort) + " " + ex.Message);
    return 3;
}
