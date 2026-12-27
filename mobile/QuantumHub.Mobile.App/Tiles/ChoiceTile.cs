// #<UNRV>
using Android.App;
using Android.Content;

namespace QuantumHub.Mobile.App;

/// <summary>Выбор из списка: показывает текущий вариант, по нажатию открывает остальные.</summary>
internal sealed class ChoiceTile(ITileHost host) : ButtonTile(host)
{
    /// <inheritdoc/>
    protected override string? Value => Tile.Enabled ? Tile.Value + "  ▾" : Tile.Value;

    /// <inheritdoc/>
    protected override void OnClick()
    {
        if (Tile is not { Enabled: true, Options: { Count: > 0 } options }) return;
        new AlertDialog.Builder(Host.Context, Android.Resource.Style.ThemeDeviceDefaultDialogAlert)
            .SetTitle(Tile.Caption)!
            .SetSingleChoiceItems(options.Select(option => option.Title).ToArray(), options.FindIndex(option => option.Active), (sender, args) =>
            {
                ((IDialogInterface)sender!).Dismiss();
                Press(options[args.Which].Id);
            })!
            .Show();
    }
}
