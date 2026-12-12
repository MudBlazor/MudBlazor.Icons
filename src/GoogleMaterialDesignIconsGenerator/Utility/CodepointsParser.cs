using System.Globalization;
using System.Text.RegularExpressions;
using GoogleMaterialDesignIconsGenerator.Model.Google;

namespace GoogleMaterialDesignIconsGenerator.Utility;

public static partial class CodepointsParser
{
    public static IReadOnlyList<Icon> Parse(string content)
    {
        ArgumentNullException.ThrowIfNull(content);

        var iconsByName = new SortedDictionary<string, Icon>(StringComparer.Ordinal);
        var lineNumber = 0;

        foreach (var rawLine in content.AsSpan().EnumerateLines())
        {
            lineNumber++;
            var line = rawLine.Trim();
            if (line.IsEmpty)
            {
                continue;
            }

            var separatorIndex = line.IndexOfAny(' ', '\t');
            if (separatorIndex <= 0)
            {
                throw new FormatException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"Invalid codepoints entry at line {lineNumber}: expected '<name> <hex_codepoint>'."));
            }

            var nameSpan = line[..separatorIndex].Trim();
            var codepointSpan = line[(separatorIndex + 1)..].Trim();
            var name = nameSpan.ToString();

            if (!LigatureNamePattern().IsMatch(name))
            {
                throw new FormatException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"Invalid icon ligature name '{name}' at line {lineNumber}."));
            }

            if (!int.TryParse(codepointSpan, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var codepoint))
            {
                throw new FormatException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"Invalid hex codepoint '{codepointSpan.ToString()}' for icon '{name}' at line {lineNumber}."));
            }

            if (iconsByName.TryGetValue(name, out var existing) && existing.Codepoint != codepoint)
            {
                throw new FormatException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"Conflicting codepoints for icon '{name}' at line {lineNumber}: 0x{existing.Codepoint:x} vs 0x{codepoint:x}."));
            }

            iconsByName[name] = new Icon
            {
                Name = name,
                Codepoint = codepoint
            };
        }

        if (iconsByName.Count == 0)
        {
            throw new FormatException("Codepoints content contained no icons.");
        }

        return [.. iconsByName.Values];
    }

    [GeneratedRegex("^[a-z0-9_]+$")]
    private static partial Regex LigatureNamePattern();
}
