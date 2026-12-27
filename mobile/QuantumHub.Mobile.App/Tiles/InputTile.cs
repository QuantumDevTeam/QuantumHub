// #<UNRV>
using Android.Graphics;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using Orientation = Android.Widget.Orientation;

namespace QuantumHub.Mobile.App;

/// <summary>Поле ввода с кнопкой «Отправить». Недописанный текст не трогает, что бы ни пришло с ПК.</summary>
internal sealed class InputTile : TileView
{
    private readonly EditText _text;
    private readonly Button _send;
    private string _shown = string.Empty;

    public InputTile(ITileHost host) : base(host)
    {
        var row = new LinearLayout(host.Context) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        _text = new EditText(host.Context) { TextSize = 16, ImeOptions = ImeAction.Send, InputType = Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextFlagCapSentences };
        _text.SetTextColor(Color.White);
        _text.SetHintTextColor(Look.Caption);
        _text.Background = Look.Background(host.Context, Look.Control, 12);
        _text.SetPadding(Dp(12), Dp(10), Dp(12), Dp(10));
        _text.EditorAction += (_, e) =>
        {
            e.Handled = e.ActionId == ImeAction.Send;
            if (e.Handled) Send();
        };
        row.AddView(_text, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
        _send = new Button(host.Context) { Text = "➤", TextSize = 18, StateListAnimator = null, ContentDescription = App.Text.T("Отправить", "Send") };
        _send.SetTextColor(Color.White);
        _send.Background = Look.Background(host.Context, Look.Accent, 12);
        _send.Click += (_, _) => Send();
        row.AddView(_send, new LinearLayout.LayoutParams(Dp(56), Dp(46)) { LeftMargin = Dp(8) });
        Box.AddView(row, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = Dp(8) });
    }

    /// <inheritdoc/>
    protected override void OnUpdate()
    {
        _text.Hint = Tile.Hint;
        _text.Enabled = _send.Enabled = Tile.Enabled;
        // Меняем текст, только если пользователь его не правил.
        var value = Tile.Value ?? string.Empty;
        if (_text.Text == _shown && value != _shown) _text.Text = value;
        if (_text.Text == value) _shown = value;
    }

    private void Send()
    {
        if (_text.Text?.Trim() is not { Length: > 0 } text) return;
        Press(text);
        // Поле без своего значения — это чат: отправил, и оно снова пустое.
        if (string.IsNullOrEmpty(Tile.Value)) _text.Text = _shown = string.Empty;
        else _shown = text;
    }
}
