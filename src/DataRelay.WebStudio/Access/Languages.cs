using System.Diagnostics.CodeAnalysis;

namespace DataRelay.WebStudio.Access;

// The languages the web interface speaks, by ISO 639-1 code; Chinese is the
// simplified script. The page holds the translations; the server only needs
// to know which codes an account may keep as its choice.
public static class Languages
{
    public static IReadOnlyList<string> Supported { get; } = ["de", "en", "es", "it", "ja", "zh"];

    public static bool IsSupported([NotNullWhen(true)] string? code) => code is not null && Supported.Contains(code);
}
