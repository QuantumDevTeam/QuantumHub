// #<UNRV>
using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;

namespace QuantumHub.Mobile.App;

/// <summary>Рисует <see cref="PanelWidget"/>. Виджет живёт в чужом процессе, поэтому собирается из готовых разметок.</summary>
internal static class PanelWidgetView
{
    /// <summary>Высота строки с плитками вместе с отступом, dp. Та же, что в разметке widget_row.</summary>
    private const int RowDp = 62;
    /// <summary>Высота заголовка и полей, dp.</summary>
    private const int HeaderDp = 50;
    /// <summary>Только поля: в самом низком виджете заголовок уступает место плиткам.</summary>
    private const int PaddingDp = 14;
    private const int MaxRows = 6;

    /// <summary>Рисует виджет.</summary>
    /// <param name="context">Контекст приложения.</param>
    /// <param name="widget">Номер виджета.</param>
    /// <param name="model">Пульт или <see langword="null"/>, если его ещё не прислали.</param>
    /// <param name="images">Загруженная картинка по имени.</param>
    public static void Render(Context context, int widget, PanelModel? model, Func<string, Bitmap?>? images)
    {
        var manager = AppWidgetManager.GetInstance(context)!;
        var panel = AppStore.Widget(context, widget);
        var views = new RemoteViews(context.PackageName, Resource.Layout.widget_panel);
        views.RemoveAllViews(Resource.Id.panel_tiles);
        views.SetOnClickPendingIntent(Resource.Id.panel_root, panel is null ? Choose(context, widget) : Open(context, widget, panel));

        var height = manager.GetAppWidgetOptions(widget)?.GetInt(AppWidgetManager.OptionAppwidgetMaxHeight) ?? 0;
        // Лаунчер мог не сказать размер: тогда это обычный, на две строки.
        if (height <= 0) height = HeaderDp + 2 * RowDp;
        var header = height >= HeaderDp + RowDp || model is null || !LinkService.Connected;
        views.SetViewVisibility(Resource.Id.panel_header, header ? ViewStates.Visible : ViewStates.Gone);
        views.SetTextViewText(Resource.Id.panel_title, panel?.Title ?? "QuantumHub");
        views.SetTextViewText(Resource.Id.panel_state, State(panel, model));
        SetImage(views, Resource.Id.panel_icon, panel?.Icon, images);

        if (panel is not null && model is not null)
        {
            var rows = Math.Clamp((height - (header ? HeaderDp : PaddingDp)) / RowDp, 1, MaxRows);
            foreach (var row in WidgetCells.Rows(WidgetCells.From(model.Tiles), rows))
            {
                var line = new RemoteViews(context.PackageName, Resource.Layout.widget_row);
                foreach (var cell in row) line.AddView(Resource.Id.row_root, Tile(context, widget, panel, cell, images));
                views.AddView(Resource.Id.panel_tiles, line);
            }
        }

        manager.UpdateAppWidget(widget, views);
    }

    private static string State(WidgetPanel? panel, PanelModel? model) =>
        panel is null ? Text.T("Нажми, чтобы выбрать пульт", "Tap to choose a remote")
        : !LinkService.Connected ? Text.T("Нет связи с ПК", "No link to the PC")
        : model is null ? Text.T("Загружаю…", "Loading…") : string.Empty;

