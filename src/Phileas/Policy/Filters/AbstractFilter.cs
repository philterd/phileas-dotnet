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
using Phileas.Filters.PostFilters;
using Phileas.Model;
using Phileas.Policy;
using Phileas.Services;
using Phileas.Services.Anonymization;

namespace Phileas.Filters;

/// <summary>
///     Base class for all Phileas filters. Stores common configuration (strategies, ignored terms,
///     crypto settings, window size, and priority) and provides helper methods used by concrete filters.
/// </summary>
public abstract class AbstractFilter
{
    /// <summary>AES encryption settings used by the <c>CRYPTO_REPLACE</c> strategy, or <see langword="null" /> if not configured.</summary>
    protected readonly Crypto? Crypto;

    /// <summary>The entity type detected by this filter instance.</summary>
    protected readonly FilterType FilterType;

    /// <summary>Format-preserving encryption settings used by the <c>FPE_ENCRYPT_REPLACE</c> strategy, or <see langword="null" /> if not configured.</summary>
    protected readonly Fpe? Fpe;

    /// <summary>Post-filter configuration that controls trailing-character trimming.</summary>
    protected readonly Policy.PostFilters PostFiltersConfig;

    /// <summary>The ordered list of replacement strategies to apply when a match is found.</summary>
    protected readonly IList<AbstractFilterStrategy> Strategies;

    /// <summary>Optional classification label applied to all matches produced by this filter.</summary>
    protected string? Classification;

    /// <summary>The set of exact token values that should not be filtered.</summary>
    protected ISet<string> Ignored;

    /// <summary>The list of regex-based patterns for tokens that should not be filtered.</summary>
    protected IList<IgnoredPattern> IgnoredPatterns;

    /// <summary>Priority used when resolving overlapping spans from different filters.</summary>
    protected int Priority;

    /// <summary>Number of words on each side of a match to include in the context window.</summary>
    protected int WindowSize;

    private readonly List<string> _regexTimeouts = new();

    /// <summary>
    ///     Budget for a single regex match, from <see cref="FilterConfiguration.RegexTimeoutMs" />.
    ///     Applied wherever this filter runs a pattern over document text or over a pattern the policy
    ///     author supplied, so neither can stall filtering.
    /// </summary>
    protected TimeSpan RegexTimeout;

    /// <summary>
    ///     Initializes the filter with the given <paramref name="filterType" /> and <paramref name="configuration" />.
    /// </summary>
    /// <param name="filterType">The type of entity this filter detects.</param>
    /// <param name="configuration">Runtime configuration including strategies, ignored terms, and window size.</param>
    protected AbstractFilter(FilterType filterType, FilterConfiguration configuration)
    {
        FilterType = filterType;
        Strategies = configuration.Strategies ?? new List<AbstractFilterStrategy>();
        Ignored = configuration.Ignored ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        IgnoredPatterns = configuration.IgnoredPatterns ?? new List<IgnoredPattern>();
        Crypto = configuration.Crypto;
        Fpe = configuration.Fpe;
        WindowSize = configuration.WindowSize;
        Priority = configuration.Priority;
        PostFiltersConfig = configuration.PostFilters ?? new Policy.PostFilters();
        RegexTimeout = TimeSpan.FromMilliseconds(configuration.RegexTimeoutMs);

        // Initialize the strategy-specific anonymization services (mirrors the Java Filter constructor):
        // each strategy gets the service for this filter type, drawing FROM_LIST when the strategy
        // carries anonymization candidates and generating realistic values otherwise.
        var random = new Random();
        foreach (var strategy in Strategies)
        {
            strategy.Hmac = configuration.Hmac;
            strategy.HmacCaseInsensitive = configuration.HmacCaseInsensitive;

            if (strategy.AnonymizationService != null) continue;
            strategy.AnonymizationService = AnonymizationServiceFactory.Create(
                filterType,
                strategy.ContextService ?? new InMemoryContextService(),
                random,
                strategy.AnonymizationCandidates,
                AnonymizationMethods.FromString(strategy.AnonymizationMethod ?? "realistic"));
        }
    }

