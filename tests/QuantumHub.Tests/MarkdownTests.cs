// #<UNRV>
using System.Text;
using QuantumHub.Client;
using QuantumHub.Contracts.Proto;
using QuantumHub.Core.Plugins;
using QuantumHub.MarkdownViewer;
using QuantumHub.MarkdownViewer.Documents;
using QuantumHub.MarkdownViewer.Misl;
using QuantumHub.Plugin.FileTypes;
using Xunit;
using static QuantumHub.Tests.TestHub;

namespace QuantumHub.Tests;

/// <summary>Просмотрщик Markdown: разбор, ссылки, безопасность и связь с хабом.</summary>
public sealed class MarkdownTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("qh-markdown-").FullName;
    private readonly string _document;

    public MarkdownTests()
    {
        Text.IsRussian = true;
        _document = File("notes/Start.md", "# Start");
    }

    public void Dispose() => Directory.Delete(_root, true);

    private string File(string name, string text = "x")
    {
        var path = Path.GetFullPath(Path.Combine(_root, name));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllText(path, text);
        return path;
    }

    private string Html(string text) => MarkdownPage.Render(_document, text).Html;

    // ---- разбор ----

    [Theory]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("a <img src=x onerror=alert(1)> b")]
    [InlineData("<iframe src=\"https://example.com\"></iframe>")]
    [InlineData("<div onclick=\"alert(1)\">a</div>")]
    [InlineData("> [!note] <script>alert(1)</script>")]
    [InlineData("[[a|<img src=x onerror=alert(1)>]]")]
    [InlineData("![<b onclick=1>](no.png)")]
    [InlineData("# <svg onload=alert(1)>")]
    public void Html_of_the_document_stays_a_text(string text) =>
        Assert.DoesNotMatch("<(script|img|iframe|svg|b |div on)", Html(text));

    [Fact]
    public void Attributes_cannot_be_added_to_tags() =>
        Assert.DoesNotContain("<h1 onclick", Html("# Title {onclick=\"alert(1)\"}"));

    [Fact]
    public void Line_breaks_work_and_comments_are_hidden()
    {
        var html = Html("a<br>b<BR/>c <!-- secret --> d\n\n<!-- open");
        Assert.Equal(2, html.Split("<br />").Length - 1);
        Assert.DoesNotContain("secret", html);
        Assert.Contains("&lt;!-- open", html);
    }

    [Fact]
    public void Front_matter_is_hidden_and_tables_and_tasks_are_shown()
    {
        var html = Html("---\ntags: [secret]\n---\n| a | b |\n|---|---|\n| 1 | [[x\\|y]] |\n\n- [x] done\n");
        Assert.DoesNotContain("secret", html);
        Assert.Contains("<table>", html);
        Assert.Contains(">y</a>", html);
        Assert.Contains("checked", html);
    }

    [Fact]
    public void Callouts_have_a_title_and_can_be_folded()
    {
        var html = Html("> [!warning]- Своё *имя*\n> текст\n\n> [!tip]\n> совет\n\n> просто цитата [!note]");
        Assert.Matches("<details class=\"callout\" data-kind=\"warning\"><summary class=\"callout-title\">\\s*Своё <em>имя</em></summary>\\s*<p>текст</p>", html);
        Assert.Matches("<div class=\"callout\" data-kind=\"tip\"><div class=\"callout-title\">Совет</div>\\s*<p>совет</p>", html);
        Assert.Contains("<blockquote>", html);
    }

    [Fact]
    public void Outline_has_headings_that_links_can_find()
    {
        var outline = MarkdownPage.Render(_document, "# Что сейчас?\n## `Код` и *текст*\n## Дубль\n## Дубль\n").Outline;
        Assert.Equal([(1, "Что сейчас?"), (2, "Код и текст"), (2, "Дубль"), (2, "Дубль")], outline.Select(item => (item.Level, item.Title)));
        Assert.Equal(4, outline.Select(item => item.Id).Distinct().Count());
        Assert.Equal(outline[0].Id, Outline.Find(outline, "что-сейчас"));
        Assert.Equal(outline[1].Id, Outline.Find(outline, "Что сейчас#Код и текст"));
        Assert.Null(Outline.Find(outline, "нет такого"));
    }

    [Fact]
    public void Only_images_from_the_disk_get_an_address()
    {
        var picture = File("notes/a b.png");
        var page = MarkdownPage.Render(_document, "![x](a%20b.png) ![[a b.png|64]] ![](https://example.com/x.png) ![t](no.png) ![s](Start.md)", "/image/7/");
        Assert.Equal([picture], page.Images);
        Assert.Equal(2, page.Html.Split("src=\"/image/7/0\"").Length - 1);
        Assert.Contains("width=\"64\"", page.Html);
        Assert.Equal(2, page.Html.Split("<img").Length - 1);
    }

    // ---- ссылки ----

    [Theory]
    [InlineData("https://example.com/a?b=c", nameof(LinkKind.External))]
    [InlineData("mailto:a@example.com", nameof(LinkKind.External))]
    [InlineData("#раздел", nameof(LinkKind.Anchor))]
    [InlineData("Start.md", nameof(LinkKind.Document))]
    [InlineData("tool.exe", nameof(LinkKind.Reveal))]
    [InlineData("../notes", nameof(LinkKind.Reveal))]
    [InlineData("no.md", nameof(LinkKind.Missing))]
    [InlineData("javascript:alert(1)", nameof(LinkKind.Blocked))]
    [InlineData("quantumhub://run/a/b", nameof(LinkKind.Blocked))]
    [InlineData("ms-settings:", nameof(LinkKind.Blocked))]
    [InlineData("//evil/share/a.md", nameof(LinkKind.Blocked))]
    [InlineData(@"\\evil\share\a.md", nameof(LinkKind.Blocked))]
    [InlineData("%5C%5Cevil%5Cshare%5Ca.md", nameof(LinkKind.Blocked))]
    [InlineData("file://evil/share/a.md", nameof(LinkKind.Blocked))]
    [InlineData(@"\\?\C:\a.md", nameof(LinkKind.Blocked))]
    [InlineData("Start.md:stream", nameof(LinkKind.Blocked))]
    [InlineData("wiki:%5C%5Cevil%5Cshare%5Ca", nameof(LinkKind.Blocked))]
    public void A_link_leads_only_where_it_may(string link, string kind)
    {
        File("notes/tool.exe");
        Assert.Equal(kind, LinkPolicy.Resolve(_document, link).Kind.ToString());
    }

    [Fact]
    public void Images_from_other_computers_are_not_touched() =>
        Assert.Empty(MarkdownPage.Render(_document, "![a](//evil/share/a.png) ![[\\\\evil\\share\\a.png]] ![b](file://evil/share/a.png)").Images);

    [Fact]
    public void A_note_is_found_anywhere_in_its_vault()
    {
        Directory.CreateDirectory(Path.Combine(_root, ".obsidian"));
        var far = File("deep/er/Заметка.md");
        File(".trash/Старая.md");
        var near = File("notes/Рядом.md");

        Assert.Equal(new LinkTarget(LinkKind.Document, far, "Раздел"), LinkPolicy.Resolve(_document, WikiLinkParser.Scheme + Uri.EscapeDataString("Заметка#Раздел")));
        Assert.Equal(far, LinkPolicy.Resolve(_document, WikiLinkParser.Scheme + "er/Заметка").Address);
        Assert.Equal(near, LinkPolicy.Resolve(_document, WikiLinkParser.Scheme + "Рядом").Address);
        Assert.Equal(near, LinkPolicy.Resolve(_document, "/notes/Рядом.md").Address);
        Assert.Equal(LinkKind.Missing, LinkPolicy.Resolve(_document, WikiLinkParser.Scheme + "Старая").Kind);
    }

    [Fact]
    public void Without_a_vault_folders_are_not_searched()
    {
        File("deep/Note.md");
        Assert.Equal(LinkKind.Missing, LinkPolicy.Resolve(_document, WikiLinkParser.Scheme + "Note").Kind);
    }

    [Fact]
    public void History_remembers_where_each_page_was_left()
    {
        var history = new TabHistory(new HistoryEntry("a"));
        Assert.Null(history.Move(-1, 0));
        history.Go(new HistoryEntry("b", "x"), 100);
        history.Go(new HistoryEntry("c"), 200);
        Assert.Equal(new HistoryEntry("b", "x", 200), history.Move(-1, 300));
        Assert.Equal(new HistoryEntry("a", "", 100), history.Move(-1, 250));
        Assert.Equal(new HistoryEntry("b", "x", 250), history.Move(1, 100));
        history.Go(new HistoryEntry("d"), 0);
        Assert.False(history.CanGoForward);
    }

    // ---- файл ----

    [Fact]
    public void Old_encodings_are_read()
    {
        Assert.Equal("Привет", DocumentText.Decode(Encoding.UTF8.GetBytes("Привет")));
        Assert.Equal("Привет", DocumentText.Decode([.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("Привет")]));
        Assert.Equal(4, DocumentText.Decode([0xCF, 0xF0, 0xE8, 0xE2]).Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_saved_file_is_noticed(bool replaced)
    {
        var saved = new TaskCompletionSource();
        using var watcher = new DocumentWatcher(_document, () => saved.TrySetResult());
        if (replaced) System.IO.File.Move(File("notes/new.tmp"), _document, true);
        else System.IO.File.AppendAllText(_document, "more");
        await saved.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    // ---- запуск ----

    [Fact]
    public void Arguments_are_read()
    {
        var options = LaunchOptions.Parse(["--data", _root, "--quiet", _document]);
        Assert.Equal((_document, _root, true), (options.File, options.Paths.Data, options.IsQuiet));
        Assert.Equal((null, ViewerPaths.Default, false), (LaunchOptions.Parse([]).File, LaunchOptions.Parse([]).Paths.Data, LaunchOptions.Parse([]).IsQuiet));
    }

    [Fact]
    public async Task The_second_start_hands_its_file_over()
    {
        var got = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var opened = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var close = new ManualResetEventSlim();
        // Мьютексом владеет поток. В программе это поток окна, он живёт до конца, поэтому и здесь у первого запуска свой.
        var window = new Thread(() =>
        {
            using var first = new SingleInstance(_root);
            var handed = first.HandOver("a.md");
            first.Listen(file => got.TrySetResult(file));
            opened.SetResult(handed);
            close.Wait();
        });
        window.Start();
        try
        {
            Assert.False(await opened.Task.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.True(await Task.Run(() =>
            {
                using var second = new SingleInstance(_root);
                return second.HandOver(_document);
            }));
            Assert.Equal(_document, await got.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        }
        finally
        {
            close.Set();
            window.Join();
        }
    }

    [Fact]
    public void The_window_stays_on_the_screen()
    {
        var area = (X: 0, Y: 0, Width: 1920, Height: 1040);
        Assert.Equal((370, 110, 1180, 820), new WindowState().Fit(area, 1));
        var lost = new WindowState { X = 5000, Y = -900, Width = 9000, Height = 100 }.Fit(area, 1);
        Assert.Equal((1840, 0, 1920, 360), lost);
    }

    [Fact]
    public void The_look_of_the_hub_is_taken_from_its_settings()
    {
        Assert.Equal(new HubLook("dark", "acrylic"), HubLook.Load(File("gui.json", """{ "Theme": "dark", "Backdrop": "acrylic", "Clock": true }""")));
        Assert.Equal(new HubLook(), HubLook.Load(File("broken.json", "{")));
        Assert.Equal(new HubLook(), HubLook.Load(Path.Combine(_root, "none.json")));
    }

    [Fact]
    public void A_browser_that_keeps_crashing_is_not_started_forever()
    {
        var crashes = new CrashCounter();
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        Assert.Equal([true, true, true, false, true], Enumerable.Range(0, 5).Select(i => crashes.Add(now.AddSeconds(i * 5))));
        Assert.All(Enumerable.Range(1, 9), i => Assert.True(crashes.Add(now.AddMinutes(i * 2))));
    }

    // ---- MiSL ----

    private string Install(string root)
    {
        File(root + "/textmate/syntaxes/misl.json", "{}");
        File(root + "/textmate/package.json", """{ "contributes": { "grammars": [ { "scopeName": "source.misl", "path": "./syntaxes/misl.json" } ] } }""");
        var folder = Path.Combine(_root, root);
        File(root + "/manifests/mirage.installation.json", System.Text.Json.JsonSerializer.Serialize(new { Command = folder + @"\misl.dll", TextMate = folder + @"\textmate" }));
        return folder;
    }

    [Fact]
    public void Installed_misl_is_found_by_its_record_or_by_the_variable()
    {
        var (recorded, given) = (Install("recorded"), Install("given"));
        var records = Path.Combine(_root, "records");
        Assert.Null(MislInstallation.Find(records, null));
        Assert.Equal(given + @"\misl.dll", MislInstallation.Find(records, given)!.Server);

        File("records/installations.json", System.Text.Json.JsonSerializer.Serialize(new { Installations = new[] { new { Root = @"C:\gone" }, new { Root = recorded } } }));
        var found = MislInstallation.Find(records, given)!;
        Assert.Equal((recorded + @"\misl.dll", "source.misl"), (found.Server, found.MainScope));
        Assert.True(System.IO.File.Exists(found.Grammars["source.misl"]));
    }

    [Fact]
    public void Names_of_the_server_are_placed_in_the_code()
    {
        var names = MislLanguage.Read([0, 7, 1, 0, 0, 1, 2, 3, 1, 0, 0, 4, 1, 0, 0, 9, 0, 1, 0, 0], ["struct", "property"], "struct A\n  abc d");
        Assert.Equal([new MislName(7, 8, "struct"), new MislName(11, 14, "property"), new MislName(15, 16, "struct")], names);
    }

    [Fact]
    public async Task Without_misl_there_are_no_names()
    {
        using var language = new MislLanguage(_root, () => null);
        Assert.Empty(await language.NamesAsync("misl", "struct A {};"));
    }

    [Fact]
    public void A_pause_lasts_while_its_process_lives()
    {
        Assert.False(MislPause.IsAsked(_root));
        File("server.pause.json", $$"""{ "Process": {{Environment.ProcessId}} }""");
        Assert.True(MislPause.IsAsked(_root));
        File("server.pause.json", """{ "Process": 2147483644 }""");
        Assert.False(MislPause.IsAsked(_root));
    }

    // ---- плагин ----

    [Fact]
    public async Task The_plugin_opens_its_files_with_the_viewer_and_without_the_hub()
    {
        await using var hub = await StartAsync(0, Uuid);
        await using var client = await hub.ConnectAsync("markdown-test");
        var manifest = System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "markdown.plugin.jsonc"));
        var plugin = await PluginArchive.InstallAsync(hub, client, manifest, ("companion/QuantumHub.MarkdownViewer.exe", File("viewer.exe")));

        Assert.Equal(string.Empty, plugin.Error);
        var types = TypeEntry.From([plugin]).ToList();
        Assert.Equal([".md", ".markdown"], types.Select(type => type.Name));
        Assert.All(types, type =>
        {
            Assert.Equal((TypeEntry.App, false), (type.DefaultOpen, type.HasHub));
            Assert.True(System.IO.File.Exists(type.AppPath));
        });
    }

    [Fact]
    public void The_manifest_is_translated()
    {
        var manifest = ManifestReader.Parse(System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "markdown.plugin.jsonc")));
        var russian = ManifestLocalizer.Apply(manifest, "ru");
        Assert.Equal(("Markdown document", "Документ Markdown"), (manifest.Files[0].Title, russian.Files[0].Title));
        Assert.NotEqual(manifest.Description, russian.Description);
    }
}
