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

using Phileas.Filters.Conditions;
using Phileas.Model;

namespace Phileas.Filters.Rules.Regex;

/// <summary>
///     Cue words that a value must follow to count, such as <c>Member ID</c> before a member ID. A cue word
///     matches case-insensitively as a whole word, a multi-word cue word as a phrase, and may be followed by
///     punctuation such as <c>:</c> or <c>#</c>. It must lie within the given number of tokens before the
///     value. Shared by every filter whose values count only after a cue word, as in the Java
///     <c>CueWords</c>, whose matching this mirrors.
/// </summary>
internal sealed class CueWords
{
    private readonly List<string[]> _cueWords = new();

    /// <summary>Creates the cue words a filter looks for.</summary>
    /// <param name="defaults">The filter's default cue words.</param>
    /// <param name="additional">
    ///     Cue words from the policy, or <see langword="null" />. A blank entry holds no token and is
    ///     skipped here; refusing one is the caller's check, as it knows which filter the policy set it on.
    /// </param>
    /// <param name="useDefaults">Whether the default cue words are used along with the additional ones.</param>
    public CueWords(IEnumerable<string> defaults, IEnumerable<string?>? additional, bool useDefaults)
    {
        var all = new HashSet<string>(StringComparer.Ordinal);
        var ordered = new List<string>();

        void Add(string? cueWord)
        {
            if (cueWord != null && all.Add(cueWord))
                ordered.Add(cueWord);
        }

        if (useDefaults)
            foreach (var cueWord in defaults)
                Add(cueWord);

        if (additional != null)
            foreach (var cueWord in additional)
                Add(cueWord);

        foreach (var cueWord in ordered)
        {
            var tokens = Tokens(cueWord, 0).Select(token => token.Text).ToArray();
            if (tokens.Length == 0)
                continue;

            // Punctuation ending the cue word is optional in the text, so "serial no." also matches
            // "Serial No:" and "Serial No". A cue word that is only punctuation, such as "#", keeps it.
            tokens[^1] = StripTrailingPunctuation(tokens[^1]);
            _cueWords.Add(tokens);
        }
    }

    private readonly record struct Token(string Text, int Start, int End);

    /// <summary>Whether a cue word lies within the given number of tokens before a position in the text.</summary>
    /// <param name="input">The text.</param>
    /// <param name="position">The start of the value.</param>
    /// <param name="windowSize">The number of tokens before the value to look in.</param>
    /// <returns><see langword="true" /> if a cue word is there.</returns>
    public bool Precede(string input, int position, int windowSize) => Nearest(input, position, windowSize) != null;

    /// <summary>The cue word nearest before a position in the text, within the given number of tokens.</summary>
    /// <param name="input">The text.</param>
    /// <param name="position">The start of the value.</param>
    /// <param name="windowSize">The number of tokens before the value to look in.</param>
    /// <returns>The nearest cue word, or <see langword="null" /> if none is there.</returns>
    public Cue? Nearest(string input, int position, int windowSize)
    {
        if (windowSize <= 0)
            return null;

        var before = LastTokens(input, position, windowSize);
        Cue? nearest = null;

        foreach (var cueWord in _cueWords)
        {
            for (var start = 0; start + cueWord.Length <= before.Count; start++)
            {
                if (!MatchesAt(before, start, cueWord))
                    continue;

                var cue = new Cue(before[start].Start, before[start + cueWord.Length - 1].End);
                if (nearest == null || cue.IsNearerThan(nearest.Value))
                    nearest = cue;
            }
        }

        return nearest;
    }

    private static bool MatchesAt(List<Token> tokens, int start, string[] cueWord)
    {
        for (var i = 0; i < cueWord.Length; i++)
        {
            var token = tokens[start + i].Text;

            // Opening punctuation, as in "(Member", may come before the cue word.
            if (i == 0)
                token = StripLeadingPunctuation(token);

            if (i == cueWord.Length - 1)
            {
                // The last word may be followed by punctuation, but not by a letter or digit, so "SN"
                // matches "SN:" and not "SNOW".
                if (!token.StartsWith(cueWord[i], StringComparison.Ordinal)
                    || !IsPunctuation(token[cueWord[i].Length..]))
                    return false;
            }
            else if (!string.Equals(token, cueWord[i], StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    // The last tokens before the position, at most windowSize of them, lower-cased, with their offsets.
    private static List<Token> LastTokens(string input, int position, int windowSize)
    {
        // Enough text to hold windowSize tokens: walk back over that many runs of non-whitespace. A no-break space
        // does not end a run here, as it does not end a token, or the walk would stop before the window is full.
        var start = position;
        var seen = 0;
        while (start > 0 && seen <= windowSize)
        {
            start--;
            if (ConditionWindow.IsWhitespace(input[start]) && start + 1 < position
                                                   && !ConditionWindow.IsWhitespace(input[start + 1]))
                seen++;
        }

        var tokens = Tokens(input[start..position], start);
        return tokens.Count <= windowSize ? tokens : tokens.GetRange(tokens.Count - windowSize, windowSize);
    }

    // A token is a run of non-whitespace, except that '#' starts a new one, so "Member#:" is "Member" and
    // "#:", which matches the cue word "member #". Whitespace here is the Java pattern's \s, as in Phileas for
    // Java, so the same text tokenizes the same way in both.
    private static List<Token> Tokens(string text, int offset)
    {
        var tokens = new List<Token>();
        var i = 0;

        while (i < text.Length)
        {
            if (IsSpace(text[i]))
            {
                i++;
                continue;
            }

            var start = i;
            if (text[i] == '#')
            {
                i++;
                while (i < text.Length && !IsSpace(text[i]))
                    i++;
            }
            else
            {
                while (i < text.Length && !IsSpace(text[i]) && text[i] != '#')
                    i++;
            }

            // Each token is lower-cased on its own, since lower-casing can change the text's length.
            tokens.Add(new Token(text[start..i].ToLowerInvariant(), offset + start, offset + i));
        }

        return tokens;
    }

    private static bool IsSpace(char c) => c is ' ' or '\t' or '\n' or '\v' or '\f' or '\r';

    private static string StripLeadingPunctuation(string token)
    {
        var i = 0;
        while (i < token.Length && !char.IsLetterOrDigit(token[i]) && token[i] != '#')
            i++;

        return token[i..];
    }

    private static string StripTrailingPunctuation(string token)
    {
        var end = token.Length;
        while (end > 0 && !char.IsLetterOrDigit(token[end - 1]))
            end--;

        return end == 0 ? token : token[..end];
    }

    private static bool IsPunctuation(string text) => !text.Any(char.IsLetterOrDigit);

    /// <inheritdoc />
    public override string ToString() =>
        "[" + string.Join(", ", _cueWords.Select(words => string.Join(" ", words))) + "]";
}
