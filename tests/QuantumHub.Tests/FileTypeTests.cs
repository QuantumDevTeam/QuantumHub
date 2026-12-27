// #<UNRV>
using System.Diagnostics;
using Microsoft.Win32;
using QuantumHub.Client;
using QuantumHub.Contracts.Bus;
using QuantumHub.Contracts.Plugin;
using QuantumHub.Contracts.Proto;
using QuantumHub.Core.Plugins;
using QuantumHub.Opener;
using QuantumHub.Plugin.FileTypes;
using Xunit;
using static QuantumHub.Tests.TestHub;

namespace QuantumHub.Tests;

/// <summary>Типы файлов и ссылки плагинов: манифест, реестр Windows и программа, которая отдаёт файл хабу.</summary>
public sealed class FileTypeTests : IDisposable
{
    /// <summary>Своя ветка реестра: настоящие типы файлов тесты не трогают.</summary>
    private readonly string _root = @"Software\QuantumHub.Tests\" + Guid.NewGuid().ToString("N");
    private readonly string _extension = ".qht" + Guid.NewGuid().ToString("N")[..8];

    public void Dispose() => Registry.CurrentUser.DeleteSubKeyTree(_root, false);

    [Theory]
    [InlineData("""files": [{ "extension": "song" }]""")]
    [InlineData("""files": [{ "extension": ".a.song" }]""")]
    [InlineData("""files": [{ "extension": ".so\\ng" }]""")]
    [InlineData("""files": [{ "extension": ".EXE" }]""")]
    [InlineData("""files": [{ "extension": ".qhp" }]""")]
    [InlineData("""files": [{ "extension": ".song" }, { "extension": ".SONG" }]""")]
    [InlineData("""files": [{ "extension": ".song", "open": "app" }]""")]
    [InlineData("""files": [{ "extension": ".song", "app": "a.exe", "arguments": "--open" }]""")]
    [InlineData("""schemes": [{ "name": "https" }]""")]
    [InlineData("""schemes": [{ "name": "ms-settings" }]""")]
    [InlineData("""schemes": [{ "name": "Acme" }]""")]
    [InlineData("""schemes": [{ "name": "acme" }, { "name": "acme" }]""")]
    [InlineData("""icons": { "../logo": "logo.png" }""")]
    public void A_dangerous_or_broken_type_is_rejected(string part) =>
        Assert.Throws<InvalidDataException>(() => ManifestReader.Parse($$"""{ "id": "acme", "version": "1.0.0", "{{part}} }"""));

    [Fact]
    public void Type_titles_are_translated()
    {
        var manifest = ManifestReader.Parse("""
            { "id": "acme", "version": "1.0.0", "files": [{ "extension": ".song", "title": "Песня" }], "schemes": [{ "name": "acme", "title": "Ссылка" }],
              "locales": { "en": { "files": { ".song": "Song" }, "schemes": { "acme": "Link" } } } }
            """);
        var english = ManifestLocalizer.Apply(manifest, "en");

        Assert.Equal(("Song", "Link"), (english.Files[0].Title, english.Schemes[0].Title));
        Assert.Equal("Песня", manifest.Files[0].Title);
    }

    [Fact]
    public void Entries_are_built_from_enabled_plugins()
    {
        var manifest = ManifestReader.Parse("""
            { "id": "acme", "version": "1.0.0", "icon": "logo.png", "service": { "assembly": "a.dll" },
              "files": [{ "extension": ".Song", "app": "bin/player.exe", "open": "app" }, { "extension": ".list", "icon": "list.ico" }] }
            """);
        var engine = ManifestReader.Parse("""{ "id": "engine", "version": "1.0.0", "files": [{ "extension": ".stellar", "app": "%SystemRoot%/notepad.exe" }] }""");
        var entries = TypeEntry.From(
        [
            new PluginInfo { Manifest = manifest, Enabled = true, Path = @"C:\plugins\acme" },
            new PluginInfo { Manifest = engine, Enabled = true, Path = @"C:\plugins\engine" },
            new PluginInfo { Manifest = new PluginManifest(manifest) { Id = "off" }, Enabled = false, Path = @"C:\plugins\off" },
        ]);

        Assert.Equal(["acme/.song", "acme/.list", "engine/.stellar"], entries.Select(entry => entry.Key));
        Assert.Equal((@"C:\plugins\acme\bin\player.exe", TypeEntry.App, "logo.png"), (entries[0].AppPath, entries[0].DefaultOpen, entries[0].Icon));
        Assert.Equal((string.Empty, TypeEntry.Hub, "list.ico"), (entries[1].AppPath, entries[1].DefaultOpen, entries[1].Icon));
        // Кода у плагина нет, значит открывать может только программа.
        Assert.Equal((false, TypeEntry.App, true), (entries[2].HasHub, entries[2].DefaultOpen, File.Exists(entries[2].AppPath)));
    }