    /// <summary>
    ///     Scans <paramref name="input" /> for entities, applies the configured replacement strategy
    ///     to each match, and returns a <see cref="Filtered" /> containing all detected spans.
    /// </summary>
    /// <param name="policy">The active policy providing per-filter settings.</param>
    /// <param name="context">The context identifier used for referential-integrity replacements.</param>
    /// <param name="piece">Zero-based piece index within a multi-part document.</param>
    /// <param name="input">The plain-text string to search.</param>
    /// <returns>A <see cref="Filtered" /> containing all detected and (optionally) replaced spans.</returns>
    public abstract Filtered Filter(Policy.Policy policy, string context, int piece, string input);

    /// <summary>
    ///     Records that a pattern exceeded its match budget. A timeout means this filter searched less
    ///     of the text than it was asked to, so it is reported rather than swallowed: a caller that
    ///     cannot tell a timeout from a clean "nothing found" would ship unredacted text believing it
    ///     had been filtered.
    /// </summary>
    /// <param name="description">Human-readable identification of the pattern that timed out.</param>
    protected void RecordRegexTimeout(string description)
    {
        _regexTimeouts.Add(description);
    }

    /// <summary>
    ///     Returns the timeouts recorded since the last call and clears them, so a filter instance
    ///     reused across the pieces of a split document reports each piece separately.
    /// </summary>
    public IList<string> DrainRegexTimeouts()
    {
        if (_regexTimeouts.Count == 0) return Array.Empty<string>();
        var drained = _regexTimeouts.ToList();
        _regexTimeouts.Clear();
        return drained;
    }

    /// <summary>Returns the replacement strategies configured on this filter.</summary>
    public IList<AbstractFilterStrategy> GetStrategies()
    {
        return Strategies;
    }

    /// <summary>Returns the <see cref="FilterType" /> handled by this filter instance.</summary>
    public FilterType GetFilterType()
    {
        return FilterType;
    }

    /// <summary>
    ///     Determines whether <paramref name="token" /> should be excluded from filtering based on
    ///     the configured ignored terms and ignored-pattern rules.
    /// </summary>
    /// <param name="token">The candidate entity text to check.</param>
    /// <returns><see langword="true" /> if the token is on the ignore list; otherwise <see langword="false" />.</returns>
    protected bool IsIgnored(string token)
    {
        if (Ignored.Contains(token)) return true;
        foreach (var pattern in IgnoredPatterns)
        {
            if (pattern.Pattern == null) continue;
            try
            {
                // Case-sensitive, matching the Java filter. A pattern needing otherwise starts with (?i).
                if (Regex.IsMatch(token, pattern.Pattern, RegexOptions.None, RegexTimeout))
                    return true;
            }
            catch (RegexMatchTimeoutException)
            {
                // An ignored pattern that cannot be evaluated must not silently ignore the token:
                // treat it as not matched, so the span is still redacted, and report the timeout.
                RecordRegexTimeout($"{FilterType} ignoredPattern '{pattern.Pattern}'");
            }
        }

        return false;
    }

    /// <summary>
    ///     Applies post-processing rules to refine or remove spans after initial matching.
    ///     Each span's end is trimmed as <c>config.postFilters</c> says, then ignored spans are dropped.
    /// </summary>
    /// <param name="spans">The list of spans produced by the initial matching pass.</param>
    /// <param name="input">The original input text.</param>
    /// <returns>The refined list of spans.</returns>
    protected IList<Span> PostFilter(IList<Span> spans, string input)
    {
        var matched = spans.Select(span => (Span: span, span.Text)).ToList();
        if (PostFiltersConfig.RemoveTrailingNewLines)
            spans = TrailingNewLinesPostFilter.Apply(spans);
        if (PostFiltersConfig.RemoveTrailingPeriods)
            spans = TrailingPeriodPostFilter.Apply(spans);
        if (PostFiltersConfig.RemoveTrailingSpaces)
            spans = TrailingSpacePostFilter.Apply(spans);
        // The replacement was made from the text before it was trimmed. See #345.
        foreach (var (span, text) in matched)
            if (!string.IsNullOrEmpty(span.Text) && span.Text != text)
                span.RemakeReplacement();
        spans = IgnoredTermsPostFilter.Apply(spans, Ignored);
        spans = IgnoredPatternsPostFilter.Apply(spans, IgnoredPatterns, RegexTimeout, RecordRegexTimeout);
        return spans;
    }

