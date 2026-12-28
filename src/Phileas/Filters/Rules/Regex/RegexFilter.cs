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
using Phileas.Filters.Conditions;
using Phileas.Model;

namespace Phileas.Filters.Rules.Regex;

/// <summary>
///     Abstract base for filters that use regular-expression patterns to detect entities.
///     Delegates pattern matching to an <see cref="Phileas.Filters.Analyzer" /> and exposes a
///     <see cref="FindSpans" /> helper that handles match extraction, ignore checking, windowing,
///     and replacement computation.
/// </summary>
public abstract class RegexFilter : RulesFilter
{
    /// <summary>
    ///     Initializes the regex filter with the given type and configuration.
    /// </summary>
    /// <param name="filterType">The entity type handled by this filter.</param>
    /// <param name="configuration">Runtime filter configuration.</param>
    protected RegexFilter(FilterType filterType, FilterConfiguration configuration)
        : base(filterType, configuration)
    {
    }

    /// <summary>Gets or sets the <see cref="Phileas.Filters.Analyzer" /> that holds the patterns for this filter.</summary>
    protected Analyzer? Analyzer { get; set; }

    /// <summary>
    ///     Runs the <paramref name="analyzer" /> patterns against <paramref name="input" /> and returns
    ///     a list of <see cref="Span" /> objects for all accepted matches.
    /// </summary>
    /// <param name="policy">The active policy (used to check whether the filter is enabled and for replacement decisions).</param>
    /// <param name="analyzer">The <see cref="Phileas.Filters.Analyzer" /> containing the patterns to run.</param>
    /// <param name="input">The plain-text string to search.</param>
    /// <param name="context">The context identifier.</param>
    /// <param name="piece">Zero-based piece index within a multi-part document.</param>
    /// <returns>A list of <see cref="Span" /> objects describing each accepted match.</returns>
    protected IList<Span> FindSpans(Policy.Policy policy, Analyzer analyzer, string input, string context, int piece)
    {
        var spans = new List<Span>();

        if (!policy.Identifiers.HasFilter(FilterType)) return spans;

        foreach (var filterPattern in analyzer.FilterPatterns)
        {
            // MatchCollection is lazy, so materialize it under the pattern's match budget: a pattern
            // that exceeds its timeout is abandoned rather than stalling filtering. It contributes no
            // spans, which is indistinguishable from a clean miss, so the timeout is recorded and
            // surfaced on the result instead of being swallowed here.
            List<Match> matches;
            try
            {
                matches = CompiledRegex.Run(filterPattern.GetPattern(RegexTimeout), regex => regex.Matches(input).ToList());
            }
            catch (RegexMatchTimeoutException)
            {
                RecordRegexTimeout($"{FilterType} pattern '{filterPattern.Pattern}'");
                continue;
            }

            var parts = matches
                .Select(match => filterPattern.GroupNumber > 0 && match.Groups.Count > filterPattern.GroupNumber
                    ? match.Groups[filterPattern.GroupNumber]
                    : (Capture)match)
                .SelectMany(match => Parts(filterPattern, input, match.Index, match.Index + match.Length));

            foreach (var (matchStart, matchEnd) in parts)
            {
                var matchText = input[matchStart..matchEnd];

                if (string.IsNullOrWhiteSpace(matchText)) continue;
                if (!Accepts(input, matchStart, matchEnd, filterPattern)) continue;
                var ignored = IsIgnored(matchText);
                if (ignored && !FindsUnchangedValues) continue;
                if (Span.DoesSpanExist(matchStart, matchEnd, spans)) continue;

                var window = GetWindow(input, matchStart, matchEnd);
                var confidence = ApplyContextualTerms(analyzer.ContextualTerms,
                    ApplyConfidenceModifiers(filterPattern, input, matchStart, matchEnd), input, matchStart, matchEnd);

                // Only a date class, as in 'token is "birthdate"', and the unit of an age, as in "aged 18 months", are
                // decided from the surrounding words. An age's words start at the match, so the unit after an earlier
                // "aged 18" is not read.
                var conditionWindow = Strategies.All(strategy => string.IsNullOrEmpty(strategy.Condition))
                    ? null
                    : FilterType switch
                    {
                        FilterType.Date => ConditionWindow.Around(input, matchStart, matchEnd, WindowSize),
                        FilterType.Age => ConditionWindow.From(input, matchStart, matchEnd, WindowSize),
                        _ => null
                    };

                var replacement = ignored
                    ? null
                    : GetReplacement(policy, context, matchText, window, confidence,
                        filterPattern.Classification ?? Classification, filterPattern, conditionWindow);
                if (replacement == null) // no strategy's condition was satisfied: leave it
                {
                    if (FindsUnchangedValues)
                        spans.Add(Span.Make(matchStart, matchEnd, FilterType, context, confidence, matchText,
                            matchText, "", true, false, window, Priority));
                    continue;
                }

                var span = Span.Make(
                    matchStart, matchEnd,
                    FilterType, context, confidence, matchText,
                    replacement.Value, replacement.Salt,
                    false, replacement.Applied,
                    window, Priority, replacement.Color);
                span.AlwaysValid = filterPattern.AlwaysValid;
                span.Classification = filterPattern.Classification ?? Classification;
                span.Pattern = filterPattern.Format;
                span.Replacer = token => GetReplacement(policy, context, token, window, confidence,
                    filterPattern.Classification ?? Classification, filterPattern, conditionWindow, matchText);

                spans.Add(span);
            }
        }

        return spans;
    }