    [Fact]
    public void A_type_is_written_once_and_removed_without_a_trace()
    {
        var windows = new WindowsTypes("default", _root);
        var name = windows.ClassOf("acme", _extension);
        var type = Type(name, "one");

        Assert.True(windows.Apply(type));
        Assert.False(windows.Apply(type));
        Assert.True(windows.IsDefault(name, _extension));
        Assert.Equal("one \"%1\"", Value($@"{name}\shell\open\command"));
        Assert.Equal("two \"%1\"", Value($@"{name}\shell\open2\command"));

        Assert.True(windows.Apply(Type(name, "changed")));
        Assert.Equal("changed \"%1\"", Value($@"{name}\shell\open\command"));

        Assert.True(windows.RemoveExcept(new HashSet<string>()));
        Assert.False(windows.RemoveExcept(new HashSet<string>()));
        using var classes = Registry.CurrentUser.OpenSubKey(_root + @"\Classes");
        Assert.Empty(classes!.GetSubKeyNames());
        Assert.Empty(WindowsTypes.Instances(_root));
    }

    [Fact]
    public void A_program_that_already_opens_the_files_stays_the_default()
    {
        using (var key = Registry.CurrentUser.CreateSubKey($@"{_root}\Classes\{_extension}")) key.SetValue(null, "Other.Program");
        var windows = new WindowsTypes("default", _root);
        var name = windows.ClassOf("acme", _extension);

        windows.Apply(Type(name, "one"));
        Assert.False(windows.IsDefault(name, _extension));
        windows.RemoveExcept(new HashSet<string>());
        Assert.Equal("Other.Program", Value(_extension));
    }

    [Fact]
    public void Instances_and_foreign_schemes_do_not_touch_each_other()
    {
        var (first, second) = (new WindowsTypes("default", _root), new WindowsTypes("test", _root));
        var scheme = "qht" + Guid.NewGuid().ToString("N")[..8];
        Assert.True(first.CanTake(scheme));
        first.Apply(new TypeRegistration(scheme, null, "Acme", "icon", [new TypeCommand("open", "one \"%1\"")]));

        Assert.True(first.CanTake(scheme));
        Assert.False(second.CanTake(scheme));
        Assert.False(first.CanTake("mailto"));
        second.RemoveExcept(new HashSet<string>());
        Assert.Equal("URL:Acme", Value(scheme));
        Assert.NotEqual(first.ClassOf("acme", ".song"), second.ClassOf("acme", ".song"));
    }

    [Fact]
    public void A_link_cannot_add_arguments_to_the_opener()
    {
        Assert.Equal(new OpenRequest("acme", "default", false, @"C:\my song.song"), OpenRequest.Parse(["--plugin", "acme", "--file", @"C:\my song.song"], "default"));
        Assert.Equal(new OpenRequest("acme", "test", true, "acme://x"), OpenRequest.Parse(["--plugin", "acme", "--instance", "test", "--url", "acme://x"], "default"));

        Assert.Null(OpenRequest.Parse(["--plugin", "acme", "--url", "acme://x", "--plugin", "qh.discord.remote"], "default"));
        Assert.Null(OpenRequest.Parse(["--plugin", "acme", "--url"], "default"));
        Assert.Null(OpenRequest.Parse([], "default"));
    }

