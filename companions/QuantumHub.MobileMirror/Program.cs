using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QuantumHub.Client;
using QuantumHub.Contracts.Bus;
using QuantumHub.ProtoMemProtocol;

namespace QuantumHub.MobileMirror;

/// <summary>
/// Что показать: поток кадров телефона. Общий формат для всех плагинов-аппов qh.mobile, которые хотят окно: экран,
/// камера и всё, что появится потом.
/// </summary>
/// <param name="Owner">Id плагина: ему уйдёт view.close, когда окно закроют.</param>
/// <param name="Key">Ключ показа у этого плагина.</param>
/// <param name="Title">Заголовок окна.</param>
/// <param name="Topic">Топик кадров.</param>
/// <param name="Width">Ширина кадра.</param>
/// <param name="Height">Высота кадра.</param>
/// <param name="Rotation">На сколько градусов повернуть кадр по часовой.</param>
/// <param name="Mirror">Отразить по горизонтали, как зеркало: для фронтальной камеры.</param>
public sealed record MobileView(string Owner, string Key, string Title, string Topic, int Width, int Height, int Rotation = 0, bool Mirror = false);

/// <summary>Показ закончился.</summary>
/// <param name="Owner">Id плагина.</param>
/// <param name="Key">Ключ показа.</param>
public sealed record MobileViewClosed(string Owner, string Key);

/// <summary>
/// Внешняя часть аппов qh.mobile: по окну на каждый показ. Закрыл окно — показ остановился. Последнее окно закрыто
/// или хаб пропал — приложение выходит, плагин запустит его снова.
/// </summary>
internal static class Program
{
    /// <summary>Плагин объявил показ.</summary>
    public const string OpenedTopic = "mobile.view.opened";
    /// <summary>Плагин закончил показ.</summary>
    public const string ClosedTopic = "mobile.view.closed";
    /// <summary>Окно запустилось: плагины в ответ объявляют свои показы заново.</summary>
    public const string ReadyTopic = "mobile.view.ready";

    private static readonly Dictionary<(string, string), ViewWindow> Windows = [];

    [STAThread]
    private static int Main(string[] args)
    {
        var index = Array.IndexOf(args, "--instance");
        var instance = index >= 0 && index + 1 < args.Length ? args[index + 1] : HubEndpoint.DefaultInstance;

        // Exe один на все аппы: каждый кладёт свою копию, а работает первая запущенная.
        using var single = new Mutex(true, $@"Local\QuantumHub.MobileMirror.{instance}", out var isFirst);
        if (!isFirst) return 1;

        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        application.DispatcherUnhandledException += (_, e) =>
        {
            Log(e.Exception.ToString());
            e.Handled = true;
        };
        application.Startup += async (_, _) => await ConnectAsync(instance, application.Dispatcher);
        application.Run();
        return 0;
    }

    private static async Task ConnectAsync(string instance, Dispatcher dispatcher)
    {
        try
        {
            var client = await HubClient.ConnectAsync(new HubClientOptions
            {
                ClientId = "qh.mobile.viewer",
                DisplayName = "Mobile viewer",
                Endpoint = new HubEndpoint(instance),
            });
            client.Disconnected += () => dispatcher.BeginInvoke(() => Application.Current.Shutdown());

            await client.SubscribeAsync(OpenedTopic, e =>
            {
                if (e.Payload.AsJson<MobileView>() is { } view) dispatcher.BeginInvoke(() => Open(client, view));
            });
            await client.SubscribeAsync(ClosedTopic, e =>
            {
                if (e.Payload.AsJson<MobileViewClosed>() is { } closed) dispatcher.BeginInvoke(() => Close(closed.Owner, closed.Key));
            });
            await client.PublishAsync(ReadyTopic);

            // Кто хотел окно, ответит сразу. Если никто, запустили зря.
            await Task.Delay(3000);
            if (Windows.Count == 0) Application.Current.Shutdown();
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or HubCallException or HubRejectedException or JsonException)
        {
            Log(ex.ToString());
            Application.Current.Shutdown();
        }
    }

