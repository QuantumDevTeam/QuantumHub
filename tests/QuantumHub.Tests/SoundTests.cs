using System.Buffers.Binary;
using System.Text;
using NAudio.Wave;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Proto;
using QuantumHub.Core.Plugins;
using QuantumHub.Plugin.Sound;
using Xunit;

namespace QuantumHub.Tests;

/// <summary>Звуковые источники и WAV-сигнал проверяются без звуковой карты.</summary>
public sealed class SoundTests
{
    [Fact]
    public void The_manifest_declares_the_sound_capability()
    {
        var repo = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(repo, "QuantumHub.sln"))) repo = Path.GetDirectoryName(repo)!;

        var manifest = ManifestReader.Parse(File.ReadAllText(
            Path.Combine(repo, "plugins", "QuantumHub.Plugin.Sound", "plugin.jsonc")));

        Assert.Equal("qh.sound", manifest.Id);
        Assert.Equal("audio.sound", manifest.Provides[0].Name);
        Assert.Contains(manifest.Settings, setting => setting.Key == SoundPlugin.VolumeSetting);
    }

    [Fact]
    public async Task The_hub_starts_the_plugin_and_resolves_its_capability()
    {
        await using var hub = await TestHub.StartAsync(0, TestHub.Sound);
        await using var client = await hub.ConnectAsync();

        var list = await client.CallAsync<PluginList>("hub", "hub.plugins.list", new PluginRef());
        var plugin = Assert.Single(list.Plugins, info => info.Manifest.Id == TestHub.Sound);

        Assert.Equal(PluginState.Running, plugin.State);
        Assert.Contains(plugin.Manifest.Provides, capability => capability.Name == SoundPlugin.Capability);

        var resolution = await client.ResolveAsync(new Dependency { Capability = SoundPlugin.Capability, Version = ">=1.0.0" });
        Assert.Equal(DependencyState.Resolved, resolution.State);
        Assert.Equal(TestHub.Sound, resolution.ProviderId);
    }

    [Fact]
    public void A_generated_tone_is_a_whole_pcm_wav()
    {
        var wave = WavAudio.Tone(660, 100);

        Assert.Equal("RIFF", Encoding.ASCII.GetString(wave, 0, 4));
        Assert.Equal("WAVE", Encoding.ASCII.GetString(wave, 8, 4));
        Assert.Equal("fmt ", Encoding.ASCII.GetString(wave, 12, 4));
        Assert.Equal("data", Encoding.ASCII.GetString(wave, 36, 4));
        Assert.Equal(wave.Length - 44, BinaryPrimitives.ReadInt32LittleEndian(wave.AsSpan(40)));
        Assert.Contains(Samples(wave), sample => sample != 0);
    }

    [Fact]
    public void Media_foundation_decodes_the_generated_wav()
    {
        var wave = WavAudio.Tone(440, 100);
        using var stream = new MemoryStream(wave);
        using var reader = new StreamMediaFoundationReader(stream);

        Assert.Equal(44100, reader.WaveFormat.SampleRate);
        Assert.Equal(1, reader.WaveFormat.Channels);

        var buffer = new byte[4096];
        Assert.True(reader.Read(buffer, 0, buffer.Length) > 0);
    }

    [Fact]
    public async Task Data_source_accepts_plain_base64_and_a_data_url()
    {
        var wave = WavAudio.Tone(440, 20);
        var provider = new DataSoundSourceProvider();
        var plain = Convert.ToBase64String(wave);
        var url = "data:audio/wav;base64," + plain;

        foreach (var text in new[] { plain, url })
        {
            var source = await provider.CreateAsync(new SoundSourceSpec("data", DataBase64: text), CancellationToken.None);
            await using var stream = await source.OpenAsync(CancellationToken.None);
            using var memory = new MemoryStream();
            await stream.CopyToAsync(memory, CancellationToken.None);
            Assert.Equal(wave, memory.ToArray());
        }
    }

    [Fact]
    public async Task Data_source_rejects_invalid_base64()
    {
        var provider = new DataSoundSourceProvider();

        var error = await Assert.ThrowsAsync<HubCallException>(async () =>
            await provider.CreateAsync(new SoundSourceSpec("data", DataBase64: "not base64"), CancellationToken.None));

        Assert.Equal(StatusCode.InvalidArgument, error.Status);
    }

    [Fact]
    public async Task File_source_reports_a_missing_file()
    {
        var provider = new FileSoundSourceProvider(Path.GetTempPath());

        var error = await Assert.ThrowsAsync<HubCallException>(async () =>
            await provider.CreateAsync(new SoundSourceSpec("file", Path: $"missing-{Guid.NewGuid():N}.wav"), CancellationToken.None));

        Assert.Equal(StatusCode.NotFound, error.Status);
    }

    [Fact]
    public async Task Registry_rejects_an_unknown_kind()
    {
        var registry = new SoundSourceRegistry().Add(new DataSoundSourceProvider());

        var error = await Assert.ThrowsAsync<HubCallException>(async () =>
            await registry.CreateAsync(new SoundSourceSpec("stream"), CancellationToken.None));

        Assert.Equal(StatusCode.InvalidArgument, error.Status);
    }

    /// <summary>Достаёт выборки из WAV, собранного <see cref="WavAudio.Tone"/>.</summary>
    private static short[] Samples(byte[] wave)
    {
        var count = (wave.Length - 44) / 2;
        var samples = new short[count];
        for (var i = 0; i < count; i++)
            samples[i] = BinaryPrimitives.ReadInt16LittleEndian(wave.AsSpan(44 + i * 2));
        return samples;
    }
}
