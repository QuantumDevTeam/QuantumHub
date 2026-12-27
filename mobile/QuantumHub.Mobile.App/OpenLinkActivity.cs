// #<UNRV>
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Widget;
using QuantumHub.Mobile.Protocol;
using QuantumHub.Mobile.Protocol.Proto;

namespace QuantumHub.Mobile.App;

/// <summary>
/// Ловит ссылки quantumhub:// на телефоне и отдаёт их ПК. Своего экрана нет: пользователь остаётся там, где нажал, и видит короткий ответ.
/// </summary>
[Activity(Exported = true, Theme = "@android:style/Theme.Translucent.NoTitleBar", NoHistory = true, ExcludeFromRecents = true, TaskAffinity = "",
    LaunchMode = LaunchMode.SingleInstance)]
[IntentFilter([Intent.ActionView], Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable], DataScheme = "quantumhub")]
public sealed class OpenLinkActivity : Activity
{
    /// <summary>Сколько ждать связь, если службу пришлось запустить.</summary>
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(8);

    /// <inheritdoc/>
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Send(Intent?.DataString);
        Finish();
    }

    /// <inheritdoc/>
    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        Send(intent?.DataString);
        Finish();
    }

    private void Send(string? url)
    {
        if (string.IsNullOrEmpty(url)) return;
        var app = ApplicationContext!;
        if (AppStore.Hub(this) is not { } hub)
        {
            Show(app, Text.T("Сначала подключи телефон к ПК", "Connect the phone to a PC first"));
            return;
        }

        // Пока этот экран есть, Android разрешает запустить службу.
        LinkService.CreateChannels(this);
        LinkService.Start(this);
        LinkService.Current?.Check();
        _ = Task.Run(async () => Show(app, await OpenAsync(url, hub.HubName)));
    }

    /// <returns>Что ответить пользователю.</returns>
    private static async Task<string> OpenAsync(string url, string pc)
    {
        try
        {
            if (await LinkService.WaitConnectedAsync(ConnectTimeout) is not { } service) return Text.T("Нет связи с ПК", "No link to the PC");
            await service.CallHubAsync("links.open", new { url });
            return Text.T($"Отправлено на {pc}", $"Sent to {pc}");
        }
        catch (LinkException ex)
        {
            return ex.Status == LinkStatus.LinkNotFound ? Text.T("Обнови QuantumHub на ПК", "Update QuantumHub on the PC") : ex.Message;
        }
    }

    private static void Show(Context context, string text) =>
        new Handler(Looper.MainLooper!).Post(() => Toast.MakeText(context, text, ToastLength.Short)!.Show());
}
