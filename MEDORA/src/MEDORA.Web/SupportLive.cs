using System.Collections.Concurrent;
using System.Data;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using MEDORA.Core.Localization;
using MEDORA.Data.App;
using MEDORA.Data.Infrastructure;
using MEDORA.Data.Services;
using MEDORA.Web.Infrastructure;

namespace MEDORA.Web;

/// <summary>
/// Canlı sohbet değişiklik akışı. Tek bir arka plan döngüsü, yalnız bağlı istemci varken saniyede bir
/// veritabanındaki değişiklik imzasını okur; imza değişince bekleyen tüm WebSocket bağlantılarını uyandırır.
/// Böylece bağlantı başına sürekli sorgu yapılmaz.
/// </summary>
public sealed class SupportChangeFeed : BackgroundService
{
    private readonly MedoraServices _s;
    private TaskCompletionSource _signal = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private string _token;
    private int _subscribers;

    public SupportChangeFeed(MedoraServices s) => _s = s;

    /// <summary>Bir sonraki değişiklikte tamamlanan görev.</summary>
    public Task NextChange => Volatile.Read(ref _signal).Task;
    public void Subscribe() => Interlocked.Increment(ref _subscribers);
    public void Unsubscribe() => Interlocked.Decrement(ref _subscribers);
    public int Subscribers => Volatile.Read(ref _subscribers);

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            if (Subscribers > 0)
            {
                try
                {
                    var t = _s.Support.ChangeToken();
                    if (t != _token)
                    {
                        _token = t;
                        Interlocked.Exchange(ref _signal, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
                    }
                }
                catch (Exception ex) { try { _s.Audit.Error("Web.SupportFeed", ex); } catch { } }
            }
            else _token = null;
            try { await Task.Delay(1000, stop); } catch (OperationCanceledException) { break; }
        }
    }
}

/// <summary>
/// /canli-sohbet/canli: ziyaretçinin kendi sohbeti için WebSocket uç noktası (sunucudan istemciye anlık iletim).
/// Mesaj gönderimi CSRF korumalı POST ile yapılır; soket yalnız yeni mesajları ve kapanma durumunu iletir.
/// Güvenlik: sohbet çerezi (HttpOnly, SameSite=Strict) + Origin denetimi + erişim anahtarı özeti doğrulaması + sohbet başına bağlantı sınırı;
/// anahtarın geçerliliği 30 saniyede bir yeniden denetlenir.
/// </summary>
public static class SupportSocket
{
    public const string Path = "/canli-sohbet/canli";
    public const int MaxPerChat = 3;
    private static readonly ConcurrentDictionary<int, int> PerChat = new();
    private static readonly TimeSpan Recheck = TimeSpan.FromSeconds(30);

    public static async Task Handle(HttpContext http, MedoraServices s, SupportChangeFeed feed, IHostApplicationLifetime life)
    {
        if (!http.WebSockets.IsWebSocketRequest) { http.Response.StatusCode = 400; return; }
        var origin = http.Request.Headers.Origin.ToString();
        if (!string.IsNullOrEmpty(origin) && !string.Equals(origin, $"{http.Request.Scheme}://{http.Request.Host}", StringComparison.OrdinalIgnoreCase))
        { http.Response.StatusCode = 403; return; }
        var chat = WebContext.Chat(http);
        if (chat == null) { http.Response.StatusCode = 401; return; }
        var (id, token) = chat.Value;
        long.TryParse(http.Request.Query["after"], out var last);
        bool closed;
        try { closed = s.Support.VisitorIsClosed(id, token); }
        catch (NotFoundException) { http.Response.StatusCode = 404; return; }

        if (PerChat.AddOrUpdate(id, 1, (_, n) => n + 1) > MaxPerChat)
        {
            PerChat.AddOrUpdate(id, 0, (_, n) => n - 1);
            http.Response.StatusCode = 429; return;
        }
        feed.Subscribe();
        try
        {
            using var ws = await http.WebSockets.AcceptWebSocketAsync();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted, life.ApplicationStopping);
            var receiving = DrainUntilClose(ws, cts.Token);
            var culture = L.Culture(WebContext.Lang(http));
            await Send(ws, new { type = "hello", closed }, cts.Token);
            if (closed) { await Close(ws, WebSocketCloseStatus.NormalClosure, "closed"); return; }
            while (ws.State == WebSocketState.Open)
            {
                var change = feed.NextChange;
                var rows = s.Support.VisitorMessages(id, token, last);
                closed = s.Support.VisitorIsClosed(id, token);
                if (rows.Rows.Count > 0 || closed)
                {
                    var msgs = Map(rows, culture);
                    if (rows.Rows.Count > 0) last = (long)rows.Rows[^1]["Id"];
                    await Send(ws, new { type = "messages", messages = msgs, closed }, cts.Token);
                }
                if (closed) { await Close(ws, WebSocketCloseStatus.NormalClosure, "closed"); break; }
                var done = await Task.WhenAny(change, receiving, Task.Delay(Recheck, cts.Token));
                if (done == receiving) break;
                if (life.ApplicationStopping.IsCancellationRequested)
                {
                    // Sunucu kapanıyor: 1001 bildirilir; istemci artan beklemeyle yeniden bağlanmayı dener
                    await Close(ws, WebSocketCloseStatus.EndpointUnavailable, "shutdown");
                    break;
                }
            }
            cts.Cancel();
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException) { }
        catch (NotFoundException) { }
        finally
        {
            feed.Unsubscribe();
            PerChat.AddOrUpdate(id, 0, (_, n) => n - 1);
        }
    }

    /// <summary>Sohbet mesajlarının istemciye giden ortak biçimi (yoklama ve WebSocket aynı biçimi kullanır).</summary>
    public static object[] Map(DataTable t, System.Globalization.CultureInfo culture) => t.Rows.Cast<DataRow>().Select(r => (object)new
    {
        id = (long)r["Id"], kind = (string)r["SenderKind"], text = (string)r["Text"],
        at = AppointmentService.ToLocal((DateTime)r["At"]).ToString("d MMM HH:mm", culture), sender = r["SenderName"] as string ?? ""
    }).ToArray();

    private static Task Send(WebSocket ws, object payload, CancellationToken ct)
        => ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(payload), WebSocketMessageType.Text, true, ct);

    private static async Task Close(WebSocket ws, WebSocketCloseStatus status, string reason)
    {
        if (ws.State == WebSocketState.Open)
        {
            using var t = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            try { await ws.CloseOutputAsync(status, reason, t.Token); } catch { }
        }
    }

    /// <summary>İstemciden veri beklenmez; gelen çerçeveler atılır, kapanış çerçevesinde görev tamamlanır.</summary>
    private static async Task DrainUntilClose(WebSocket ws, CancellationToken ct)
    {
        var buf = new byte[512];
        try
        {
            while (ws.State is WebSocketState.Open or WebSocketState.CloseSent)
            {
                var r = await ws.ReceiveAsync(buf, ct);
                if (r.MessageType == WebSocketMessageType.Close)
                {
                    if (ws.State == WebSocketState.CloseReceived) await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None);
                    return;
                }
            }
        }
        catch { }
    }
}
