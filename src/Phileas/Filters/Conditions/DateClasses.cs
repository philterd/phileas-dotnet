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

using System.Text;
using Names = Phileas.Policy.Filters.Strategies.AbstractFilterStrategy;

namespace Phileas.Filters.Conditions;

/// <summary>
///     Decides whether a date is a birth date or a death date from the words around it, for
///     <c>token is "birthdate"</c>, <c>"deathdate"</c> and <c>"birthdate or deathdate"</c>. The cue words, the window
///     and the matching are Phileas for Java's (<c>AbstractFilterStrategy.isBirthdate</c>, <c>isDeathdate</c> and
///     <c>Filter.getWindow</c>), so both implementations give the same answer for the same text.
/// </summary>
internal static class DateClasses
{
    // Found anywhere in the window, even inside a longer word, as in Java.
    private static readonly string[] BirthCues =
        { "dob", "birthday", "birth day", "birthdate", "date of birth", "birth", "born", "born on" };

    private static readonly string[] DeathCues =
        { "deathdate", "death date", "death anniversary", "passed away", "died on", "died", "death" };

    /// <summary>Whether <paramref name="name" /> is a class this can decide.</summary>
    public static bool Supports(string name) =>
        name is Names.Birthdate or Names.Deathdate
            or Names.BirthdateOrDeathdate;

    /// <summary>Whether a date with these words around it is in the class.</summary>
    public static bool Matches(string name, string[] window)
    {
        var text = LettersAndSpaces(window);
        return name switch
        {
            Names.Birthdate => HasCue(text, BirthCues),
            Names.Deathdate => HasCue(text, DeathCues),
            Names.BirthdateOrDeathdate => HasCue(text, BirthCues) || HasCue(text, DeathCues),
            _ => throw new ArgumentException($"'{name}' is not a date class.", nameof(name))
        };
    }

    /// <summary>
    ///     The words from <paramref name="windowSize" /> before the match to as many after it, as Phileas for Java finds
    ///     them. <c>AbstractFilter.GetWindow</c> splits only at spaces, so it joins the words on either side of a line
    ///     break and a cue such as "passed away" would be missed there.
    /// </summary>
    public static string[] GetWindow(string text, int characterStart, int characterEnd, int windowSize)
    {
        var seen = 0;
        var start = characterStart;
        for (; start > 0 && seen <= windowSize; start--)
            if (start < text.Length && IsWhitespace(text[start])) seen++;
        // Java does not look at the first character, so a window that reached the start of the text begins there.
        start = seen <= windowSize ? 0 : start + 1;

        seen = 0;
        var end = characterEnd;
        for (; end < text.Length && seen <= windowSize; end++)
            if (IsWhitespace(text[end])) seen++;

        return text[start..end]
            .Split(AsciiWhitespace)
            .Select(WithoutPunctuation)
            .Where(word => word.Length > 0)
            .ToArray();
    }

    // Java splits the window with the regular expression \s, which is ASCII only.
    private static readonly char[] AsciiWhitespace = { ' ', '\t', '\n', '\v', '\f', '\r' };

    // Character.isWhitespace: unlike char.IsWhiteSpace, not the no-break spaces or U+0085, but the four separators
    // U+001C to U+001F.
    internal static bool IsWhitespace(char c) =>
        c is >= '\u001C' and <= '\u001F'
        || (char.IsWhiteSpace(c) && c is not ('\u0085' or '\u00A0' or '\u2007' or '\u202F'));

    // \p{Punct} in Java: the ASCII punctuation and symbols.
    private static string WithoutPunctuation(string word) =>
        string.Concat(word.Where(c => !(c is > ' ' and < '\u007F' && !char.IsAsciiLetterOrDigit(c))));

    private static string LettersAndSpaces(string[] window)
    {
        var text = new StringBuilder();
        foreach (var c in string.Join(' ', window))
            if (c == ' ' || char.IsAsciiLetter(c)) text.Append(char.ToLowerInvariant(c));
        return text.ToString();
    }

    private static bool HasCue(string text, string[] cues) =>
        cues.Any(cue => text.Contains(cue, StringComparison.Ordinal));
}
