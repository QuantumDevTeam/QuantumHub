// #<UNRV>
namespace QuantumHub.Plugin.Icons;

/// <summary>Запрос <c>icons.get</c>.</summary>
/// <param name="Icon">Имя из хранилища или ресурс плагина, как в манифесте.</param>
/// <param name="Plugin">Чей ресурс. Для имён из хранилища не нужен.</param>
/// <param name="Format">"png" или "ico".</param>
/// <param name="Size">Сторона в пикселях, только для png.</param>
public sealed record IconRequest(string Icon, string? Plugin = null, string Format = "png", int Size = IconRequest.MaxSize)
{
    /// <summary>Наибольшая сторона: больше Windows для иконок не использует.</summary>
    public const int MaxSize = 256;
}
