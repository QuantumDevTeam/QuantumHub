using Android.Content;
using Android.Content.PM;
using Android.Media;
using Android.Media.Projection;
using Android.Util;
using QuantumHub.Mobile.Protocol;

namespace QuantumHub.Mobile.App;

/// <summary>
/// Звук приложений вместе с показом экрана: Android 10+ отдаёт его через ту же проекцию, второго системного запроса нет.
/// Нужно только разрешение на микрофон — так Android называет любую запись звука. Кусок по 20 мс сырого PCM уходит в
/// поток срочно, мимо очереди видео: пропуски в звуке слышны сразу, а весит он мало (192 КБ/с).
/// </summary>
internal sealed class PlaybackAudio
{
    /// <summary>Формат для contentType.</summary>
    public const string Format = "audio/pcm;rate=48000;channels=2;bits=16";

    private const int Rate = 48000;
    private const int ChunkBytes = Rate / 50 * 4;

    private readonly AudioRecord _record;
    private readonly LinkConnection _link;
    private readonly uint _stream;
    private readonly Thread _thread;
    private volatile bool _stopping;

    private PlaybackAudio(AudioRecord record, LinkConnection link, uint stream)
    {
        _record = record;
        _link = link;
        _stream = stream;
        _thread = new Thread(Pump) { IsBackground = true, Name = "qh-audio" };
    }

    /// <summary>Номер звукового потока для потока экрана: отдельная сотня тысяч, чтобы номера не пересекались.</summary>
    public static uint StreamFor(uint screenStream) => screenStream + 100_000;

    /// <summary>Запускает захват, если Android и разрешения позволяют. Иначе — <see langword="null"/>, и экран идёт без звука.</summary>
    public static PlaybackAudio? TryStart(Context context, MediaProjection projection, LinkConnection link, uint stream)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(29)) return null;
        if (context.CheckSelfPermission(Android.Manifest.Permission.RecordAudio) != Permission.Granted) return null;

        try
        {
            var capture = new AudioPlaybackCaptureConfiguration.Builder(projection)
                .AddMatchingUsage(AudioUsageKind.Media)
                .AddMatchingUsage(AudioUsageKind.Game)
                .AddMatchingUsage(AudioUsageKind.Unknown)
                .Build();
            var format = new AudioFormat.Builder()
                .SetEncoding(Encoding.Pcm16bit)!
                .SetSampleRate(Rate)!
                .SetChannelMask((ChannelOut)(int)ChannelIn.Stereo)! // Биндинг знает только ChannelOut; CHANNEL_IN_STEREO == 12.
                .Build()!;
            var minimum = AudioRecord.GetMinBufferSize(Rate, ChannelIn.Stereo, Encoding.Pcm16bit);
            var record = new AudioRecord.Builder()
                .SetAudioFormat(format)
                .SetBufferSizeInBytes(Math.Max(minimum, ChunkBytes * 4))
                .SetAudioPlaybackCaptureConfig(capture)
                .Build();
            record.StartRecording();

            var audio = new PlaybackAudio(record, link, stream);
            audio._thread.Start();
            return audio;
        }
        catch (Java.Lang.Exception ex)
        {
            Log.Warn("QuantumHub", $"No playback audio: {ex.Message}");
            return null;
        }
    }

    public void Stop()
    {
        _stopping = true;
        try { _record.Stop(); }
        catch (Java.Lang.Exception) { }
        _thread.Join(500);
        _record.Release();
        try { _link.TrySendStream(_stream, LinkPayload.Empty, end: true); }
        catch (LinkException) { }
    }

    private void Pump()
    {
        var buffer = new byte[ChunkBytes];
        try
        {
            while (!_stopping)
            {
                var read = _record.Read(buffer, 0, buffer.Length);
                if (read <= 0)
                {
                    if (_stopping) break;
                    Thread.Sleep(5);
                    continue;
                }
                _link.TrySendStream(_stream, new LinkPayload(Format, buffer.AsSpan(0, read).ToArray()), urgent: true);
            }
        }
        catch (LinkException)
        {
            // Связь пропала: экран остановится вместе с ней.
        }
        catch (Java.Lang.Exception ex)
        {
            Log.Warn("QuantumHub", $"Playback audio stopped: {ex.Message}");
        }
    }
}
