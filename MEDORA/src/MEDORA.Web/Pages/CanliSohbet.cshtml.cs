using System.Data;
using MEDORA.Data.Infrastructure;
using MEDORA.Data.Services;
using MEDORA.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MEDORA.Web.Pages;

/// <summary>
/// Canlı sohbet (giriş gerekmez). Sitenin her sayfasındaki sohbet penceresi bu sayfanın işleyicilerini kullanır;
/// JavaScript kapalıysa aynı işlevler bu sayfada düz formlarla çalışır. Ziyaretçi yalnızca kendi sohbetini görebilir
/// (çerezdeki erişim anahtarı sunucuda özetle doğrulanır).
/// </summary>
[EnableRateLimiting("forms")]
public class CanliSohbetModel : MedoraPage
{
    public static readonly string[] Topics = { "appointment", "info", "price", "other" };

    [BindProperty] public string Name { get; set; }
    [BindProperty] public string Phone { get; set; }
    [BindProperty] public string Topic { get; set; }
    [BindProperty] public string Text { get; set; }
    public DataTable Messages { get; private set; }
    public bool Closed { get; private set; }
    public string Error { get; private set; }

    private bool WantsJson => Request.Headers.Accept.ToString().Contains("application/json");

    public void OnGet()
    {
        PageTitle = T("web.chat.title");
        var chat = WebContext.Chat(HttpContext);
        if (chat == null) return;
        try
        {
            Messages = S.Support.VisitorMessages(chat.Value.Id, chat.Value.Token);
            Closed = S.Support.VisitorIsClosed(chat.Value.Id, chat.Value.Token);
            if (Closed) { WebContext.ClearChat(HttpContext); Messages = null; }
        }
        catch (NotFoundException) { WebContext.ClearChat(HttpContext); }
    }

    public IActionResult OnGetMessages(long after)
    {
        var chat = WebContext.Chat(HttpContext);
        if (chat == null) return new JsonResult(new { none = true }) { StatusCode = 404 };
        try
        {
            var rows = S.Support.VisitorMessages(chat.Value.Id, chat.Value.Token, after);
            return new JsonResult(new { messages = SupportSocket.Map(rows, Culture), closed = S.Support.VisitorIsClosed(chat.Value.Id, chat.Value.Token) });
        }
        catch (NotFoundException) { WebContext.ClearChat(HttpContext); return new JsonResult(new { none = true }) { StatusCode = 404 }; }
    }

    public IActionResult OnPostStart()
    {
        PageTitle = T("web.chat.title");
        try
        {
            var topic = Topics.Contains(Topic) ? TopicTr(Topic) : null;
            var chat = S.Support.Start(Name, Phone, topic, Text, WebContext.Ip(HttpContext));
            WebContext.SetChat(HttpContext, chat.Id, chat.Token);
            if (WantsJson) return new JsonResult(new { ok = true, messages = SupportSocket.Map(S.Support.VisitorMessages(chat.Id, chat.Token), Culture) });
            return Redirect("/canli-sohbet");
        }
        catch (MedoraException ex) { return Fail(ex); }
    }

    public IActionResult OnPostSend(long after)
    {
        var chat = WebContext.Chat(HttpContext);
        if (chat == null) return WantsJson ? new JsonResult(new { none = true }) { StatusCode = 404 } : Redirect("/canli-sohbet");
        try
        {
            S.Support.VisitorSend(chat.Value.Id, chat.Value.Token, Text);
            if (WantsJson) return new JsonResult(new { messages = SupportSocket.Map(S.Support.VisitorMessages(chat.Value.Id, chat.Value.Token, after), Culture) });
            return Redirect("/canli-sohbet");
        }
        catch (NotFoundException) { WebContext.ClearChat(HttpContext); return WantsJson ? new JsonResult(new { none = true }) { StatusCode = 404 } : Redirect("/canli-sohbet"); }
        catch (MedoraException ex) { return Fail(ex); }
    }

    public IActionResult OnPostClose()
    {
        var chat = WebContext.Chat(HttpContext);
        if (chat != null) try { S.Support.VisitorClose(chat.Value.Id, chat.Value.Token); } catch (NotFoundException) { }
        WebContext.ClearChat(HttpContext);
        if (WantsJson) return new JsonResult(new { ok = true });
        Flash = T("web.chat.ended");
        return Redirect("/canli-sohbet");
    }

    private IActionResult Fail(MedoraException ex)
    {
        var text = ex is ValidationException ? T("web.chat.invalid") : ex.Key == "err.tooMany" ? T("web.form.tooMany") : ex.Key == "err.state" ? T("web.chat.closed") : ErrorText(ex);
        if (WantsJson) return new JsonResult(new { error = text }) { StatusCode = 400 };
        Error = text;
        OnGet();
        return Page();
    }

    /// <summary>Konu, personelin göreceği biçimde Türkçe kaydedilir.</summary>
    private static string TopicTr(string topic) => MEDORA.Core.Localization.L.Get("tr", "web.chat.topic." + topic);
}
