/*
 * Copyright 2026 Philterd, LLC
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 *     http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 */

using System.Globalization;
using System.Text.RegularExpressions;
using Phileas.Model;

namespace Phileas.Filters.Conditions;

/// <summary>
///     Reads the ages in years that an age filter span expresses, so <c>token &gt; 89</c> can compare them with a
///     number. The rules are those of Phileas for Java's <c>AgeInYears</c>.
/// </summary>
internal static class AgeInYears
{
    private static readonly Regex Digits = new(@"[0-9]+(?:\.[0-9]+)?|\.[0-9]+", RegexOptions.None,
        RegexDefaults.MatchTimeout);

    private static readonly Regex Keyword = new(@"^age[ds]?(?:\s+of)?\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexDefaults.MatchTimeout);

    private static readonly Dictionary<string, int> NumberWords = new()
    {
        ["zero"] = 0, ["one"] = 1, ["two"] = 2, ["three"] = 3, ["four"] = 4, ["five"] = 5, ["six"] = 6, ["seven"] = 7,
        ["eight"] = 8, ["nine"] = 9, ["ten"] = 10, ["eleven"] = 11, ["twelve"] = 12, ["thirteen"] = 13,
        ["fourteen"] = 14, ["fifteen"] = 15, ["sixteen"] = 16, ["seventeen"] = 17, ["eighteen"] = 18,
        ["nineteen"] = 19, ["twenty"] = 20, ["thirty"] = 30, ["forty"] = 40, ["fifty"] = 50, ["sixty"] = 60,
        ["seventy"] = 70, ["eighty"] = 80, ["ninety"] = 90
    };

    /// <summary>
    ///     Every age in the span, in years: each number written with digits, or else the spelled-out one. Empty when
    ///     none can be read.
    /// </summary>
    /// <param name="token">The span's text.</param>
    /// <param name="window">
    ///     The span's words and those after it, or <see langword="null" />. A span that starts with an age keyword ends
    ///     at the number, so the word after it says whether the number is months, weeks or days.
    /// </param>
    public static IReadOnlyList<double> Every(string token, string[]? window)
    {
        var ages = Digits.Matches(token)
            .Select(match => double.Parse(match.Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture))
            .ToList();
        if (ages.Count == 0 && SpelledOut(token) is { } spelled) ages.Add(spelled);

        if (ages.Count == 0 || window == null || !Keyword.IsMatch(token.Trim())) return ages;

        return WordAfter(token, window) switch
        {
            "month" or "months" or "mo" or "mos" or "mth" or "mths" => ages.ConvertAll(age => age * (1 / 12.0)),
            "week" or "weeks" or "wk" or "wks" => ages.ConvertAll(age => age * (7 / 365.0)),
            "day" or "days" => ages.ConvertAll(age => age * (1 / 365.0)),
            _ => ages
        };
    }

    // Up to ninety-nine, after an optional "one hundred" or "a hundred", as the age filter matches it. Words before
    // the number are skipped, and the first word after it ends it.
    private static double? SpelledOut(string token)
    {
        var hundreds = 0;
        var rest = 0;
        var found = false;

        var letters = string.Concat(token.ToLowerInvariant().Select(c => char.IsAsciiLetterLower(c) ? c : ' '));
        foreach (var word in letters.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            if (NumberWords.TryGetValue(word, out var number))
            {
                rest += number;
                found = true;
            }
            else if (word == "hundred")
            {
                hundreds = (rest == 0 ? 1 : rest) * 100;
                rest = 0;
                found = true;
            }
            else if (found && word != "and")
            {
                break;
            }

        return found ? hundreds + rest : null;
    }

    // The lowercased word right after the span's own words, or null.
    private static string? WordAfter(string token, string[] window)
    {
        var words = ConditionWindow.Words(token);
        for (var i = 0; i + words.Length < window.Length; i++)
            if (words.SequenceEqual(window.Skip(i).Take(words.Length), StringComparer.OrdinalIgnoreCase))
                return window[i + words.Length].ToLowerInvariant();
        return null;
    }
}