    // Whether FindSpans also returns, as ignored spans, the values that are ignored or whose conditions are not met. A
    // filter that compares its values with one another needs them, and drops them itself.
    private protected virtual bool FindsUnchangedValues => false;

    /// <summary>
    ///     Whether a match counts, decided from the text around it before any replacement is made for it.
    ///     Every match counts by default. A filter whose values count only after a cue word overrides this,
    ///     as in Phileas for Java's <c>RulesFilter.accepts</c>.
    /// </summary>
    /// <param name="input">The text being filtered.</param>
    /// <param name="characterStart">Where the match, or its capture group, starts.</param>
    /// <param name="characterEnd">Where the match, or its capture group, ends.</param>
    /// <param name="filterPattern">The pattern that matched.</param>
    /// <returns><see langword="true" /> if the match becomes a span.</returns>
    private protected virtual bool Accepts(string input, int characterStart, int characterEnd,
        FilterPattern filterPattern) => true;

    /// <summary>
    ///     The parts of a match that each become a span, in order. By default the whole match is one part. A
    ///     filter whose pattern matches several values written together returns the range of each, so each gets
    ///     its own span and replacement. Mirrors Java's <c>RulesFilter.parts</c>.
    /// </summary>
    private protected virtual IEnumerable<(int Start, int End)> Parts(FilterPattern filterPattern, string input,
        int start, int end)
    {
        return [(start, end)];
    }

    // The pattern's confidence, adjusted by its modifiers from the characters either side of the match, as Phileas for
    // Java's RulesFilter does: each modifier in turn either adds its delta or, with no delta, sets its
    // confidence, and the result is kept between 0 and 1. The modifiers were declared on FilterPattern but
    // never applied. See philterd/phileas-dotnet#159.
    private static double ApplyConfidenceModifiers(FilterPattern filterPattern, string input, int start, int end)
    {
        var confidence = filterPattern.InitialConfidence;
        if (filterPattern.ConfidenceModifiers == null || filterPattern.ConfidenceModifiers.Count == 0)
            return confidence;

        var before = start > 0 ? input[start - 1].ToString() : null;
        var after = end < input.Length ? input[end].ToString() : null;

        bool Is(string? character, string expected) =>
            character != null && string.Equals(character, expected, StringComparison.OrdinalIgnoreCase);

        foreach (var modifier in filterPattern.ConfidenceModifiers)
        {
            var applies = modifier.Condition switch
            {
                ConfidenceCondition.CharacterSequenceBefore => Is(before, modifier.Characters),
                ConfidenceCondition.CharacterSequenceAfter => Is(after, modifier.Characters),
                ConfidenceCondition.CharacterSequenceSurrounding =>
                    Is(before, modifier.Characters) && Is(after, modifier.Characters),
                ConfidenceCondition.CharacterRegexSurrounding =>
                    before != null && after != null && modifier.MatchingPattern != null
                    && modifier.MatchingPattern.IsMatch(before) && modifier.MatchingPattern.IsMatch(after),
                _ => false
            };
            if (!applies) continue;

            confidence = modifier.ConfidenceDelta != 0 ? confidence + modifier.ConfidenceDelta : modifier.Confidence;
        }

        return Math.Clamp(confidence, 0.0, 1.0);
    }
}