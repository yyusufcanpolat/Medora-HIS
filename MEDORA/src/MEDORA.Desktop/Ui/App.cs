using MEDORA.Core.Localization;
using MEDORA.Data.App;
using MEDORA.Data.Infrastructure;
using Microsoft.Data.SqlClient;

namespace MEDORA.Desktop.Ui;

/// <summary>Uygulama oturumu: servisler ve oturum açmış kullanıcının yerel uygulama servisleri için yetki bağlamı.</summary>
public static class App
{
    public static MedoraServices S { get; set; }
    public static UserContext User { get; set; }
    /// <summary>Sistem ayarlarından yüklenen kurum logosu (yoksa yerleşik MEDORA amblemi çizilir).</summary>
    public static Bitmap CustomLogo { get; private set; }
    public static event Action LogoChanged;
    public static void ReloadLogo()
    {
        try
        {
            var bytes = S?.System.Logo();
            var old = CustomLogo;
            CustomLogo = bytes == null ? null : Views.ViewKit.FromBytes(bytes);
            old?.Dispose();
        }
        catch { CustomLogo = null; }
        LogoChanged?.Invoke();
    }
    /// <summary>Herhangi bir ekranda kayıt değiştiğinde artar; açık diğer sayfalar etkinleştiğinde bu sayaçla bayatlığını anlar ve yenilenir.</summary>
    public static int DataVersion { get; private set; }
    public static event Action DataChanged;
    public static void MarkChanged() { DataVersion++; DataChanged?.Invoke(); }
    public static string Lang => L.Lang;
    public static string T(string key) => L.T(key);
    public static string T(string key, params object[] args) => L.T(key, args);

    /// <summary>Servis çağrısını güvenli çalıştırır: iş kuralı hataları yerelleştirilmiş mesajla gösterilir, beklenmeyen hatalar günlüğe yazılır.</summary>
    public static bool Run(IWin32Window owner, Action action)
    {
        try { action(); return true; }
        catch (Exception ex) { Report(owner, ex); return false; }
    }

    public static T Run<T>(IWin32Window owner, Func<T> func, T fallback = default)
    {
        try { return func(); }
        catch (Exception ex) { Report(owner, ex); return fallback; }
    }

    public static string Message(Exception ex) => ex switch
    {
        ValidationException v when v.Fields.Count > 0 => L.T(v.Key, v.Args) + Environment.NewLine + string.Join(", ", v.Fields.Select(f => L.Has("f." + f) ? L.T("f." + f) : f)),
        MedoraException m when m.Key == "err.state" && m.Args.Length > 0 && m.Args[0] is string state => L.T(m.Key, L.Status(state)),
        MedoraException m => L.Has(m.Key) ? L.T(m.Key, m.Args) : L.T("err.unexpected"),
        SqlException s when s.Number is 2601 or 2627 => L.T("err.duplicate"),
        SqlException s when s.Number is 547 or 515 or 2628 or 8152 => L.T("err.validation"),
        SqlException s when s.Number is -2 or -1 or 2 or 53 or 18456 or 4060 or 10054 or 10060 => L.T("err.db"),
        SqlException s => L.T("err.unexpected") + " (SQL " + s.Number + ")",
        _ => L.T("err.unexpected"),
    };

    public static void Report(IWin32Window owner, Exception ex)
    {
        try { if (ex is not MedoraException) S?.Audit.Error("Desktop", ex, User?.UserId); } catch { /* günlük yazılamadıysa kullanıcı yine bilgilendirilir */ }
        if (ex is ForbiddenException or NotFoundException && User != null)
        {
            // yetki bağlamı değişmiş olabilir (rol değişikliği, pasifleştirme): bağlam yenilenir
            try { var fresh = S.Auth.LoadContext(User.UserId, User.SessionId, "Desktop", Environment.MachineName, null); fresh.Language = User.Language; fresh.Theme = User.Theme; User = fresh; } catch { }
        }
        MessageBox.Show(owner, Message(ex), "MEDORA", MessageBoxButtons.OK, ex is MedoraException ? MessageBoxIcon.Warning : MessageBoxIcon.Error);
    }

    public static bool Confirm(IWin32Window owner, string text) =>
        MessageBox.Show(owner, text, "MEDORA", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    public static string Status(object code) => code is string s ? L.Status(s) : "";
    public static string ChoiceText(string v) => MEDORA.Data.Workspace.CellText.Choice(L.Lang, v);
}
