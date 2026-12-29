// #<UNRV>
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace QuantumHub.MarkdownViewer;

/// <summary>Одно окно на все документы: следующий запуск отдаёт свой файл первому и сразу закрывается.</summary>
internal sealed class SingleInstance : IDisposable
{
    private const byte Accepted = 1;
    private const int ConnectMilliseconds = 250;
    private static readonly TimeSpan GiveUp = TimeSpan.FromSeconds(6);

    private readonly string _name;
    private readonly Mutex _mutex;
    private readonly CancellationTokenSource _stop = new();

    /// <summary>Создаёт связь между запусками.</summary>
    /// <param name="data">Папка данных: у каждой своё окно.</param>
    public SingleInstance(string data)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(data.ToUpperInvariant())))[..16];
        _name = $"QuantumHub.MarkdownViewer.{Process.GetCurrentProcess().SessionId}.{hash}";
        _mutex = new Mutex(false, @"Local\" + _name);
    }

    /// <summary>Отдаёт файл уже открытому окну.</summary>
    /// <param name="file">Полный путь или <see langword="null"/>, если надо только показать окно.</param>
    /// <returns><see langword="false"/>, если окна нет и открывать его надо самим.</returns>
    public bool HandOver(string? file)
    {
        // Окно может как раз открываться или закрываться, поэтому пробуем, пока не получится одно из двух.
        for (var waited = Stopwatch.StartNew(); waited.Elapsed < GiveUp;)
        {
            if (Own()) return false;
            if (Send(file)) return true;
        }

        return false; // то окно зависло: лучше открыть ещё одно, чем не открыть ничего
    }

    /// <summary>Принимает файлы от следующих запусков.</summary>
    /// <param name="open">Получает путь или <see langword="null"/>. Вызывается из чужого потока.</param>
    public void Listen(Action<string?> open) => _ = Task.Run(async () =>
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(_name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(_stop.Token);
                using var reader = new BinaryReader(pipe, Encoding.UTF8, true);
                var file = reader.ReadString();
                open(file.Length > 0 ? file : null);
                pipe.WriteByte(Accepted);
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or FormatException)
            {
                // Тот запуск пропал на полуслове. Следующий подключится заново.
                if (!_stop.IsCancellationRequested) await Task.Delay(50);
            }
        }
    });

    /// <inheritdoc/>
    public void Dispose()
    {
        _stop.Cancel();
        _mutex.Dispose();
    }

    private bool Own()
    {
        try
        {
            return _mutex.WaitOne(0);
        }
        catch (AbandonedMutexException)
        {
            return true; // прежнее окно упало
        }
    }

    private bool Send(string? file)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", _name, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
            pipe.Connect(ConnectMilliseconds);
            // Выйти вперёд Windows разрешает только тому, кого запустил пользователь, а это мы, а не то окно.
            if (GetNamedPipeServerProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out var owner)) AllowSetForegroundWindow(owner);
            using var writer = new BinaryWriter(pipe, Encoding.UTF8, true);
            writer.Write(file ?? string.Empty);
            writer.Flush();
            return pipe.ReadByte() == Accepted;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerProcessId(nint pipe, out uint process);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(uint process);
}