    private static RemoteViews Tile(Context context, int widget, WidgetPanel panel, WidgetCell cell, Func<string, Bitmap?>? images)
    {
        var tile = new RemoteViews(context.PackageName, Resource.Layout.widget_tile);
        tile.SetInt(Resource.Id.tile_root, "setBackgroundResource", cell.Tone switch
        {
            "accent" => Resource.Drawable.widget_tile_accent,
            "danger" => Resource.Drawable.widget_tile_danger,
            _ => Resource.Drawable.widget_tile,
        });
        SetText(tile, Resource.Id.tile_caption, cell.Caption);
        SetText(tile, Resource.Id.tile_value, cell.Value);
        SetImage(tile, Resource.Id.tile_image, cell.Image, images);
        tile.SetOnClickPendingIntent(Resource.Id.tile_root, cell.CanPress ? Press(context, panel, cell.Tile, cell.Press) : Open(context, widget, panel));

        foreach (var button in cell.Buttons)
        {
            var glyph = Look.Glyph(button.Icon);
            var view = new RemoteViews(context.PackageName, glyph != 0 ? Resource.Layout.widget_button_icon : Resource.Layout.widget_button_text);
            if (glyph != 0)
            {
                view.SetImageViewResource(Resource.Id.button_root, glyph);
                view.SetContentDescription(Resource.Id.button_root, button.Title);
            }
            else
            {
                view.SetTextViewText(Resource.Id.button_root, button.Title);
                if (button.Active) view.SetInt(Resource.Id.button_root, "setBackgroundResource", Resource.Drawable.widget_tile_accent);
            }

            view.SetOnClickPendingIntent(Resource.Id.button_root, Press(context, panel, cell.Tile, button.Value));
            tile.AddView(Resource.Id.tile_buttons, view);
        }

        return tile;
    }

    private static void SetText(RemoteViews views, int id, string? text)
    {
        views.SetTextViewText(id, text);
        views.SetViewVisibility(id, string.IsNullOrEmpty(text) ? ViewStates.Gone : ViewStates.Visible);
    }

    private static void SetImage(RemoteViews views, int id, string? name, Func<string, Bitmap?>? images)
    {
        var bitmap = string.IsNullOrEmpty(name) ? null : images?.Invoke(name);
        if (bitmap is not null) views.SetImageViewBitmap(id, bitmap);
        views.SetViewVisibility(id, bitmap is null ? ViewStates.Gone : ViewStates.Visible);
    }

    // Данные намерения различают кнопки: без них все получили бы одно и то же.
    private static Android.Net.Uri Address(params string?[] parts) =>
        Android.Net.Uri.Parse("widget:" + string.Join('/', parts.Select(part => Uri.EscapeDataString(part ?? string.Empty))))!;

    private static PendingIntent? Press(Context context, WidgetPanel panel, string tile, string? value)
    {
        var intent = new Intent(context, typeof(LinkService)).SetAction(PanelWidgets.PressAction).SetData(Address("press", panel.Owner, panel.Id, tile, value))
            .PutExtra(PanelWidgets.OwnerExtra, panel.Owner).PutExtra(PanelWidgets.IdExtra, panel.Id)
            .PutExtra(PanelWidgets.TileExtra, tile).PutExtra(PanelWidgets.ValueExtra, value);
        const PendingIntentFlags flags = PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent;
        // Остановленную службу из фона можно поднять только так. Работающую — нельзя: она заново показала бы смахнутое уведомление о связи.
        return LinkService.Current is null ? PendingIntent.GetForegroundService(context, 0, intent, flags) : PendingIntent.GetService(context, 0, intent, flags);
    }

    private static PendingIntent? Open(Context context, int widget, WidgetPanel panel) => PendingIntent.GetActivity(context, 0,
        new Intent(context, typeof(PanelActivity)).SetData(Address("open", widget.ToString(), panel.Owner, panel.Id))
            .AddFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop)
            .PutExtra(PanelActivity.OwnerExtra, panel.Owner).PutExtra(PanelActivity.IdExtra, panel.Id).PutExtra(PanelActivity.TitleExtra, panel.Title),
        PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);

    private static PendingIntent? Choose(Context context, int widget) => PendingIntent.GetActivity(context, 0,
        new Intent(context, typeof(WidgetSetupActivity)).SetData(Address("choose", widget.ToString())).AddFlags(ActivityFlags.NewTask)
            .PutExtra(AppWidgetManager.ExtraAppwidgetId, widget),
        PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
}
