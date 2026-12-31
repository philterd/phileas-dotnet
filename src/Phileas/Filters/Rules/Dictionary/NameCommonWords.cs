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
///     First names and surnames in the bundled lists that are also common English words, such as "Will", "Grant", and
///     "Brown", and the check for whether one is used as a name. Mirrors the Java <c>NameCommonWords</c>.
/// </summary>
internal static class NameCommonWords
{
    private static readonly HashSet<string> Titles =
    [
        "capt", "col", "doctor", "dr", "gen", "gov", "hon", "lt", "miss", "mr", "mrs", "ms", "mx", "prof", "professor",
        "pt", "rep", "rev", "sen", "sgt"
    ];

    private static readonly HashSet<string> Months =
    [
        "jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "sept", "oct", "nov", "dec", "january", "february",
        "march", "april", "june", "july", "august", "september", "october", "november", "december"
    ];

    // The shortest word in all capitals that is taken as a name across a comma, as in "SMITH, LONG".
    private const int MinNameBeforeComma = 4;

    // A line of the file is the word, and "name" when a capital letter is enough to take it as a name.
    private static readonly Lazy<Dictionary<string, bool>> FirstNames = new(() => Load("first-name-common-words.txt"));
    private static readonly Lazy<Dictionary<string, bool>> Surnames = new(() => Load("surname-common-words.txt"));

    // Bundled first names that are abbreviations in all capitals, such as "MI", unless a name is next to them.
    private static readonly HashSet<string> Abbreviations = ["ab", "ace", "asa", "mi"];

    // The bundled names that need no context: every surname, and each first name that is not a common word.
    private static readonly Lazy<HashSet<string>> ListedNames = new(() =>
    {
        var names = CommonWords.Load("first-names.txt");
        names.ExceptWith(FirstNames.Value.Keys);
        names.ExceptWith(Abbreviations);
        names.UnionWith(CommonWords.Load("surnames.txt"));
        return names;
    });

    /// <summary>
    ///     Whether the bundled first name or surname at <c>[start, end)</c> is used as a name. One that is not a common word always is.
    ///     A common word is when it begins with a capital letter and is usually a name when it does, such as "Smith";
    ///     follows a title; is alone on its line; in all capitals, is next to another word in all capitals or follows a
    ///     colon; or otherwise, does not begin a sentence, or comes before another capitalized word or a number.
    ///     A first name that is an abbreviation in all capitals must follow a title or be next to a bundled name.
    /// </summary>
    public static bool IsName(bool firstName, string text, int start, int end)
    {
        var word = text[start..end];
        var key = word.ToLowerInvariant();
        var abbreviation = firstName && IsCapitals(word) && Abbreviations.Contains(key);
        var common = (firstName ? FirstNames : Surnames).Value.TryGetValue(key, out var capitalIsEnough);

        if (!common && !abbreviation) return true;
        if (!char.IsUpper(word[0])) return false;
        if (FollowsTitle(text, start)) return true;
        if (abbreviation) return IsListedCapitals(WordBefore(text, start)) || IsListedCapitals(WordAfter(text, end));
        if (capitalIsEnough || IsAloneOnLine(text, start, end)) return true;

        if (IsCapitals(word))
            return IsCapitals(WordBefore(text, start)) || IsCapitals(WordAfter(text, end))
                   || IsNameAcrossComma(text, start, end) || FollowsColon(text, start);

        return !BeginsSentence(text, start) || IsBeforeName(text, end);
    }

    /// <summary>
    ///     Whether the text at <c>[start, end)</c> is a month beside a slash or comma and a number or another month, as in
    ///     "12/May/2026" and "June/July".
    /// </summary>
    public static bool IsMonthInDate(string text, int start, int end)
    {
        if (!IsMonth(text[start..end])) return false;
        if (start > 1 && text[start - 1] is '/' or ',' && (char.IsDigit(text[start - 2]) || IsMonth(WordEndingAt(text, start - 1))))
            return true;

        return end + 1 < text.Length && text[end] is '/' or ',' && (char.IsDigit(text[end + 1]) || IsMonth(WordStartingAt(text, end + 1)));
    }

    private static bool IsMonth(string word) => Months.Contains(word.ToLowerInvariant());

    private static Dictionary<string, bool> Load(string fileName) => CommonWords.Load(fileName)
        .Select(line => line.Split(' ')).ToDictionary(parts => parts[0], parts => parts.Length > 1);

    /// <summary>Whether a word has two or more letters, all of them capitals.</summary>
    private static bool IsCapitals(string word) =>
        word.Length > 1 && word == word.ToUpperInvariant() && word != word.ToLowerInvariant();

    private static bool IsCapitalized(string word) => word.Length > 0 && char.IsUpper(word[0]);

    private static bool IsListedCapitals(string word) => IsCapitals(word) && IsListedName(word);

    private static bool IsListedName(string word) => ListedNames.Value.Contains(word.ToLowerInvariant());

