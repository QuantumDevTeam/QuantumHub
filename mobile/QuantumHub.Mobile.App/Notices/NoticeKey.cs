// #<UNRV>
namespace QuantumHub.Mobile.App;

/// <summary>Чьё уведомление и какое. Метка для системы, чтобы обновлять и убирать именно его.</summary>
internal readonly record struct NoticeKey(string Owner, string Id)
{
    /// <summary>Метка уведомления.</summary>
    public string Tag => $"{Owner}|{Id}";
}
