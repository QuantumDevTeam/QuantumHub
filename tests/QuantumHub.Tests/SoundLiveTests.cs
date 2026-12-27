using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Proto;
using QuantumHub.Plugin.Sound;
using Xunit;

namespace QuantumHub.Tests;

/// <summary>Живая проверка звуковой карты: два звука одновременно и остановка по id.</summary>
[Collection("Real audio plugin")]
public sealed class SoundLiveTests
{
    [Fact]
    public async Task Two_sounds_play_at_once_and_stop_independently()
    {
        await using var hub = await TestHub.StartAsync(0, TestHub.Sound);
        await using var client = await hub.ConnectAsync();

        var first = await PlayAsync(client, 440);
        var second = await PlayAsync(client, 880);

        Assert.True(first.Played);
        Assert.True(second.Played);
        Assert.NotEqual(first.Id, second.Id);

        await client.CallAsync("cap:audio.sound", "sound.stop", HubPayload.Json(new { id = first.Id }));
        await client.CallAsync("cap:audio.sound", "sound.stop", HubPayload.Json(new { id = second.Id }));
    }

    private static async Task<PlaySoundResponse> PlayAsync(IHubBus bus, int frequency)
    {
        // Громкость 0: проверяем микшер и устройство, но ничего не слышно.
        var wave = Convert.ToBase64String(WavAudio.Tone(frequency, 400));
        var answer = await bus.CallAsync("cap:audio.sound", "sound.play", HubPayload.Json(new
        {
            source = new { kind = "data", dataBase64 = wave },
            volume = 0,
        }));
        return answer.AsJson<PlaySoundResponse>()!;
    }
}
