// #<UNRV>
using Android.Views;
using Android.Widget;
using Orientation = Android.Widget.Orientation;

namespace QuantumHub.Mobile.App;

/// <summary>
/// Плитка на экране. Создаётся один раз и потом обновляется на месте: иначе при каждом событии с ПК ползунок вырывался бы из-под пальца, а
/// поле ввода теряло бы текст.
/// </summary>
internal abstract class TileView
{
    private readonly TextView _caption;

    protected TileView(ITileHost host, bool boxed = true)
    {
        Host = host;
        Box = new LinearLayout(host.Context) { Orientation = Orientation.Vertical };
        if (boxed) Box.SetPadding(Dp(16), Dp(14), Dp(16), Dp(16));
        _caption = Look.Text(host.Context, 13, Look.Caption);
        Box.AddView(_caption);
    }

    /// <summary>Что показывает плитка сейчас.</summary>
    protected PanelTile Tile { get; private set; } = new(string.Empty, string.Empty, null, null);
    /// <summary>Экран.</summary>
    protected ITileHost Host { get; }
    /// <summary>Сама плитка.</summary>
    public LinearLayout Box { get; }

    /// <summary>Создаёт плитку нужного вида. Незнакомый вид — обычная кнопка.</summary>
    public static TileView Create(ITileHost host, string kind) => kind switch
    {
        "toggle" => new ToggleTile(host),
        "slider" => new SliderTile(host),
        "progress" => new ProgressTile(host),
        "choice" => new ChoiceTile(host),
        "actions" => new ActionsTile(host),
        "input" => new InputTile(host),
        "image" => new ImageTile(host),
        "media" => new MediaTile(host),
        "header" => new HeaderTile(host),
        _ => new ButtonTile(host),
    };

    /// <summary>Показывает новое состояние.</summary>
    public void Update(PanelTile tile)
    {
        var toneChanged = Box.Background is null || tile.Tone != Tile.Tone;
        Tile = tile;
        _caption.Show(tile.Caption);
        _caption.SetTextColor(tile.Tone == "normal" ? Look.Caption : Look.Detail);
        if (toneChanged && HasBackground) Box.Background = Look.Background(Host.Context, Look.OfTone(tile.Tone), 16);
        Box.Alpha = tile.Enabled ? 1f : 0.5f;
        OnUpdate();
    }

    /// <summary>Экран закрыт: остановить всё, что шло по времени.</summary>
    public virtual void Stop() { }

    /// <summary>Рисовать ли фон плитки.</summary>
    protected virtual bool HasBackground => true;

    /// <summary>Обновляет содержимое вида.</summary>
    protected abstract void OnUpdate();

    /// <summary>Отправляет новое значение, если плитку можно нажать.</summary>
    protected void Press(string? value = null)
    {
        if (Tile.Enabled && Tile.Id.Length > 0) Host.Press(Tile.Id, value);
    }

    /// <summary>Пиксели из единиц dp.</summary>
    protected int Dp(int value) => Look.Dp(Host.Context, value);
}
