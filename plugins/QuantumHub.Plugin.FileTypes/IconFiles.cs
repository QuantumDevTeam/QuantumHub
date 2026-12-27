// #<UNRV>
using System.Security.Cryptography;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Proto;

namespace QuantumHub.Plugin.FileTypes;

/// <summary>Файлы .ico для проводника. Ему нужен путь на диске, поэтому иконки из хранилища складываются сюда.</summary>
/// <param name="folder">Где хранить.</param>
/// <param name="bus">Связь с хабом.</param>
internal sealed class IconFiles(string folder, IHubBus bus)
{
    private readonly HashSet<string> _used = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Готовит файл иконки.</summary>
    /// <param name="icon">Имя из хранилища или ресурс плагина.</param>
    /// <param name="plugin">Чей ресурс.</param>
    /// <param name="token">Отмена.</param>
    /// <returns>Путь или null, если хранилище выключено или иконки нет.</returns>
    public async Task<string?> GetAsync(string icon, string plugin, CancellationToken token)
    {
        if (icon.Length == 0) return null;
        byte[] data;
        try
        {
            var answer = await bus.CallAsync("cap:ui.icons", "icons.get", HubPayload.Json(new { icon, plugin, format = "ico" }), token: token);
            data = answer.AsProto<AssetResponse>().Data.ToByteArray();
        }
        catch (HubCallException)
        {
            return null;
        }

        // Имя по содержимому: проводник помнит иконку по пути, и у новой путь должен быть другой.
        var path = Path.Combine(folder, Convert.ToHexString(SHA256.HashData(data))[..16] + ".ico");
        _used.Add(path);
        if (File.Exists(path)) return path;
        Directory.CreateDirectory(folder);
        await File.WriteAllBytesAsync(path, data, token);
        return path;
    }

    /// <summary>Удаляет файлы, которые с прошлой уборки никто не спрашивал.</summary>
    public void Clean()
    {
        if (Directory.Exists(folder))
        {
            foreach (var file in Directory.EnumerateFiles(folder, "*.ico").Where(file => !_used.Contains(file)).ToList()) File.Delete(file);
        }

        _used.Clear();
    }
}
