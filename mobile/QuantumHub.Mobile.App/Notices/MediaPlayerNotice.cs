// #<UNRV>
using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Media;
using Android.Media.Session;
using Android.OS;

namespace QuantumHub.Mobile.App;

/// <summary>
/// Плеер в шторке. Android рисует его по медиасессии: полосу времени, обложку и кнопки берёт из неё, а время между обновлениями считает сам.
/// </summary>
internal sealed class MediaPlayerNotice : IDisposable
{
    private readonly MediaSession _session;

    /// <summary>Создаёт сессию.</summary>
    /// <param name="context">Контекст.</param>
    /// <param name="pressed">Кнопка: "play", "pause", "next" или "previous".</param>
    public MediaPlayerNotice(Context context, Action<string> pressed)
    {
        _session = new MediaSession(context, "QuantumHub");
        // Уведомления приходят из сетевого потока, а своей очереди сообщений у него нет.
        _session.SetCallback(new Callback(pressed), new Handler(Looper.MainLooper!));
    }

    /// <summary>Обновляет сессию и вид уведомления.</summary>
    /// <param name="builder">Уведомление с кнопками в порядке: назад, играть или пауза, дальше.</param>
    /// <param name="notice">Содержимое.</param>
    /// <param name="media">Время и состояние.</param>
    /// <param name="cover">Обложка.</param>
    public void Apply(Notification.Builder builder, PhoneNotice notice, PhoneNoticeMedia media, Bitmap? cover)
    {
        var metadata = new MediaMetadata.Builder()
            .PutString(MediaMetadata.MetadataKeyTitle, notice.Title)!
            .PutString(MediaMetadata.MetadataKeyArtist, notice.Text)!
            .PutLong(MediaMetadata.MetadataKeyDuration, media.DurationSec > 0 ? (long)(media.DurationSec * 1000) : -1)!;
        if (cover is not null) metadata.PutBitmap(MediaMetadata.MetadataKeyAlbumArt, cover);
        _session.SetMetadata(metadata.Build());

        _session.SetPlaybackState(new PlaybackState.Builder()
            .SetActions(PlaybackState.ActionPlay | PlaybackState.ActionPause | PlaybackState.ActionPlayPause | PlaybackState.ActionSkipToNext | PlaybackState.ActionSkipToPrevious)!
            .SetState(media.Playing ? PlaybackStateCode.Playing : PlaybackStateCode.Paused, (long)(media.PositionSec * 1000), media.Playing ? 1 : 0)!
            .Build());
        _session.Active = true;
        builder.SetStyle(new Notification.MediaStyle().SetMediaSession(_session.SessionToken)!.SetShowActionsInCompactView(0, 1, 2));
    }

    /// <summary>Закрывает сессию.</summary>
    public void Dispose()
    {
        _session.Active = false;
        _session.Release();
        _session.Dispose();
    }

    private sealed class Callback(Action<string> pressed) : MediaSession.Callback
    {
        public override void OnPlay() => pressed("play");
        public override void OnPause() => pressed("pause");
        public override void OnSkipToNext() => pressed("next");
        public override void OnSkipToPrevious() => pressed("previous");
    }
}
