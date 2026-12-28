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
using Phileas.Services.Validators;
using PhileasPolicy = Phileas.Policy.Policy;

namespace Phileas.Filters.Rules.Regex.RegexFilters;

/// <summary>Detects custom identifiers matching a user-supplied regex. Mirrors the Java <c>IdentifierFilter</c>.</summary>
public class IdentifierFilter : RegexFilter
{
    private readonly Analyzer _analyzer;
    private readonly ISpanValidator? _validator;

    // The cue words a value must follow, or null to keep every match.
    private readonly CueWords? _cueWords;

    /// <summary>Creates an identifier filter for the given pattern, classification, case sensitivity and capture group.</summary>
    /// <param name="configuration">The filter configuration.</param>
    /// <param name="classification">The classification label applied to matches.</param>
    /// <param name="regex">The user-supplied regular expression.</param>
    /// <param name="caseSensitive">Whether matching is case-sensitive.</param>
    /// <param name="groupNumber">The capture-group number whose match forms the span (0 = whole match).</param>
    /// <param name="validator">
    ///     An optional post-match validator. When supplied, a match is kept only if it passes; when
    ///     <see langword="null" />, every match is kept (behavior unchanged).
    /// </param>
    /// <param name="cueWords">
    ///     The cue words a value must follow within the window to be identified, or <see langword="null" />
    ///     to identify every match of the pattern.
    /// </param>
    /// <exception cref="ArgumentException">The cue words are empty or one is blank.</exception>
    public IdentifierFilter(FilterConfiguration configuration, string classification, string regex,
        bool caseSensitive, int groupNumber, ISpanValidator? validator = null,
        IReadOnlyList<string?>? cueWords = null)
        : base(FilterType.Identifier, configuration)
    {
        _validator = validator;
        _cueWords = cueWords == null ? null : CueWordsFor(classification, cueWords);

        var options = caseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase;
        // The pattern is user-supplied, so bound its match time by the configured regex budget: a
        // catastrophic pattern is aborted (yielding no spans) rather than stalling filtering.
        var pattern = new System.Text.RegularExpressions.Regex(regex, options,
            TimeSpan.FromMilliseconds(configuration.RegexTimeoutMs));
        var filterPattern = new FilterPattern.Builder()
            .WithPattern(pattern)
            .WithInitialConfidence(0.90)
            .WithClassification(classification)
            .WithGroupNumber(groupNumber)
            .Build();
        _analyzer = new Analyzer(filterPattern);
    }

    /// <inheritdoc />
    public override Filtered Filter(PhileasPolicy policy, string context, int piece, string input)
    {
        var spans = FindSpans(policy, _analyzer, input, context, piece);

        if (_cueWords != null)
            foreach (var span in spans)
            {
                span.Cue = _cueWords.Nearest(input, span.CharacterStart, WindowSize);
                // Every custom identifier has the same filter type, so the filter tells them apart when
                // overlapping spans are resolved by which cue word is nearer.
                span.CueSource = this;
            }

        // With a validator, a match is kept only if it passes, so a generic identifier can reject
        // format-valid but invalid values. With no validator, every match is kept.
        if (_validator != null)
            spans = spans.Where(span => _validator.Validate(span)).ToList();

        // Trimmed last, so the validator sees the whole match, as in Phileas for Java. See #290.
        return new Filtered(context, piece, PostFilter(spans, input));
    }

    // A match counts only after a cue word. The window ends where the span starts, which is the capture
    // group's start when groupNumber is set, so a cue word inside the match before the group counts.
    private protected override bool Accepts(string input, int characterStart, int characterEnd,
        FilterPattern filterPattern) =>
        _cueWords == null || _cueWords.Nearest(input, characterStart, WindowSize) != null;

    private static CueWords CueWordsFor(string classification, IReadOnlyList<string?> cueWords)
    {
        if (cueWords.Count == 0 || cueWords.Any(IsBlank))
            throw new ArgumentException("The identifier filter for " + classification + " has "
                                        + (cueWords.Count == 0 ? "an empty list of cueWords" : "a blank cue word")
                                        + ", which no value could follow.");

        return new CueWords([], cueWords, false);
    }

    // The characters the PhiSQL compilers count as whitespace.
    private static bool IsBlank(string? cueWord) =>
        cueWord == null || cueWord.All(c => char.IsWhiteSpace(c) || c is >= '\u001c' and <= '\u001f');
}
