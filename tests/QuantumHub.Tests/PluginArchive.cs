// #<UNRV>
using System.IO.Compression;
using QuantumHub.Client;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Proto;

namespace QuantumHub.Tests;

/// <summary>Собирает для тестов плагин из одного манифеста и лишних файлов и ставит его в хаб.</summary>
internal static class PluginArchive
{
    /// <summary>Ставит плагин.</summary>
    /// <param name="hub">Хаб.</param>
    /// <param name="client">Клиент этого хаба.</param>
    /// <param name="manifest">Текст манифеста.</param>
    /// <param name="files">Какие файлы положить рядом: имя и откуда взять.</param>
    public static async Task<PluginInfo> InstallAsync(TestHub hub, HubClient client, string manifest, params (string Name, string Source)[] files)
    {
        var path = Path.Combine(hub.Root, Guid.NewGuid().ToString("N") + ".qhp");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            using (var writer = new StreamWriter(zip.CreateEntry("plugin.jsonc").Open())) writer.Write(manifest);
            foreach (var (name, source) in files) zip.CreateEntryFromFile(source, name);
        }

        return await client.CallAsync<PluginInfo>("hub", "hub.plugins.install", new InstallRequest { Path = path });
    }
}
