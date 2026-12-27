// #<UNRV>
using System.Diagnostics;
using NAudio.Wave;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Proto;
using QuantumHub.Plugin.AudioDevices;
using QuantumHub.Plugin.Sound;
using Xunit;

namespace QuantumHub.Tests;

/// <summary>Весь путь звука до устройства. Само устройство поддельное: звук забирает тест, наружу ничего не выходит.</summary>
public sealed class SoundMixTests
{
    private const int Rate = 48000;

    [Fact]
    public async Task Sounds_can_end_while_others_start()
    {
        FakeDevice? device = null;
        using var output = new PlaybackMixer(source => device = new FakeDevice(source));
        Play(output, WavAudio.Tone(440, 20));
        using var stop = new CancellationTokenSource();
        var render = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested) device!.Pull(480);
        });

        var starts = Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
        {
            for (var i = 0; i < 75; i++) Play(output, WavAudio.Tone(660, 20));
        })));

        await starts.WaitAsync(TimeSpan.FromSeconds(30));
        await stop.CancelAsync();
        await render.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void Loud_sounds_together_stay_below_the_limit()
    {
        FakeDevice? device = null;
        using var output = new PlaybackMixer(source => device = new FakeDevice(source));
        foreach (var frequency in new[] { 440, 550, 660 }) Play(output, WavAudio.Tone(frequency, 500, Rate, 0.8));

        var samples = device!.Pull(Rate / 2);

        Assert.InRange(samples.Max(Math.Abs), 0.7f, 1f);
    }

    [Fact]
    public void A_single_sound_keeps_its_level()
    {
        FakeDevice? device = null;
        using var output = new PlaybackMixer(source => device = new FakeDevice(source));
        Play(output, WavAudio.Tone(1000, 500, Rate, 0.5));

        Assert.Equal(0.5f, device!.Pull(Rate / 2).Max(Math.Abs), 0.01f);
    }

    [Theory]
    [InlineData(44100, true)]
    [InlineData(48000, true)]
    [InlineData(44100, false)]
    public void A_sound_does_not_click_where_it_repeats_or_ends(int sampleRate, bool loop)
    {
        FakeDevice? device = null;
        using var output = new PlaybackMixer(source => device = new FakeDevice(source));
        Play(output, WavAudio.Tone(1000, 300, sampleRate, 0.5), loop);

        var samples = device!.Pull(Rate * 2);

        // Самый большой шаг между соседними выборками чистого тона, с небольшим запасом.
        var steepest = 0.5 * 2 * Math.PI * 1000 / Rate * 1.1;
        for (var i = 2; i < samples.Length; i++)
            Assert.True(Math.Abs(samples[i] - samples[i - 2]) <= steepest, $"a step of {samples[i] - samples[i - 2]} at frame {i / 2}");
        Assert.Equal(loop, samples[^(Rate / 2)..].Any(sample => Math.Abs(sample) > 0.1));
    }

    [Fact]
    public void The_level_returns_after_a_loud_moment()
    {
        FakeDevice? device = null;
        using var output = new PlaybackMixer(source => device = new FakeDevice(source));
        Play(output, WavAudio.Tone(1000, 3000, Rate, 0.5));
        Play(output, WavAudio.Tone(700, 200, Rate, 0.9));

        var samples = device!.Pull(Rate * 5 / 2);

        Assert.InRange(samples.Max(Math.Abs), 0.7f, 1f);
        Assert.Equal(0.5f, samples[^Rate..].Max(Math.Abs), 0.01f);
    }

    [Fact]
    public async Task A_sound_that_fails_while_playing_does_not_stop_the_others()
    {
        FakeDevice? device = null;
        using var output = new PlaybackMixer(source => device = new FakeDevice(source));
        var stream = new BreakableStream(WavAudio.Tone(440, 5000));
        var broken = output.Play(new PlaybackSource("stream", () => stream), new PlaybackSettings("test", 1, false));
        var healthy = Play(output, WavAudio.Tone(660, 5000));

        stream.Broken = true;
        var samples = device!.Pull(Rate * 4);

        await WaitAsync(() => !broken.IsPlaying);
        Assert.True(healthy.IsPlaying);
        Assert.Contains(samples[^4800..], sample => sample != 0);
    }

    [Fact]
    public async Task A_playing_sound_moves_to_the_new_device()
    {
        var devices = new List<FakeDevice>();
        using var output = new PlaybackMixer(source => Open(devices, source));
        Play(output, WavAudio.Tone(440, 5000));

        devices[0].Lose();

        await WaitAsync(() => devices.Count == 2);
        Assert.True(devices[0].Disposed);
        Assert.Contains(devices[1].Pull(4800), sample => sample != 0);
    }

    [Fact]
    public async Task Without_sounds_the_new_device_opens_with_the_next_one()
    {
        var devices = new List<FakeDevice>();
        using var output = new PlaybackMixer(source => Open(devices, source));
        var playback = Play(output, WavAudio.Tone(440, 5000));
        playback.Stop();

        devices[0].Lose();
        await WaitAsync(() => devices[0].Disposed);
        Assert.Single(devices);

        Play(output, WavAudio.Tone(440, 50));
        Assert.Equal(2, devices.Count);
    }

    [Fact]
    public async Task Without_any_device_the_sound_stops_and_the_next_call_reports_it()
    {
        var devices = new List<FakeDevice>();
        using var output = new PlaybackMixer(source =>
            devices.Count == 0 ? Open(devices, source) : throw new InvalidOperationException("no device"));
        var playback = Play(output, WavAudio.Tone(440, 5000));

        devices[0].Lose();

        await WaitAsync(() => !playback.IsPlaying);
        var error = Assert.Throws<HubCallException>(() => Play(output, WavAudio.Tone(440, 50)));
        Assert.Equal(StatusCode.FailedPrecondition, error.Status);
    }

    // #<UNRV>
    [Fact]
    public void Each_owner_has_its_own_volume_and_stops_only_its_own_sounds()
    {
        FakeDevice? device = null;
        using var output = new PlaybackMixer(source => device = new FakeDevice(source));
        output.SetGain("quiet", 0.5);
        var quiet = Play(output, WavAudio.Tone(1000, 5000, Rate, 0.8), owner: "quiet");
        Assert.Equal(0.4f, device!.Pull(Rate / 2).Max(Math.Abs), 0.01f);

        output.SetGain("quiet", 0.25);
        // Ограничитель задерживает звук на 2 мс, и в них ещё прежняя громкость.
        device.Pull(480);
        Assert.Equal(0.2f, device.Pull(Rate / 2).Max(Math.Abs), 0.01f);

        var other = Play(output, WavAudio.Tone(700, 5000, Rate, 0.1), owner: "other");
        output.StopAll("other");
        output.Stop("other", quiet.Id);
        Assert.False(other.IsPlaying);
        Assert.True(quiet.IsPlaying);

        output.Stop("quiet", quiet.Id);
        Assert.False(quiet.IsPlaying);
    }

    private static FakeDevice Open(List<FakeDevice> devices, ISampleProvider source)
    {
        var device = new FakeDevice(source);
        devices.Add(device);
        return device;
    }

    private static IPlayback Play(PlaybackMixer output, byte[] wave, bool loop = false, string owner = "test") =>
        output.Play(new PlaybackSource("wave", () => new MemoryStream(wave)), new PlaybackSettings(owner, 1, loop));

    private static async Task WaitAsync(Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), "Timed out.");
            await Task.Delay(10);
        }
    }

    /// <summary>Файл, который в какой-то момент перестаёт читаться, как на выдернутой флешке.</summary>
    private sealed class BreakableStream(byte[] data) : MemoryStream(data)
    {
        public volatile bool Broken;

        public override int Read(byte[] buffer, int offset, int count) =>
            Broken ? throw new IOException("gone") : base.Read(buffer, offset, count);

        public override int Read(Span<byte> buffer) => Broken ? throw new IOException("gone") : base.Read(buffer);
    }

    /// <summary>Устройство, которое ничего не играет: выборки забирает тест.</summary>
    private sealed class FakeDevice(ISampleProvider source) : IOutputDevice
    {
        public event Action<IOutputDevice>? Lost;

        public bool Disposed { get; private set; }

        /// <summary>Забирает столько кадров, блоками по 10 мс, как настоящее устройство.</summary>
        public float[] Pull(int frames)
        {
            var samples = new float[frames * 2];
            for (var i = 0; i < samples.Length; i += 960) source.Read(samples, i, Math.Min(960, samples.Length - i));
            return samples;
        }

        public void Lose() => Lost?.Invoke(this);

        public void Dispose() => Disposed = true;
    }
}
