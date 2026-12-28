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

using System.Text.RegularExpressions;
using Phileas.Model;
using Rx = System.Text.RegularExpressions.Regex;

namespace Phileas.Filters.Rules.Dictionary;

/// <summary>
///     County names in the bundled list that are also common English words, such as "Cook", "Day", and "Lake", and the
///     check for whether one is used as a county. Mirrors the Java <c>CountyCommonWords</c>.
/// </summary>
internal static class CountyCommonWords
{
    // How far from a match to look, so that a long list or run of spaces costs no more than a short one.
    private const int Reach = 200;

    private const string Name = @"\p{Lu}(?>[\p{L}.']*)(?: \p{Lu}(?>[\p{L}.']*)){0,3}";
    private const string Separator = @"(?>\s*)(?:,?(?>\s*)(?<=[\s,])(?:and|or|&)\s|,)(?>\s*)";

    // "Cook County", "Union Parish", and "Cook, Lake, and Will counties".
    private static readonly Rx BeforeCounty = Pattern(
        $@"\G(?:{Separator}{Name}){{0,12}}(?>\s+)(?i:county|counties|parish|parishes)\b");

    // "Cook Co., Illinois". Without a state, "Co." is more often a company.
    private static readonly Rx BeforeCo = Pattern(@"\G\s+(?i:co)\b\.?");

    // "County of Cook", and "Counties of Cook and Lake".
    private static readonly Rx AfterCountyOf = Pattern(
        $@"\b(?i:county|counties|parish|parishes)(?>\s+)[Oo][Ff](?>\s+)(?:{Name}{Separator}){{0,12}}[(""']?\z");

    // "County: Cook", and "County Name: Cook".
    private static readonly Rx AfterLabel = Pattern(
        @"\b(?i:county|counties|parish|parishes)(?:(?>\s+)(?i:name))?(?>\s*)[:=](?>\s*)[(""']?\z");

    private static readonly HashSet<string> LocationWords =
        ["in", "from", "to", "near", "outside", "toward", "towards", "via"];

    private static readonly HashSet<string> StateAbbreviations =
    [
        "AL", "AK", "AZ", "AR", "CA", "CO", "CT", "DE", "DC", "FL", "GA", "HI", "ID",
        "IL", "IN", "IA", "KS", "KY", "LA", "ME", "MD", "MA", "MI", "MN", "MS", "MO",
        "MT", "NE", "NV", "NH", "NJ", "NM", "NY", "NC", "ND", "OH", "OK", "OR", "PA",
        "RI", "SC", "SD", "TN", "TX", "UT", "VT", "VA", "WA", "WV", "WI", "WY"
    ];

    private static readonly Lazy<HashSet<string>> States = new(() => CommonWords.Load("states.txt"));
    private static readonly Lazy<HashSet<string>> Words = new(() => CommonWords.Load("county-common-words.txt"));

    /// <summary>Whether a county name, in any case, is also a common word.</summary>
    public static bool IsCommonWord(string county) => Words.Value.Contains(county.ToLowerInvariant());

    /// <summary>
    ///     Whether the text at <c>[start, end)</c> begins with a capital letter and is used as a county: it follows a
    ///     location word, comes before a state, is named as a county, or is alone on its line or in its table cell.
    /// </summary>
    public static bool InLocationContext(string text, int start, int end)
    {
        if (start >= end || !char.IsUpper(text[start])) return false;

        try
        {
            return LocationWords.Contains(PreviousWord(text, start).ToLowerInvariant())
                   || FollowedByState(text, end)
                   || IsNamedAsCounty(text, start, end)
                   || IsAloneInCell(text, start, end);
        }
        catch (RegexMatchTimeoutException)
        {
            // Undecided, so it is redacted.
            return true;
        }
    }

    private static Rx Pattern(string pattern) => new(pattern, RegexOptions.CultureInvariant, RegexDefaults.MatchTimeout);

    /// <summary>The letters of the word before <paramref name="start" />, skipping whitespace and an opening mark.</summary>
    private static string PreviousWord(string text, int start)
    {
        var end = start;
        while (end > 0 && (char.IsWhiteSpace(text[end - 1]) || text[end - 1] is '(' or '"' or '\'')) end--;

        var begin = end;
        while (begin > 0 && char.IsLetter(text[begin - 1])) begin--;

        return text[begin..end];
    }

    /// <summary>Whether a comma and a state name or abbreviation come at <paramref name="end" />.</summary>
    private static bool FollowedByState(string text, int end)
    {
        if (end >= text.Length || text[end] != ',') return false;

        var begin = end + 1;
        while (begin < text.Length && char.IsWhiteSpace(text[begin])) begin++;

        // An abbreviation is two capitals ending the word: "PA", "PA.", but not "PAID".
        if (EndsWord(text, begin + 2) && StateAbbreviations.Contains(text.Substring(begin, 2))) return true;

        return States.Value.Any(state => EndsWord(text, begin + state.Length)
            && string.Compare(text, begin, state, 0, state.Length, StringComparison.OrdinalIgnoreCase) == 0);
    }

    private static bool EndsWord(string text, int end) =>
        end == text.Length || (end < text.Length && !char.IsLetter(text[end]));

    private static bool IsNamedAsCounty(string text, int start, int end)
    {
        var after = text.Substring(end, Math.Min(text.Length - end, Reach));
        if (BeforeCounty.IsMatch(after)) return true;

        var company = BeforeCo.Match(after);
        if (company.Success && FollowedByState(text, end + company.Length)) return true;

        var from = Math.Max(0, start - Reach);
        var before = text[from..start];
        return AfterCountyOf.IsMatch(before) || AfterLabel.IsMatch(before);
    }

    /// <summary>Whether the text is the only word on its line, or between tabs or vertical bars.</summary>
    private static bool IsAloneInCell(string text, int start, int end)
    {
        for (var i = start - 1; i >= 0 && !IsCellBreak(text[i]); i--)
            if (char.IsLetterOrDigit(text[i])) return false;

        for (var i = end; i < text.Length && !IsCellBreak(text[i]); i++)
            if (char.IsLetterOrDigit(text[i])) return false;

        return true;
    }

    private static bool IsCellBreak(char c) => c is '\t' or '|' or '\n' or '\r';
}
