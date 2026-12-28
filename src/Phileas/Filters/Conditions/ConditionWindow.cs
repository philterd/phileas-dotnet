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

namespace Phileas.Filters.Conditions;

/// <summary>
///     The words around a match, as Phileas for Java's <c>Filter.getWindow</c> finds them, for the conditions decided
///     from them. <c>AbstractFilter.GetWindow</c> splits only at spaces, so it joins the words on either side of a line
///     break and a cue such as "passed away" would be missed there.
/// </summary>
internal static class ConditionWindow
{
    // Java splits the window with the regular expression \s, which is ASCII only.
    private static readonly char[] AsciiWhitespace = { ' ', '\t', '\n', '\v', '\f', '\r' };

    /// <summary>The words from <paramref name="windowSize" /> before the match to as many after it.</summary>
    public static string[] Around(string text, int characterStart, int characterEnd, int windowSize)
    {
        var seen = 0;
        var start = characterStart;
        for (; start > 0 && seen <= windowSize; start--)
            if (start < text.Length && IsWhitespace(text[start])) seen++;
        // Java does not look at the first character, so a window that reached the start of the text begins there.
        start = seen <= windowSize ? 0 : start + 1;

        return Words(text[start..End(text, characterEnd, windowSize)]);
    }

    /// <summary>The match's own words and <paramref name="windowSize" /> after it.</summary>
    public static string[] From(string text, int characterStart, int characterEnd, int windowSize) =>
        Words(text[characterStart..End(text, characterEnd, windowSize)]);

    /// <summary>The words of <paramref name="text" /> without their punctuation.</summary>
    public static string[] Words(string text) =>
        text.Split(AsciiWhitespace).Select(WithoutPunctuation).Where(word => word.Length > 0).ToArray();

    private static int End(string text, int end, int windowSize)
    {
        for (var seen = 0; end < text.Length && seen <= windowSize; end++)
            if (IsWhitespace(text[end])) seen++;
        return end;
    }

    // Character.isWhitespace: unlike char.IsWhiteSpace, not the no-break spaces or U+0085, but the four separators
    // U+001C to U+001F.
    internal static bool IsWhitespace(char c) =>
        c is >= '\u001C' and <= '\u001F'
        || (char.IsWhiteSpace(c) && c is not ('\u0085' or '\u00A0' or '\u2007' or '\u202F'));

    // \p{Punct} in Java: the ASCII punctuation and symbols.
    private static string WithoutPunctuation(string word) =>
        string.Concat(word.Where(c => !(c is > ' ' and < '\u007F' && !char.IsAsciiLetterOrDigit(c))));
}
