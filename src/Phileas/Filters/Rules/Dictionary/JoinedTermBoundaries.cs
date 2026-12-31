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

namespace Phileas.Filters.Rules.Dictionary;

/// <summary>
///     Where a dictionary term can start and end when punctuation joins it to other text. A letter, digit, or
///     underscore beside a term always prevents a match. For a policy's own terms, any other character is a boundary.
///     The bundled lists hold many ordinary words, so for them the punctuation must include one of <c>: , ; /</c>, and
///     a web address or file path is not divided.
/// </summary>
internal sealed class JoinedTermBoundaries
{
    private readonly bool[] _starts;
    private readonly bool[] _ends;

    public JoinedTermBoundaries(string text, bool bundled)
    {
        _starts = new bool[text.Length + 1];
        _ends = new bool[text.Length + 1];

        var i = 0;
        while (i < text.Length)
        {
            while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
            var start = i;
            while (i < text.Length && !char.IsWhiteSpace(text[i])) i++;
            if (i > start) AddToken(text, start, i, bundled);
        }
    }

    public bool CanStart(int index) => _starts[index];

    public bool CanEnd(int index) => _ends[index];

    private void AddToken(string text, int start, int end, bool bundled)
    {
        var divides = new bool[end - start];
        if (bundled) MarkSeparators(text.AsSpan(start, end - start), divides);
        else Array.Fill(divides, true);

        // Whether the punctuation passed since the last word character is a boundary. The edge of the token is one.
        var open = true;
        for (var i = start; i < end; i++)
        {
            _starts[i] = open && (i == start || !IsWordCharacter(text[i - 1]));
            open = !IsWordCharacter(text[i]) && (open || divides[i - start]);
        }

        open = true;
        for (var i = end; i > start; i--)
        {
            _ends[i] = open && (i == end || !IsWordCharacter(text[i]));
            open = !IsWordCharacter(text[i - 1]) && (open || divides[i - 1 - start]);
        }
    }

    // A row of a CSV file or a JSON object can be one token, so each of its values is checked for an address alone.
    private static void MarkSeparators(ReadOnlySpan<char> token, bool[] divides)
    {
        var start = 0;
        for (var i = 0; i <= token.Length; i++)
        {
            if (i < token.Length && token[i] is not (',' or ';' or '"')) continue;

            if (i < token.Length) divides[i] = token[i] != '"';
            if (!IsAddressOrPath(token, start, i))
                for (var k = start; k < i; k++) divides[k] = token[k] is ':' or '/';
            start = i + 1;
        }
    }

    // A combining mark belongs to the letter before it.
    private static bool IsWordCharacter(char c) => char.IsLetterOrDigit(c) || c == '_' || char.GetUnicodeCategory(c)
        is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;

    /// <summary>
    ///     Whether <c>[start, end)</c> looks like a web address or file path: it has a backslash, a slash that begins a
    ///     path, as in "/home" and "https://", or a slash along with a period before a lowercase letter or digit, as in
    ///     "example.com/a" but not "Dr.Smith/Jones".
    /// </summary>
    private static bool IsAddressOrPath(ReadOnlySpan<char> token, int start, int end)
    {
        var value = token[start..end];
        if (value.Contains('\\')) return true;
        if (!value.Contains('/')) return false;

        // Whether the punctuation passed since the last word character is at the start of the token or has a separator.
        var beginsPath = start == 0 || (start > 1 && token[start - 1] == '"' && !IsWordCharacter(token[start - 2]))
                         || (start == 1 && token[0] == '"') || token[start - 1] is ',' or ';';
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            var next = i + 1 < value.Length ? value[i + 1] : ' ';
            if (c == '/' && beginsPath && (IsWordCharacter(next) || next == '/')) return true;
            if (c == '.' && i > 0 && char.IsLetterOrDigit(value[i - 1]) && (char.IsLower(next) || char.IsDigit(next))) return true;

            beginsPath = !IsWordCharacter(c) && (beginsPath || c is ':' or '=');
        }

        return false;
    }
}
