// Copyright (c) 2026 Ioannis Brant-Ioannidis
// SPDX-License-Identifier: MIT

using System.Text.RegularExpressions;

namespace Fbmcp.Assist.Chat;

/// <summary>
/// Finds numbers and names with digits that a text uses but its facts do not hold. It compares the written numbers only:
/// it cannot tell whether a sentence around a right number is right.
/// </summary>
internal static partial class NumberCheck
{
    private static readonly string[] Words =
    [
        "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve", "thirteen",
        "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen", "twenty",
    ];

    /// <summary>The unknown ones as the text writes them, each once. "One" is not a number here: "one of the terminals".</summary>
    public static IReadOnlyList<string> Unknown(string text, string facts)
    {
        HashSet<string> known = [.. Token().Matches(facts).Select(m => Normal(m.Value))];
        return [.. Token().Matches(text).Select(m => m.Value)
            .Where(t => !t.Equals("one", StringComparison.OrdinalIgnoreCase) && !known.Contains(Normal(t)))
            .Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>"1,204.50" as "1204.5", "twelve" as "12", "T1" as "t1".</summary>
    private static string Normal(string token)
    {
        string t = token.ToLowerInvariant();
        int word = Array.IndexOf(Words, t);
        if (word >= 0) return word.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (t.Any(char.IsLetter)) return t;
        t = t.Replace(",", "", StringComparison.Ordinal);
        if (t.Contains('.', StringComparison.Ordinal)) t = t.TrimEnd('0').TrimEnd('.');
        return t;
    }

    /// <summary>A run of letters and digits with a digit in it, with decimals or thousands; or a number word.</summary>
    [GeneratedRegex(@"[\p{L}_]*\d[\p{L}\d_]*(?:[.,]\d+)*[\p{L}_]*|\b(?:zero|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|thirteen|fourteen|fifteen|sixteen|seventeen|eighteen|nineteen|twenty)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Token();
}
