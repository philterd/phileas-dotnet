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

namespace Phileas.Filters.Rules.Dictionary;

/// <summary>
///     City names in the bundled list that are also common English words, such as "Call", "Hope", and "Phoenix", and the
///     check for whether one is used as a city. Mirrors the Java <c>CityCommonWords</c>.
/// </summary>
internal static class CityCommonWords
{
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
    private static readonly Lazy<HashSet<string>> Words = new(() => CommonWords.Load("city-common-words.txt"));

    /// <summary>Whether a city name, in any case, is also a common word.</summary>
    public static bool IsCommonWord(string city) => Words.Value.Contains(city.ToLowerInvariant());

    /// <summary>
    ///     Whether the text at <c>[start, end)</c> begins with a capital letter, and follows a location word or comes
    ///     before a comma and a state.
    /// </summary>
    public static bool InLocationContext(string text, int start, int end) =>
        start < end && char.IsUpper(text[start])
        && (LocationWords.Contains(PreviousWord(text, start).ToLowerInvariant()) || FollowedByState(text, end));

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
    public static bool FollowedByState(string text, int end)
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
}
