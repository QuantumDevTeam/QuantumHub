// #<UNRV>
using Android.Content;
using Android.Widget;

namespace QuantumHub.Mobile.App;

/// <summary>Что плитке нужно от экрана.</summary>
internal interface ITileHost
{
    /// <summary>Контекст для создания элементов.</summary>
    Context Context { get; }

    /// <summary>Отправляет нажатие на ПК.</summary>
    /// <param name="tile">Id плитки.</param>
    /// <param name="value">Новое значение.</param>
    void Press(string tile, string? value = null);

    /// <summary>Загружает картинку с ПК. Пустое имя убирает её.</summary>
    /// <param name="view">Куда.</param>
    /// <param name="name">Имя картинки.</param>
    void LoadImage(ImageView view, string? name);
}