    /// <summary>
    ///     Whether what comes after <paramref name="end" /> makes the match a name: a capitalized word, an initial and a
    ///     period, a hyphen and a capital letter, a comma and a bundled name, or a number, as in a row of a table.
    /// </summary>
    private static bool IsBeforeName(string text, int end)
    {
        if (end < text.Length - 1 && text[end] == '-') return char.IsUpper(text[end + 1]);

        if (end < text.Length && text[end] == ',')
        {
            var word = WordAfterComma(text, end);
            return IsCapitalized(word) && IsListedName(word);
        }

        var begin = SkipSpace(text, end);
        if (begin > end && begin < text.Length && char.IsDigit(text[begin])) return true;

        var next = WordAfter(text, end);
        if (!IsCapitalized(next)) return false;
        if (next.Length == 1) return begin + 1 < text.Length && text[begin + 1] == '.';

        // In all capitals it can be an abbreviation, as in "Given ASA".
        return !IsCapitals(next) || IsListedName(next);
    }

    private static bool FollowsColon(string text, int start)
    {
        var before = SkipSpaceBack(text, start);
        return before > 0 && text[before - 1] == ':';
    }

    private static bool IsNameAcrossComma(string text, int start, int end)
    {
        var before = SkipSpaceBack(text, start);
        if (before > 0 && text[before - 1] == ',' && IsLongCapitals(WordEndingAt(text, before - 1))) return true;

        return end < text.Length && text[end] == ',' && IsLongCapitals(WordAfterComma(text, end));
    }

    private static bool IsLongCapitals(string word) => word.Length >= MinNameBeforeComma && IsCapitals(word);

    private static bool FollowsTitle(string text, int start)
    {
        var end = SkipSpaceBack(text, start);
        if (end == start) return false;
        if (end > 0 && text[end - 1] == '.') end--;
        return Titles.Contains(WordEndingAt(text, end).ToLowerInvariant());
    }

    /// <summary>Whether the line has no letters or digits other than the match, as in a list of names or a cell.</summary>
    private static bool IsAloneOnLine(string text, int start, int end)
    {
        for (var i = start - 1; i >= 0 && text[i] is not ('\n' or '\r'); i--)
            if (char.IsLetterOrDigit(text[i])) return false;

        for (var i = end; i < text.Length && text[i] is not ('\n' or '\r'); i++)
            if (char.IsLetterOrDigit(text[i])) return false;

        return true;
    }

    /// <summary>
    ///     Whether a word is the first in a sentence: at the start of the text, or after a blank line, a list bullet, or
    ///     a period, question mark, or exclamation point. A line break alone does not begin one, since text wraps.
    /// </summary>
    private static bool BeginsSentence(string text, int start)
    {
        var lineBreaks = 0;
        for (var i = start - 1; i >= 0; i--)
        {
            var c = text[i];
            if (c == '\n')
            {
                if (++lineBreaks > 1) return true;
            }
            else if (c == '.')
            {
                // Not after an initial or "e.g.", as in "J. Brown".
                return WordEndingAt(text, i).Length != 1;
            }
            else if (c is '!' or '?')
            {
                return true;
            }
            else if (char.IsLetterOrDigit(c) || c is ',' or ':' or ';')
            {
                return false;
            }
            // Anything else is whitespace, a quotation mark, a bracket, or a bullet.
        }

        return true;
    }

    /// <summary>The word after <paramref name="end" />, with only whitespace between them and no blank line, or "".</summary>
    private static string WordAfter(string text, int end)
    {
        var begin = SkipSpace(text, end);
        return begin == end ? "" : WordStartingAt(text, begin);
    }

    /// <summary>The word after the comma at <paramref name="comma" />, with or without whitespace between them.</summary>
    private static string WordAfterComma(string text, int comma) => WordStartingAt(text, SkipSpace(text, comma + 1));

    private static string WordStartingAt(string text, int begin)
    {
        var finish = begin;
        while (finish < text.Length && IsWordCharacter(text, finish)) finish++;
        return text[begin..finish];
    }

    /// <summary>The word before <paramref name="start" />, with only whitespace between them and no blank line, or "".</summary>
    private static string WordBefore(string text, int start)
    {
        var end = SkipSpaceBack(text, start);
        return end == start ? "" : WordEndingAt(text, end);
    }

    private static string WordEndingAt(string text, int end)
    {
        var begin = end;
        while (begin > 0 && IsWordCharacter(text, begin - 1)) begin--;
        return text[begin..end];
    }

    /// <summary>The end of the whitespace at <paramref name="from" />, or <paramref name="from" /> if it has a blank line.</summary>
    private static int SkipSpace(string text, int from)
    {
        var lineBreaks = 0;
        var i = from;
        for (; i < text.Length && char.IsWhiteSpace(text[i]); i++)
            if (text[i] == '\n' && ++lineBreaks > 1) return from;
        return i;
    }

    /// <summary>The start of the whitespace ending at <paramref name="from" />, or <paramref name="from" /> if it has a blank line.</summary>
    private static int SkipSpaceBack(string text, int from)
    {
        var lineBreaks = 0;
        var i = from;
        for (; i > 0 && char.IsWhiteSpace(text[i - 1]); i--)
            if (text[i - 1] == '\n' && ++lineBreaks > 1) return from;
        return i;
    }

    /// <summary>A letter, or an apostrophe between two letters, as in "O'Brien".</summary>
    private static bool IsWordCharacter(string text, int i) =>
        char.IsLetter(text[i]) || (text[i] is '\'' or '\u2019' && i > 0 && i < text.Length - 1
                                   && char.IsLetter(text[i - 1]) && char.IsLetter(text[i + 1]));
}