    /// <summary>
    ///     Returns the words that appear within <see cref="WindowSize" /> words of the matched entity,
    ///     providing surrounding context for condition evaluation.
    /// </summary>
    /// <param name="text">The full input text.</param>
    /// <param name="characterStart">Start offset of the entity.</param>
    /// <param name="characterEnd">Exclusive end offset of the entity.</param>
    /// <returns>An array of words surrounding the entity, up to <see cref="WindowSize" /> words on each side.</returns>
    protected string[] GetWindow(string text, int characterStart, int characterEnd)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return Array.Empty<string>();

        var spanStartWord = -1;
        var spanEndWord = -1;
        var charPos = 0;

        for (var i = 0; i < words.Length; i++)
        {
            var wordStart = text.IndexOf(words[i], charPos, StringComparison.Ordinal);
            if (wordStart < 0)
            {
                charPos += words[i].Length;
                continue;
            }

            var wordEnd = wordStart + words[i].Length;
            if (spanStartWord < 0 && wordEnd > characterStart) spanStartWord = i;
            if (wordStart < characterEnd) spanEndWord = i;
            charPos = wordEnd;
        }

        if (spanStartWord < 0) spanStartWord = 0;
        if (spanEndWord < 0) spanEndWord = words.Length - 1;

        var windowStart = Math.Max(0, spanStartWord - WindowSize);
        var windowEnd = Math.Min(words.Length - 1, spanEndWord + WindowSize);

        return words.Skip(windowStart).Take(windowEnd - windowStart + 1).ToArray();
    }

    /// <summary>
    ///     Iterates the configured strategies and returns the replacement produced by the first strategy
    ///     whose condition is satisfied, or that has no condition.
    ///     <para>
    ///         When every strategy has a condition and none is satisfied, the value is left unchanged and
    ///         this returns <see langword="null" />: the caller does not report a span for it, as with an
    ///         ignored value. A filter with no strategies at all redacts with the default format. This is the
    ///         rule decided in philterd/phisql#57, and what the Java and Python ports do. Redacting the
    ///         unmatched value instead meant a policy that narrowed a strategy with a condition redacted
    ///         everything the condition was meant to leave alone. See philterd/phileas-dotnet#145.
    ///     </para>
    /// </summary>
    /// <param name="policy">The active policy.</param>
    /// <param name="context">The context identifier.</param>
    /// <param name="token">The detected entity text.</param>
    /// <param name="window">Surrounding context words.</param>
    /// <param name="confidence">Confidence score of the detection.</param>
    /// <param name="classification">Optional entity classification label.</param>
    /// <param name="filterPattern">The <see cref="FilterPattern" /> that produced the match, or <see langword="null" />.</param>
    /// <param name="conditionWindow">
    ///     The surrounding words conditions are evaluated with, when they differ from <paramref name="window" />.
    /// </param>
    /// <param name="conditionToken">
    ///     The text conditions are evaluated with, when it differs from <paramref name="token" />: what the filter
    ///     matched, when <paramref name="token" /> is the rest of it after overlap resolution trimmed the span.
    /// </param>
    /// <returns>
    ///     A <see cref="Replacement" /> containing the replacement value and salt, or <see langword="null" />
    ///     when no strategy's condition is satisfied.
    /// </returns>
    protected Replacement? GetReplacement(Policy.Policy policy, string context, string token, string[] window,
        double confidence, string? classification, FilterPattern? filterPattern, string[]? conditionWindow = null,
        string? conditionToken = null)
    {
        foreach (var strategy in Strategies)
            if (strategy.EvaluateCondition(context, conditionToken ?? token, conditionWindow ?? window, confidence,
                    classification, filterPattern))
            {
                var replacement = strategy.GetReplacement(context, token, window, confidence, classification,
                    filterPattern, Crypto, Fpe);
                // Carry the winning strategy's redaction-bar color so PDF/image rendering can honor it per span.
                replacement.Color = strategy.Color;
                return replacement;
            }

        if (Strategies.Count == 0)
            return new Replacement("{{{REDACTED-" + FilterType.GetFilterTypeName() + "}}}", string.Empty);

        return null;
    }
}