// #<UNRV>
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace QuantumHub.Tests;

/// <summary>Все плагины объявляют тексты одинаково: основа по-английски, русский в locales.</summary>
public sealed partial class ManifestLanguageTests
{
    [Fact]
    public void The_base_of_every_manifest_is_english()
    {
        var files = Directory.GetFiles(Path.Combine(Root(), "plugins"), "plugin.jsonc", SearchOption.AllDirectories)
            .Where(file => !file.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj")).ToList();
        Assert.NotEmpty(files);

        foreach (var file in files)
        {
            using var manifest = JsonDocument.Parse(File.ReadAllText(file), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            foreach (var property in manifest.RootElement.EnumerateObject().Where(property => property.Name != "locales"))
                foreach (var text in Texts(property.Name, property.Value))
                    Assert.False(Cyrillic().IsMatch(text), $"{file}: {text}");
        }
    }

    /// <summary>Строки для людей. Значения по умолчанию не в счёт: среди них бывают русские имена устройств.</summary>
    private static IEnumerable<string> Texts(string name, JsonElement value) => value.ValueKind switch
    {
        _ when name == "default" => [],
        JsonValueKind.String => [value.GetString()!],
        JsonValueKind.Object => value.EnumerateObject().SelectMany(property => Texts(property.Name, property.Value)),
        JsonValueKind.Array => value.EnumerateArray().SelectMany(item => Texts(name, item)),
        _ => [],
    };

    private static string Root([CallerFilePath] string path = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, "..", ".."));

    [GeneratedRegex("[А-Яа-яЁё]")]
    private static partial Regex Cyrillic();
}