    private static void Open(HubClient client, MobileView view)
    {
        var id = (view.Owner, view.Key);
        if (Windows.TryGetValue(id, out var existing))
        {
            if (existing.View.Topic == view.Topic) return;
            existing.CloseQuietly();
        }

        var window = new ViewWindow(client, view);
        Windows[id] = window;
        window.Closed += (_, _) =>
        {
            if (Windows.GetValueOrDefault(id) == window) Windows.Remove(id);
            if (!window.ClosedByHub) _ = CloseOnHubAsync(client, view);
            if (Windows.Count == 0) Application.Current.Shutdown();
        };
        window.Show();
    }

    private static void Close(string owner, string key)
    {
        if (Windows.Remove((owner, key), out var window)) window.CloseQuietly();
        if (Windows.Count == 0) Application.Current.Shutdown();
    }

    private static async Task CloseOnHubAsync(HubClient client, MobileView view)
    {
        try
        {
            await client.CallAsync(view.Owner, "view.close", HubPayload.Json(new { key = view.Key }));
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or HubCallException)
        {
        }
    }

    /// <summary>Журнал: окна для ошибок нет.</summary>
    internal static void Log(string message)
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "QuantumHub", "logs", "mobile-viewer.log");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>Окно с одним потоком.</summary>
internal sealed class ViewWindow : Window
{
    private readonly HubClient _client;
    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private IDisposable? _subscription;
    private byte[]? _latest;
    private int _scheduled;
    private int _frames;
    private DateTime _fpsSince = DateTime.UtcNow;

    public ViewWindow(HubClient client, MobileView view)
    {
        _client = client;
        View = view;
        Title = view.Title;
        Background = Brushes.Black;
        Content = _image;
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);

        var rotation = ((view.Rotation % 360) + 360) % 360;
        var transform = new TransformGroup();
        if (view.Mirror) transform.Children.Add(new ScaleTransform(-1, 1));
        if (rotation != 0) transform.Children.Add(new RotateTransform(rotation));
        _image.LayoutTransform = transform;

        // Окно в пропорциях кадра после поворота, не больше 85% рабочей области.
        var (w, h) = rotation is 90 or 270 ? (view.Height, view.Width) : (view.Width, view.Height);
        var area = SystemParameters.WorkArea;
        var scale = Math.Min(Math.Min(area.Width * 0.85 / Math.Max(w, 1), area.Height * 0.85 / Math.Max(h, 1)), 1.5);
        Width = Math.Max(240, w * scale);
        Height = Math.Max(240, h * scale);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        Loaded += async (_, _) => _subscription = await _client.SubscribeAsync(view.Topic, e => OnFrame(e.Payload));
        Closed += (_, _) => _subscription?.Dispose();
    }

    public MobileView View { get; }

    /// <summary>Окно закрыл хаб, а не пользователь: просить плагин остановить показ не нужно.</summary>
    public bool ClosedByHub { get; private set; }

    public void CloseQuietly()
    {
        ClosedByHub = true;
        Close();
    }

    /// <summary>
    /// Кадр приходит не на потоке окна. Хранится только последний: если окно не успевает рисовать, промежуточные
    /// пропадают, и картинка не отстаёт от телефона.
    /// </summary>
    private void OnFrame(HubPayload payload)
    {
        if (payload.IsEmpty) return;
        Volatile.Write(ref _latest, payload.Data.ToArray());
        if (Interlocked.Exchange(ref _scheduled, 1) == 0) Dispatcher.BeginInvoke(DispatcherPriority.Render, Draw);
    }

    private void Draw()
    {
        Interlocked.Exchange(ref _scheduled, 0);
        var data = Interlocked.Exchange(ref _latest, null);
        if (data is null) return;
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = new MemoryStream(data);
            bitmap.EndInit();
            bitmap.Freeze();
            _image.Source = bitmap;

            _frames++;
            var elapsed = DateTime.UtcNow - _fpsSince;
            if (elapsed.TotalSeconds >= 1)
            {
                Title = $"{View.Title} · {bitmap.PixelWidth}×{bitmap.PixelHeight} · {_frames / elapsed.TotalSeconds:0} fps";
                _frames = 0;
                _fpsSince = DateTime.UtcNow;
            }
        }
        catch (Exception ex) when (ex is NotSupportedException or IOException or FileFormatException)
        {
            // Битый кадр: следующий заменит.
        }
    }
}
