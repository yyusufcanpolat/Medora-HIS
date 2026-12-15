using System.Media;

namespace MEDORA.Desktop.Ui;

internal static class ChatNoticeSound
{
    private static readonly Lazy<SoundPlayer> Player = new(() =>
    {
        var stream = typeof(ChatNoticeSound).Assembly.GetManifestResourceStream("medora.chat.wav")
            ?? throw new InvalidOperationException("Missing chat sound resource.");
        var player = new SoundPlayer(stream);
        player.Load();
        return player;
    });

    public static void Play()
    {
        try { Player.Value.Play(); }
        catch { try { SystemSounds.Asterisk.Play(); } catch { } }
    }
}
