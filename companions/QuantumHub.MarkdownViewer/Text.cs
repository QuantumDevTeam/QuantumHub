// #<UNRV>
using System.Globalization;

namespace QuantumHub.MarkdownViewer;

/// <summary>Тексты на языке системы. С хабом программа не связана, поэтому и его выбор языка ей неизвестен.</summary>
internal static class Text
{
    /// <summary>Русский ли язык у системы. Тесты задают его сами.</summary>
    public static bool IsRussian { get; set; } = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru";

    /// <summary>Выбирает текст.</summary>
    /// <param name="russian">По-русски.</param>
    /// <param name="english">По-английски.</param>
    public static string T(string russian, string english) => IsRussian ? russian : english;
}
