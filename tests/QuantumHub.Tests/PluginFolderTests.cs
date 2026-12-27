// #<UNRV>
using QuantumHub.Contracts.Proto;
using QuantumHub.Gui.Services;
using Xunit;

namespace QuantumHub.Tests;

/// <summary>Папки плагинов в окне.</summary>
public sealed class PluginFolderTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("qh-folders-").FullName;

    [Fact]
    public void Folders_are_reordered_within_their_level()
    {
        var folders = PluginFolders.Nest(Named("A", "B", "C", "In"), "In", "A");

        Assert.Equal(["B", "A", "C"], Level(PluginFolders.Shift(folders, "A", 1), ""));
        Assert.Equal(["A", "C", "B"], Level(PluginFolders.Shift(folders, "C", -1), ""));
        Assert.Equal(["A", "B", "C"], Level(PluginFolders.Shift(folders, "A", -1), ""));
        Assert.Equal(["C", "A", "B"], Level(PluginFolders.Place(folders, "C", "A"), ""));
        Assert.Equal(["C", "In"], Level(PluginFolders.Place(folders, "C", "In"), "A"));
        Assert.Null(PluginFolders.Neighbour(folders, "In", 1));
    }

    [Fact]
    public void A_folder_cannot_lie_inside_itself()
    {
        var folders = PluginFolders.Nest(Named("A", "B"), "B", "A");

        Assert.Equal(["A"], Level(PluginFolders.Nest(folders, "A", "B"), ""));
        Assert.Equal(["A"], Level(PluginFolders.Place(folders, "A", "B"), ""));
        // Такое может быть только в испорченном файле.
        var loop = PluginFolders.Normalize([new PluginFolder { Name = "A", Parent = "B" }, new PluginFolder { Name = "B", Parent = "A" }, new PluginFolder { Name = "C", Parent = "gone" }]);
        Assert.Equal(["A", "C"], Level(loop, ""));
        Assert.Equal(["B"], Level(loop, "A"));
    }

    [Fact]
    public void Nested_folders_survive_renaming_and_deleting_the_outer_one()
    {
        var folders = PluginFolders.Nest(Named("A", "B"), "B", "A");

        Assert.Equal("Z / B", PluginFolders.PathOf(PluginFolders.Rename(folders, "A", "Z"), PluginFolders.Rename(folders, "A", "Z")[1]));
        Assert.Equal(["B"], Level(PluginFolders.Delete(folders, "A"), ""));
    }

    [Fact]
    public void Plugins_go_where_their_manifest_says()
    {
        var folders = PluginFolders.Arrange([], [Wants("a", "Phone"), Wants("b", "Phone/Extras"), Wants("c", " phone / extras "), Wants("d", ""), Wants("e", "/")]);

        Assert.Equal(["Phone"], Level(folders, ""));
        Assert.Equal(["Extras"], Level(folders, "Phone"));
        Assert.Equal(["b", "c"], PluginFolders.FolderOf(folders, "b")!.Plugins);
        Assert.Null(PluginFolders.FolderOf(folders, "d"));
        Assert.Null(PluginFolders.FolderOf(folders, "e"));
    }

    [Fact]
    public void Arranging_does_not_move_a_folder_the_user_has_moved()
    {
        var folders = PluginFolders.Arrange(Named("Extras"), [Wants("b", "Phone/Extras")]);

        Assert.Equal("", PluginFolders.FolderOf(folders, "b")!.Parent);
    }

    private static PluginManifest Wants(string id, string folder) => new() { Id = id, Folder = folder };

    private static PluginFolder[] Named(params string[] names) => [.. names.Select(name => new PluginFolder { Name = name })];

    private static IEnumerable<string> Level(IReadOnlyList<PluginFolder> folders, string parent) => PluginFolders.Children(folders, parent).Select(folder => folder.Name);

    [Fact]
    public void A_plugin_lies_in_one_folder_only()
    {
        var folders = PluginFolders.Create(PluginFolders.Create([], "A"), "B");

        folders = PluginFolders.Move(PluginFolders.Move(folders, "x", "A"), "x", "B");
        Assert.Empty(folders[0].Plugins);
        Assert.Equal(["x"], folders[1].Plugins);

        Assert.Null(PluginFolders.FolderOf(PluginFolders.Move(folders, "x", null), "x"));
    }

    [Fact]
    public void Moving_into_a_missing_folder_changes_nothing()
    {
        var folders = PluginFolders.Move(PluginFolders.Create([], "A"), "x", "A");

        Assert.Equal("A", PluginFolders.FolderOf(PluginFolders.Move(folders, "x", "gone"), "x")?.Name);
    }

    [Fact]
    public void Names_are_unique_and_not_empty()
    {
        var folders = PluginFolders.Create([], " Звук ");

        Assert.Equal("Звук", Assert.Single(folders).Name);
        Assert.Single(PluginFolders.Create(folders, "звук"));
        Assert.Single(PluginFolders.Create(folders, "  "));
        // Поменять в названии только регистр можно.
        Assert.Equal("ЗВУК", PluginFolders.Rename(folders, "Звук", "ЗВУК")[0].Name);
        Assert.Equal("Звук", PluginFolders.Rename(PluginFolders.Create(folders, "VR"), "Звук", "vr")[0].Name);
    }

    [Fact]
    public void Renaming_keeps_plugins_and_deleting_returns_them_to_the_list()
    {
        var folders = PluginFolders.SetOpen(PluginFolders.Move(PluginFolders.Create([], "A"), "x", "A"), "A", false);

        var renamed = Assert.Single(PluginFolders.Rename(folders, "A", "B"));
        Assert.Equal(["x"], renamed.Plugins);
        Assert.False(renamed.Open);

        var left = PluginFolders.Delete([renamed], "B");
        Assert.Empty(left);
        Assert.Equal("x", Assert.Single(PluginFolders.Loose(left, [Plugin("x")])).Manifest.Id);
    }

    [Fact]
    public void Plugins_keep_the_order_of_the_hub_and_unknown_ones_are_not_shown()
    {
        var folder = new PluginFolder { Name = "A", Plugins = ["b", "removed", "a"] };
        PluginInfo[] plugins = [Plugin("a"), Plugin("b"), Plugin("new")];

        Assert.Equal(["a", "b"], PluginFolders.Inside(folder, plugins).Select(plugin => plugin.Manifest.Id));
        Assert.Equal(["new"], PluginFolders.Loose([folder], plugins).Select(plugin => plugin.Manifest.Id));
    }

    [Fact]
    public void Arranging_fills_folders_but_leaves_the_choice_of_the_user()
    {
        var folders = PluginFolders.Move(PluginFolders.Create([], "Моё"), "qh.sound", "Моё");
        folders = PluginFolders.Create(folders, "discord");

        folders = PluginFolders.Arrange(folders, [Wants("qh.discord", "Discord"), Wants("qh.mobile.discord", "Телефон"), Wants("qh.sound", "Звук"),
            Wants("qh.vr.dashboard", "VR"), Wants("qh.vrchat.osc", "VR"), Wants("qh.presence", "")]);

        Assert.Equal("Моё", PluginFolders.FolderOf(folders, "qh.sound")?.Name);
        Assert.Equal("discord", PluginFolders.FolderOf(folders, "qh.discord")?.Name);
        Assert.Equal(["qh.mobile.discord"], PluginFolders.FolderOf(folders, "qh.mobile.discord")!.Plugins);
        Assert.Equal(["qh.vr.dashboard", "qh.vrchat.osc"], folders.Single(folder => folder.Name == "VR").Plugins);
        Assert.Null(PluginFolders.FolderOf(folders, "qh.presence"));
        Assert.Equal(4, folders.Length);
    }

    [Fact]
    public void Folders_survive_a_restart_and_a_broken_file_is_corrected()
    {
        var file = Path.Combine(_root, "gui.json");
        new GuiSettings { PluginFolders = [new PluginFolder { Name = "VR", Plugins = ["x"], Open = false }] }.Save(file);
        var folder = Assert.Single(GuiSettings.Load(file).PluginFolders);
        Assert.Equal("VR", folder.Name);
        Assert.Equal(["x"], folder.Plugins);
        Assert.False(folder.Open);

        File.WriteAllText(file, """{ "Theme": "dark", "PluginFolders": [null, { "Name": null }, { "Name": "A", "Plugins": ["x", null, "x"] }, { "Name": "a" }, { "Name": "B", "Plugins": ["x", "y"] }, { "Name": "C", "Plugins": null }] }""");
        var loaded = GuiSettings.Load(file);
        Assert.Equal("dark", loaded.Theme);
        Assert.Equal(["A", "B", "C"], loaded.PluginFolders.Select(item => item.Name));
        Assert.Equal(["x"], loaded.PluginFolders[0].Plugins);
        Assert.Equal(["y"], loaded.PluginFolders[1].Plugins);

        File.WriteAllText(file, """{ "PluginFolders": null }""");
        Assert.Empty(GuiSettings.Load(file).PluginFolders);
    }

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_root, true);

    private static PluginInfo Plugin(string id) => new() { Manifest = new PluginManifest { Id = id } };
}
