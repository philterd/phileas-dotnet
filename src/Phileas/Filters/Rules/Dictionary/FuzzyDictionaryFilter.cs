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
///     Fuzzy dictionary filter. Reports exact matches and, when the sensitivity level allows, near matches
///     within a Levenshtein distance (HIGH: exact, MEDIUM: &lt;=1, LOW: &lt;=2). Mirrors the Java
///     <c>FuzzyDictionaryFilter</c>.
/// </summary>
public class FuzzyDictionaryFilter : AbstractDictionaryFilter
{
    private readonly SensitivityLevel _sensitivityLevel;
    private readonly Dictionary<string, Rx> _dictionary;
    private readonly int _maxNgrams;
    private readonly bool _requireCapitalization;

    /// <summary>Creates a fuzzy filter over the built-in dictionary for <paramref name="filterType" />.</summary>
    public FuzzyDictionaryFilter(FilterType filterType, FilterConfiguration configuration,
        SensitivityLevel sensitivityLevel, bool requireCapitalization)
        : base(filterType, configuration)
    {
        _sensitivityLevel = sensitivityLevel;
        _dictionary = LoadData(filterType);
        _maxNgrams = GetMaxNgrams();
        _requireCapitalization = requireCapitalization;
    }

    /// <summary>Creates a fuzzy filter over an explicit term set.</summary>
    public FuzzyDictionaryFilter(FilterType filterType, FilterConfiguration configuration,
        SensitivityLevel sensitivityLevel, IEnumerable<string> terms, bool requireCapitalization)
        : this(filterType, configuration, sensitivityLevel, terms, requireCapitalization, null)
    {
    }

    /// <summary>Creates a fuzzy filter over an explicit term set with an optional classification label.</summary>
    public FuzzyDictionaryFilter(FilterType filterType, FilterConfiguration configuration,
        SensitivityLevel sensitivityLevel, IEnumerable<string> terms, bool requireCapitalization,
        string? classification)
        : base(filterType, configuration)
    {
        Classification = classification;
        _sensitivityLevel = sensitivityLevel;
        _dictionary = LoadData(terms);
        _maxNgrams = GetMaxNgrams();
        _requireCapitalization = requireCapitalization;
    }

    /// <inheritdoc />
    public override Filtered Filter(PhileasPolicy policy, string context, int piece, string input)
    {
        var spans = new List<Span>();

        if (policy.Identifiers.HasFilter(FilterType))
        {
            var ngramsByLength = new Dictionary<int, List<(Position Position, string Ngram)>>();
            for (var x = 1; x <= _maxNgrams; x++) ngramsByLength[x] = GetNgramsOfLength(input, x);

            foreach (var (entry, pattern) in _dictionary)
            {
                // Every occurrence, not just the first: a term repeated in the document was reported
                // once and the rest were left in place. See philterd/phileas-dotnet#119.
                var covered = new List<Position>();
                foreach (Match match in pattern.Matches(input))
                {
                    if (_requireCapitalization && !char.IsUpper(input[match.Index])) continue;

                    // The document's own text, not the dictionary's spelling of it, so a span's text is
                    // what sits at its offsets. SetDictionaryFilter has always done this.
                    AddIfReplaced(spans, CreateSpan(input, match.Index, match.Index + match.Length, 1.0, context, piece,
                        match.Value, policy));
                    covered.Add(new Position(match.Index, match.Index + match.Length));
                }

                // The near-match scan runs whichever way the exact scan went. Gating it on the term
                // having no exact match anywhere meant a document holding a name both correctly and
                // misspelled kept the misspelling, which is the case fuzzy matching is for.
                if (_sensitivityLevel != SensitivityLevel.Off)
                {
                    var wordsInEntry = entry.Split(' ').Length;
                    if (!ngramsByLength.TryGetValue(wordsInEntry, out var ngrams)) continue;

                    foreach (var (position, ngram) in ngrams)
                    {
                        if (ngram.Length <= 2) continue;
                        if (_requireCapitalization && !char.IsUpper(ngram[0])) continue;

                        // An n-gram equal to the entry is also at distance 0, so without this the exact
                        // occurrences would each be reported twice. This filter does not drop
                        // overlapping spans, so nothing downstream would collapse them.
                        if (covered.Any(range => position.Start < range.End && range.Start < position.End))
                            continue;

                        var distance = Levenshtein.Distance(entry.ToLowerInvariant(),
                            NormalizeWhitespace(ngram).ToLowerInvariant());
                        if (_sensitivityLevel == SensitivityLevel.High && distance == 0)
                        {
                            AddIfReplaced(spans, CreateSpan(input, position.Start, position.End, 0.9, context, piece, ngram, policy));
                        }
                        else if (_sensitivityLevel == SensitivityLevel.Medium && distance <= 1)
                        {
                            AddIfReplaced(spans, CreateSpan(input, position.Start, position.End, 0.7, context, piece, ngram, policy));
                        }
                        else if (_sensitivityLevel == SensitivityLevel.Low && distance <= 2)
                        {
                            AddIfReplaced(spans, CreateSpan(input, position.Start, position.End, 0.5, context, piece, ngram, policy));
                        }
                    }
                }
            }
        }

        // Nothing downstream reads the ignored flag: IgnoredTermsPostFilter drops a span only when its
        // text equals an ignored term, which a match across a line break never does.
        spans.RemoveAll(span => span.Ignored);

        // Per-filter ignoredPatterns, ignored terms and the config.postFilters trailing-punctuation
        // rules all live here. Returning the spans directly meant none of them reached a dictionary
        // filter, while every regex filter honoured them. See philterd/phileas-dotnet#124.
        return new Filtered(context, piece, PostFilter(spans, input));
    }

    // An exact match whose strategies leave it unchanged still marks its position as covered, so the
    // near-match scan does not report the same text under a different condition.
    private static void AddIfReplaced(List<Span> spans, Span? span)
    {
        if (span != null) spans.Add(span);
    }

    // Null when no strategy's condition is satisfied, so the value is left unchanged.
    private Span? CreateSpan(string text, int characterStart, int characterEnd, double confidence, string context,
        int piece, string token, PhileasPolicy policy)
    {
        // The matched value, not the whole document: passing the input meant the check never fired and
        // every span came back not ignored.
        var ignored = IsIgnored(token) || IsIgnoredTerm(token);
        var window = GetWindow(text, characterStart, characterEnd);
        var replacement = GetReplacement(policy, context, token, window, confidence, Classification, null);
        if (replacement == null) return null;
        var span = Span.Make(characterStart, characterEnd, FilterType, context, confidence, token, replacement.Value,
            replacement.Salt, ignored, replacement.Applied, window, Priority, replacement.Color);
        span.Classification = Classification;
        span.Replacer = t => GetReplacement(policy, context, t, window, confidence, Classification, null,
            conditionToken: token);
        return span;
    }

    private int GetMaxNgrams()
    {
        var max = 0;
        foreach (var key in _dictionary.Keys)
        {
            var n = key.Split(' ').Length;
            if (n > max) max = n;
            if (n >= 20) break;
        }

        return max;
    }
}
