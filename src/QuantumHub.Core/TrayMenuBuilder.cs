// #<UNRV>
using System.Text.Json;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Proto;
using QuantumHub.Contracts.Ui;
using QuantumHub.ProtoMemProtocol;

namespace QuantumHub.Core;

/// <summary>Собирает меню трея из манифестов работающих плагинов.</summary>
/// <param name="hub">Хаб.</param>
public sealed class TrayMenuBuilder(Hub hub)
{
    /// <summary>Тип пункта: галочка, привязанная к настройке.</summary>
    public const string Toggle = "toggle";
    /// <summary>Тип пункта: кнопка.</summary>
    public const string Button = "button";
    /// <summary>Тип пункта: строки отдаёт сам плагин.</summary>
    public const string List = "list";

    private const string ConfigPrefix = "config:";

    /// <summary>Меню открывают мышью, поэтому молчащий плагин не должен его задерживать.</summary>
    private static readonly TimeSpan ListTimeout = TimeSpan.FromMilliseconds(400);

    /// <summary>Строка из ответа плагина.</summary>
    private sealed record PluginEntry(string? Id, string? Title, bool? Checked);

    /// <summary>Ключ настройки, к которой привязана галочка. Пусто, если привязки нет.</summary>
    /// <param name="item">Пункт манифеста.</param>
    public static string SettingKey(TrayItem item) =>
        item.Bind.StartsWith(ConfigPrefix, StringComparison.Ordinal) ? item.Bind[ConfigPrefix.Length..] : string.Empty;

    /// <summary>Собирает меню. Плагины опрашиваются одновременно.</summary>
    /// <param name="token">Отмена.</param>
    public async Task<TrayMenu> BuildAsync(CancellationToken token)
    {
        var items = hub.Plugins.List().Plugins
            .Where(plugin => plugin.State == PluginState.Running)
            .SelectMany(plugin => plugin.Manifest.Tray.Select(item => BuildAsync(plugin.Manifest, item, token)));
        var menu = new TrayMenu();
        menu.Items.AddRange((await Task.WhenAll(items)).OfType<TrayMenuItem>());
        return menu;
    }

    private async Task<TrayMenuItem?> BuildAsync(PluginManifest manifest, TrayItem item, CancellationToken token)
    {
        var result = new TrayMenuItem { PluginId = manifest.Id, PluginName = manifest.Name, ItemId = item.Id, Title = item.Title };
        switch (item.Type)
        {
            case Toggle:
                var isOn = hub.Config.Get(manifest.Id, SettingKey(item))?.GetValueKind() == JsonValueKind.True;
                result.Entries.Add(new TrayEntry { Id = item.Id, Title = item.Title, Checkable = true, Checked = isOn });
                return result;
            case Button:
                result.Entries.Add(new TrayEntry { Id = item.Id, Title = item.Title });
                return result;
            case List:
                result.Entries.AddRange(await AskPluginAsync(manifest.Id, token));
                return result;
            default:
                return null;
        }
    }

    /// <summary>Спрашивает строки у плагина. Если он не ответил, меню открывается без них.</summary>
    private async Task<IEnumerable<TrayEntry>> AskPluginAsync(string pluginId, CancellationToken token)
    {
        try
        {
            var request = Envelopes.Request(Envelopes.HubTarget, pluginId, TrayMethods.Items, default);
            var answer = (await hub.Router.RequestAsync(request, token).WaitAsync(ListTimeout, token)).Unwrap();
            var entries = answer.IsEmpty ? null : answer.AsJson<List<PluginEntry>>();
            return (entries ?? [])
                .Where(entry => !string.IsNullOrEmpty(entry.Id) && !string.IsNullOrEmpty(entry.Title))
                .Select(entry => new TrayEntry { Id = entry.Id, Title = entry.Title, Checkable = entry.Checked is not null, Checked = entry.Checked == true });
        }
        catch (Exception ex) when (ex is HubCallException or TimeoutException or JsonException)
        {
            hub.Log.Warning(Loc.T($"{pluginId} не отдал пункты трея: {ex.Message}", $"{pluginId} did not return its tray items: {ex.Message}"));
            return [];
        }
    }
}
