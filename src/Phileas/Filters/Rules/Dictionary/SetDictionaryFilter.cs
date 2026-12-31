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
using Rx = System.Text.RegularExpressions.Regex;
using Phileas.Model;
using PhileasPolicy = Phileas.Policy.Policy;

namespace Phileas.Filters.Rules.Dictionary;

/// <summary>
///     Exact (case-insensitive) dictionary filter. Matches whitespace n-grams of the input against a term
///     set, tolerating leading/trailing punctuation on a token, then for terms that punctuation joins to other text.
/// </summary>
public class SetDictionaryFilter : AbstractDictionaryFilter
{
    private readonly HashSet<string> _lowerCaseTerms = new();
    // The lengths of the terms of each number of words, longest first.
    private readonly Dictionary<int, int[]> _termLengths = new();
    private readonly bool _bundled;
    private int _maxNgramSize;

    /// <summary>Creates a filter whose terms are the built-in dictionary for <paramref name="filterType" />.</summary>
    public SetDictionaryFilter(FilterType filterType, FilterConfiguration configuration)
        : base(filterType, configuration)
    {
        _bundled = true;
        Init(LoadData(filterType).Keys);
    }

    /// <summary>Creates a filter from an explicit term set with an optional classification label.</summary>
    public SetDictionaryFilter(FilterType filterType, FilterConfiguration configuration, IEnumerable<string> terms,
        string? classification)
        : base(filterType, configuration)
    {
        Classification = classification;
        Init(terms);
    }

    private void Init(IEnumerable<string> terms)
    {
        foreach (var term in terms)
        {
            var split = Rx.Split(term, @"\s", RegexOptions.None, RegexDefaults.MatchTimeout);
            if (split.Length > _maxNgramSize) _maxNgramSize = split.Length;
            _lowerCaseTerms.Add(NormalizeWhitespace(term).ToLowerInvariant());
        }

        foreach (var group in _lowerCaseTerms.Where(term => term.Length > 0).GroupBy(term => term.Count(c => c == ' ') + 1))
            _termLengths[group.Key] = group.Select(term => term.Length).Distinct().OrderDescending().ToArray();
    }

    /// <inheritdoc />
    public override Filtered Filter(PhileasPolicy policy, string context, int piece, string input)
    {
        var spans = new List<Span>();
        var boundaries = new JoinedTermBoundaries(input, _bundled);

        foreach (var (position, ngram) in GetNgramsUpToLength(input, _maxNgramSize))
        {
            var begin = 0;
            var end = ngram.Length;
            // A multi-word n-gram keeps the document's own separators, so one broken across a line
            // still compares equal to the term written with spaces.
            var matched = _lowerCaseTerms.Contains(NormalizeWhitespace(ngram).ToLowerInvariant());

            if (!matched)
            {
                while (begin < end && !char.IsLetterOrDigit(ngram[begin])) begin++;
                while (end > begin && !char.IsLetterOrDigit(ngram[end - 1])) end--;
                if (begin != 0 || end != ngram.Length)
                {
                    matched = _lowerCaseTerms.Contains(
                        NormalizeWhitespace(ngram.Substring(begin, end - begin)).ToLowerInvariant());
                }
            }

            if (matched)
            {
                AddSpan(spans, policy, context, input, position.Start + begin, position.Start + end);
                continue;
            }

            // Tried last, so a term that contains punctuation, such as "Smith-Jones", matches whole.
            foreach (var joined in FindJoinedTerms(ngram, position.Start, boundaries))
                if (!_bundled || !NameCommonWords.IsMonthInDate(input, joined.Start, joined.End))
                    AddSpan(spans, policy, context, input, joined.Start, joined.End);
        }

        // Nothing downstream reads the ignored flag: IgnoredTermsPostFilter drops a span only when its
        // text equals an ignored term, which a match across a line break never does.
        spans.RemoveAll(span => span.Ignored);

        // Per-filter ignoredPatterns, ignored terms and the config.postFilters trailing-punctuation
        // rules all live here. Returning the spans directly meant none of them reached a dictionary
        // filter, while every regex filter honoured them. See philterd/phileas-dotnet#124.
        return new Filtered(context, piece, PostFilter(spans, input));
    }

    /// <summary>
    ///     The terms in an n-gram that punctuation joins to other text, as in "Name:Smith" and "Smith/Jones". A term
    ///     starts in the first word of the n-gram and ends in the last. The longest is taken where several start.
    /// </summary>
    private IEnumerable<Position> FindJoinedTerms(string ngram, int offset, JoinedTermBoundaries boundaries)
    {
        // Only whitespace between the first and last words is collapsed, so an index in the first word is the same in
        // both texts, and one in the last word is the same distance from the end.
        var normalized = NormalizeWhitespace(ngram);
        var collapsed = ngram.Length - normalized.Length;
        var firstSpace = normalized.IndexOf(' ');
        var firstWordEnd = firstSpace < 0 ? normalized.Length : firstSpace;
        var lastWordStart = normalized.LastIndexOf(' ') + 1;
        var words = firstSpace < 0 ? 1 : normalized.Count(c => c == ' ') + 1;
        if (!_termLengths.TryGetValue(words, out var lengths)) yield break;

        for (var start = 0; start < firstWordEnd; start++)
        {
            if (!boundaries.CanStart(offset + start)) continue;

            foreach (var length in lengths)
            {
                var end = start + length;
                if (end > normalized.Length || end <= lastWordStart || !boundaries.CanEnd(offset + end + collapsed)) continue;
                if (!_lowerCaseTerms.Contains(normalized.Substring(start, length).ToLowerInvariant())) continue;

                yield return new Position(offset + start, offset + end + collapsed);
                start = end - 1;
                break;
            }
        }
    }

    private void AddSpan(List<Span> spans, PhileasPolicy policy, string context, string input, int characterStart,
        int characterEnd)
    {
        var originalToken = input[characterStart..characterEnd];
        if (_bundled && !IsUsedAsEntry(originalToken, input, characterStart, characterEnd)) return;

        var isIgnored = IsIgnoredTerm(originalToken);
        const double confidence = 1.0;
        var window = GetWindow(input, characterStart, characterEnd);
        var replacement = GetReplacement(policy, context, originalToken, window, confidence, Classification, null);
        if (replacement == null) return; // no strategy's condition was satisfied: leave it

        var span = Span.Make(characterStart, characterEnd, FilterType, context, confidence, originalToken,
            replacement.Value, replacement.Salt, isIgnored, replacement.Applied, window, Priority,
            replacement.Color);
        span.Classification = Classification;
        span.Replacer = token => GetReplacement(policy, context, token, window, confidence, Classification, null,
            conditionToken: originalToken);
        spans.Add(span);
    }
}