    [Fact]
    public async Task The_opener_hands_files_and_links_to_the_plugin()
    {
        await using var hub = await StartAsync();
        await using var plugin = await hub.ConnectAsync("acme.player");
        var opened = new List<string>();
        plugin.Handle(OpenMethods.File, (request, _) =>
        {
            opened.Add(request.Payload.AsProto<FileOpenRequest>().Path);
            return ValueTask.FromResult(HubPayload.Empty);
        });
        plugin.Handle(OpenMethods.Scheme, (request, _) =>
        {
            opened.Add(request.Payload.AsProto<SchemeOpenRequest>().Url);
            return ValueTask.FromResult(HubPayload.Empty);
        });

        Assert.Equal(0, await RunOpenerAsync(hub, "--file", @"C:\Музыка\my song.song"));
        Assert.Equal(0, await RunOpenerAsync(hub, "--url", "acme://play?id=1&x=%20"));
        Assert.Equal([@"C:\Музыка\my song.song", "acme://play?id=1&x=%20"], opened);
    }

    [Fact]
    public async Task Nothing_reaches_windows_until_the_user_turns_it_on()
    {
        await using var hub = await StartAsync(0, Icons, FileTypes);
        await using var client = await hub.ConnectAsync();
        var windows = new WindowsTypes(hub.Endpoint.Instance);
        var name = windows.ClassOf("engine", _extension);
        try
        {
            await PluginArchive.InstallAsync(hub, client, $$"""
                { "id": "engine", "version": "1.0.0", "files": [{ "extension": "{{_extension}}", "title": "Проект", "icon": "icons:code/brackets", "app": "%SystemRoot%/System32/notepad.exe" }] }
                """);
            var toggle = $"on:engine/{_extension}";
            await WaitAsync(async () => (await UiAsync(client)).State.ContainsKey(toggle));
            Assert.Null(IconOf(name));

            await SwitchAsync(client, toggle, true);
            await WaitAsync(() => Task.FromResult(IconOf(name) is not null));
            Assert.EndsWith(".ico", IconOf(name));
            Assert.True(File.Exists(IconOf(name)));

            // Удалённый плагин файлов больше не открывает, а выбор пользователя остаётся на случай возвращения.
            await client.CallAsync("hub", "hub.plugins.uninstall", HubPayload.Proto(new PluginRef { Id = "engine" }));
            await WaitAsync(() => Task.FromResult(IconOf(name) is null));
        }
        finally
        {
            windows.RemoveExcept(new HashSet<string>());
        }
    }

    private static string? IconOf(string className)
    {
        using var key = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{className}\DefaultIcon");
        return key?.GetValue(null) as string;
    }

    private static async Task<UiResponse> UiAsync(HubClient client) =>
        await client.CallAsync<UiResponse>("hub", "hub.ui.get", new UiRequest { PluginId = FileTypes });

    private static async Task SwitchAsync(HubClient client, string node, bool on) =>
        await client.CallAsync("hub", "hub.ui.event", HubPayload.Proto(new UiEvent { PluginId = FileTypes, PageId = "main", NodeId = node, Event = "changed", Value = on ? "true" : "false" }));

    private static async Task WaitAsync(Func<Task<bool>> ready)
    {
        for (var i = 0; i < 100; i++)
        {
            if (await ready()) return;
            await Task.Delay(100);
        }

        Assert.Fail("Не дождались.");
    }

    private static async Task<int> RunOpenerAsync(TestHub hub, string kind, string target)
    {
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "QuantumHub.Opener.exe")) { UseShellExecute = false };
        foreach (var argument in new[] { "--plugin", "acme.player", "--instance", hub.Endpoint.Instance, kind, target }) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
            return process.ExitCode;
        }
        catch (OperationCanceledException)
        {
            // Программа показывает ошибку окном и ждёт человека.
            process.Kill();
            return -1;
        }
    }

    private TypeRegistration Type(string name, string command) =>
        new(name, _extension, "Песня", "icon.ico", [new TypeCommand("Открыть", command + " \"%1\""), new TypeCommand("Ещё", "two \"%1\"")]);

    private string? Value(string path)
    {
        using var key = Registry.CurrentUser.OpenSubKey($@"{_root}\Classes\{path}");
        return key?.GetValue(null) as string;
    }
}
