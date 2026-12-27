// #<UNRV>
using System.IO.Compression;
using QuantumHub.Core.Plugins;
using Xunit;

namespace QuantumHub.Tests;

/// <summary>Обновление папки плагина на диске.</summary>
public sealed class PluginInstallTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "qh-tests", Guid.NewGuid().ToString("N"));

    private string Plugins => Path.Combine(_root, "plugins");
    private string Installed => Path.Combine(Plugins, "a.b");

    [Fact]
    public void An_update_replaces_the_folder_and_leaves_nothing_behind()
    {
        PluginCatalog.Install(Source("1.0.0", "old.dll"), Plugins);
        PluginCatalog.Install(Source("2.0.0", "new.dll"), Plugins);

        Assert.Equal("2.0.0", PluginCatalog.ReadFolder(Installed)!.Manifest.Version);
        Assert.False(File.Exists(Path.Combine(Installed, "old.dll")));
        Assert.Single(Directory.GetDirectories(Plugins));
    }

    [Fact]
    public void An_update_never_leaves_half_of_the_old_plugin()
    {
        PluginCatalog.Install(Source("1.0.0", "a.dll", "z.dll"), Plugins);
        using (File.Open(Path.Combine(Installed, "z.dll"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.ThrowsAny<Exception>(() => PluginCatalog.Install(Source("2.0.0", "a.dll"), Plugins));
        }

        Assert.Equal("1.0.0", PluginCatalog.ReadFolder(Installed)!.Manifest.Version);
        Assert.True(File.Exists(Path.Combine(Installed, "a.dll")));
        Assert.Single(Directory.GetDirectories(Plugins));
    }

    [Theory]
    [InlineData("\"companions\": [\"companion/Acme.exe\"]", "companion/Acme.exe")]
    [InlineData("\"service\": { \"assembly\": \"Acme.dll\" }", "Acme.dll")]
    [InlineData("\"ui\": { \"assembly\": \"Acme.Ui.dll\" }", "Acme.Ui.dll")]
    public void An_incomplete_package_is_refused_before_anything_changes(string part, string file)
    {
        PluginCatalog.Install(Source("1.0.0", "old.dll"), Plugins);
        var source = Source("2.0.0");
        File.WriteAllText(Path.Combine(source, "plugin.jsonc"), $$"""{ "id": "a.b", "version": "2.0.0", {{part}} }""");
        var archive = Path.Combine(_root, "a.qhp");

        // И папка, и архив: у архива ошибка видна ещё до распаковки, пока старая версия работает.
        ZipFile.CreateFromDirectory(source, archive);
        Assert.Contains(file, PluginCatalog.Inspect(archive)!.Error);
        Assert.Contains(file, Assert.Throws<InvalidDataException>(() => PluginCatalog.Install(source, Plugins)).Message);
        Assert.Equal("1.0.0", PluginCatalog.ReadFolder(Installed)!.Manifest.Version);

        // Windows PowerShell пишет в архив пути с обратной чертой.
        using (var zip = ZipFile.Open(archive, ZipArchiveMode.Update)) zip.CreateEntry(file.Replace('/', '\\'));
        Assert.Null(PluginCatalog.Inspect(archive)!.Error);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(source, file))!);
        File.WriteAllText(Path.Combine(source, file), "x");
        Assert.Equal("2.0.0", PluginCatalog.Install(source, Plugins).Manifest.Version);
    }

    [Theory]
    [InlineData("../evil.exe")]
    [InlineData("C:/Windows/notepad.exe")]
    public void A_companion_outside_the_plugin_is_refused(string file) =>
        Assert.Throws<InvalidDataException>(() => ManifestReader.Parse($$"""{ "id": "a.b", "version": "1.0.0", "companions": ["{{file}}"] }"""));

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    private string Source(string version, params string[] files)
    {
        var folder = Path.Combine(_root, $"source-{version}");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "plugin.jsonc"), $$"""{ "id": "a.b", "version": "{{version}}" }""");
        foreach (var file in files) File.WriteAllText(Path.Combine(folder, file), version);
        return folder;
    }
}
