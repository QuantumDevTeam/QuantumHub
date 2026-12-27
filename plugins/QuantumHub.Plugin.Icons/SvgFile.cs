// #<UNRV>
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace QuantumHub.Plugin.Icons;

/// <summary>
/// Готовит SVG к рисованию. Direct2D знает не всё, чем пользуются редакторы: стили из блока style и цвет currentColor
/// он пропускает, поэтому они заменяются обычными атрибутами.
/// </summary>
internal static partial class SvgFile
{
    /// <summary>Цвет одноцветных значков без своего цвета: серый видно и на светлом, и на тёмном фоне.</summary>
    private const string SymbolColor = "#8A919C";
    /// <summary>Сколько первых байт хватает, чтобы узнать SVG: перед ним бывают комментарии и DOCTYPE.</summary>
    private const int HeadSize = 4096;
    /// <summary>Во сколько символов могут развернуться сущности документа.</summary>
    private const long MaxEntities = 1_000_000;

    private static readonly string[] ColorAttributes = ["fill", "stroke", "stop-color"];

    [GeneratedRegex(@"([^{}]+)\{([^{}]*)\}")]
    private static partial Regex Rule();

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex Comment();

    /// <summary>Похожи ли данные на SVG.</summary>
    /// <param name="data">Файл.</param>
    public static bool Is(byte[] data)
    {
        var head = Encoding.UTF8.GetString(data, 0, Math.Min(data.Length, HeadSize)).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        return head.StartsWith('<') && head.Contains("<svg", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Переписывает файл так, чтобы он занимал всё отведённое место и не терял цвета.</summary>
    /// <param name="data">Файл SVG.</param>
    /// <exception cref="InvalidDataException">Файл испорчен или в нём нет размеров.</exception>
    public static byte[] Prepare(byte[] data)
    {
        try
        {
            // Внешние файлы не читаются: картинка не должна никуда ходить.
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Parse, XmlResolver = null, MaxCharactersFromEntities = MaxEntities };
            using var reader = XmlReader.Create(new MemoryStream(data), settings);
            var document = XDocument.Load(reader);
            var root = document.Root!;
            if (root.Name.LocalName != "svg") throw new InvalidDataException("svg");

            Fit(root);
            ApplyStyles(root);
            ApplyColor(root);
            return Encoding.UTF8.GetBytes(root.ToString(SaveOptions.DisableFormatting));
        }
        catch (XmlException ex)
        {
            throw new InvalidDataException(ex.Message, ex);
        }
    }

    /// <summary>Размер картинки задаёт тот, кто её рисует, поэтому остаётся только viewBox.</summary>
    private static void Fit(XElement root)
    {
        if (root.Attribute("viewBox") is null)
        {
            if (Length(root, "width") is not { } width || Length(root, "height") is not { } height) throw new InvalidDataException("viewBox");
            root.SetAttributeValue("viewBox", string.Create(CultureInfo.InvariantCulture, $"0 0 {width} {height}"));
        }

        root.SetAttributeValue("width", null);
        root.SetAttributeValue("height", null);
    }

    private static double? Length(XElement root, string name)
    {
        var text = (root.Attribute(name)?.Value ?? string.Empty).Replace("px", string.Empty).Trim();
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && value > 0 ? value : null;
    }

    /// <summary>Переносит стили в атрибуты. Понимает простые правила: ".класс", "тег" и "#id", других в значках почти не бывает.</summary>
    private static void ApplyStyles(XElement root)
    {
        var rules = new List<(string Selector, string Body)>();
        foreach (var style in root.Descendants().Where(element => element.Name.LocalName == "style").ToList())
        {
            foreach (Match rule in Rule().Matches(Comment().Replace(style.Value, string.Empty)))
                rules.AddRange(rule.Groups[1].Value.Split(',').Select(selector => (selector.Trim(), rule.Groups[2].Value)));
            style.Remove();
        }

        foreach (var element in root.DescendantsAndSelf())
        {
            var classes = (element.Attribute("class")?.Value ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            var id = element.Attribute("id")?.Value;

            // Чем точнее правило, тем позже оно применяется. Стиль самого элемента важнее всех.
            foreach (var (_, body) in rules.Where(rule => rule.Selector == element.Name.LocalName)) Apply(element, body);
            foreach (var (_, body) in rules.Where(rule => rule.Selector.StartsWith('.') && classes.Contains(rule.Selector[1..]))) Apply(element, body);
            foreach (var (_, body) in rules.Where(rule => id is not null && rule.Selector == "#" + id)) Apply(element, body);
            Apply(element, element.Attribute("style")?.Value ?? string.Empty);
            element.SetAttributeValue("style", null);
        }
    }

    private static void Apply(XElement element, string body)
    {
        foreach (var declaration in body.Split(';'))
        {
            var split = declaration.IndexOf(':');
            if (split < 1) continue;

            var name = declaration[..split].Trim();
            // Свойства с дефисом впереди придуманы редакторами, рисованию они не нужны.
            if (name.Length > 0 && name.All(c => char.IsAsciiLetter(c) || c == '-') && name[0] != '-')
                element.SetAttributeValue(name, declaration[(split + 1)..].Replace("!important", string.Empty).Trim());
        }
    }

    /// <summary>Подставляет цвет вместо currentColor, а значку совсем без цветов даёт серый: иначе он чёрный, и на тёмном фоне его не видно.</summary>
    private static void ApplyColor(XElement root)
    {
        var colors = root.DescendantsAndSelf().Attributes().Where(attribute => ColorAttributes.Contains(attribute.Name.LocalName)).ToList();
        var current = root.Attribute("color")?.Value ?? SymbolColor;
        if (colors.All(color => color.Value is "none" or "inherit" || IsCurrent(color)) && !colors.Any(color => color.Parent == root && color.Name.LocalName == "fill"))
            root.SetAttributeValue("fill", current);
        foreach (var color in colors.Where(IsCurrent)) color.Value = current;
    }

    private static bool IsCurrent(XAttribute attribute) => attribute.Value.Equals("currentColor", StringComparison.OrdinalIgnoreCase);
}
