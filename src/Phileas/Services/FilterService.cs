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

using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using Phileas.Filters;
using Phileas.Filters.PhEye;
using Phileas.Filters.PostFilters;
using Phileas.Filters.Rules;
using Phileas.Filters.Rules.Dictionary;
using Phileas.Filters.Rules.Regex;
using Phileas.Filters.Rules.Regex.RegexFilters;
using Phileas.Filters.Strategies;
using Phileas.Filters.Strategies.Rules;
using Phileas.Model;
using Phileas.Policy;
using Phileas.Policy.Filters;
using Phileas.Services.Anonymization;
using Phileas.Services.Disambiguation;
using Phileas.Services.Generators;
using Phileas.Services.Split;
using Phileas.Services.Tokens;
using PhileasPolicy = Phileas.Policy.Policy;

namespace Phileas.Services;

/// <summary>
///     Entry-point service for applying a <see cref="Phileas.Policy.Policy" /> to a piece of plain text.
/// </summary>
public class FilterService : IFilterService
{
    /// <summary>The context-window size used when a filter does not specify one of its own.</summary>
    private const int DefaultWindowSize = 5;

    private readonly bool _incrementalRedactionsEnabled;
    private readonly ISpanDisambiguationService _disambiguationService;
    private readonly IContextService? _contextService;
    private static readonly WhitespaceTokenCounter TokenCounter = new();

    /// <summary>Creates a filter service.</summary>
    public FilterService() : this(false)
    {
    }

    /// <summary>Creates a filter service, optionally recording the incremental redaction trail.</summary>
    /// <param name="incrementalRedactionsEnabled">When <see langword="true" />, each result carries a per-redaction snapshot trail.</param>
    public FilterService(bool incrementalRedactionsEnabled)
        : this(incrementalRedactionsEnabled, new NoOpSpanDisambiguationService())
    {
    }

    /// <summary>
    ///     Creates a filter service that uses the supplied <see cref="IContextService" /> for RANDOM_REPLACE
    ///     referential integrity. Inject a durable implementation (e.g. database-backed) so consistent
    ///     replacements persist beyond a single call without the default in-memory store growing unbounded.
    /// </summary>
    /// <param name="contextService">The context service used for all <see cref="Filter" /> calls that don't pass their own.</param>
    public FilterService(IContextService contextService)
        : this(false, new NoOpSpanDisambiguationService(), contextService)
    {
    }

    /// <summary>
    ///     Creates a filter service with span disambiguation. When the supplied service is enabled,
    ///     spans competing at the same location are resolved by surrounding context before overlap
    ///     resolution.
    /// </summary>
    /// <param name="incrementalRedactionsEnabled">When <see langword="true" />, each result carries a per-redaction snapshot trail.</param>
    /// <param name="disambiguationService">The span disambiguation service (use a no-op to disable).</param>
    /// <param name="contextService">
    ///     Optional context service used as the default for <see cref="Filter" /> calls that don't pass
    ///     their own. When null, each <see cref="Filter" /> call falls back to a fresh in-memory store.
    /// </param>
    public FilterService(bool incrementalRedactionsEnabled, ISpanDisambiguationService disambiguationService,
        IContextService? contextService = null)
    {
        _incrementalRedactionsEnabled = incrementalRedactionsEnabled;
        _disambiguationService = disambiguationService;
        _contextService = contextService;
    }

    /// <summary>
    ///     The context service this filter service was created with, or <see langword="null" />. A caller that
    ///     filters one document in several calls uses it, or one store of its own, for all of them, so the
    ///     document's replacements stay consistent.
    /// </summary>
    internal IContextService? ContextService => _contextService;

    /// <inheritdoc />
    public TextFilterResult Filter(PhileasPolicy policy, string context, int piece, string input,
        IContextService? contextService = null)
    {
        // Drawn once per request, here rather than per piece, so splitting does not raise the chance of selection.
        var reviewSampled = ReviewSampler.IsSelected(policy);
        return FilterUnsampled(policy, context, piece, input, contextService).WithReviewSampled(reviewSampled);
    }

    /// <summary>
    ///     <see cref="Filter" /> without the review draw, for a caller such as <see cref="Pdf.PdfFilterService" />
    ///     that filters one document in several calls and draws once for the document itself.
    /// </summary>
    internal TextFilterResult FilterUnsampled(PhileasPolicy policy, string context, int piece, string input,
        IContextService? contextService = null)
    {
        // Use the per-call service if given, otherwise the injected one, otherwise a fresh in-memory store.
        // DOCUMENT-scoped replacements are kept for this call, or for the caller's document if it gave one.
        contextService = DocumentContextService.ForCall(contextService, _contextService);
        var filters = BuildFilters(policy, contextService);

        // Split the input when the policy enables splitting and the document is over the threshold.
        var splitting = policy.Config.Splitting;
        if (splitting.Enabled)
        {
            // Resolve the method whenever splitting is enabled, not only once a document is large
            // enough to split, so a name the policy got wrong surfaces on the first document rather
            // than lying dormant until a large one arrives.
            var splitService = SplitFactory.GetSplitService(splitting.Method, splitting.Threshold);

            if (input.Length >= splitting.Threshold)
                return FilterSplit(policy, filters, context, piece, input, splitting, splitService);
        }

        return ProcessPiece(policy, filters, context, piece, input);
    }

    private TextFilterResult FilterSplit(PhileasPolicy policy, IList<AbstractFilter> filters, string context,
        int piece, string input, Splitting splitting, ISplitService splitService)
    {
        // Locating each piece in the input is what keeps span offsets indexing into the input, so
        // it runs whether or not an overlap is configured. Null when a piece is not a verbatim
        // substring of the input, which is the only case that falls back to concatenation.
        var located = splitService.SplitWithOverlap(input, splitting.Overlap);

        if (located != null)
        {
            // Filtered pieces cannot simply be concatenated: pieces may share text under an
            // overlap, an entity on a seam belongs to neither piece alone, and concatenation drops
            // the whitespace the splitter trimmed. Detect across all the pieces, then apply the
            // replacements once to the original input.
            var identified = new List<Span>();
            var timeouts = new List<string>();

            for (var i = 0; i < located.Count; i++)
            {
                var (spans, pieceTimeouts) = Detect(policy, filters, context, i, located[i].Text);
                identified.AddRange(Span.ShiftSpans(located[i].Offset, spans));
                timeouts.AddRange(pieceTimeouts);
            }

            // An entity inside an overlap is found by both pieces; dropping overlapping spans
            // keeps one of the duplicates.
            return Apply(policy, context, piece, input, identified, timeouts);
        }

        var results = new List<TextFilterResult>();
        var splits = splitService.Split(input);
        for (var i = 0; i < splits.Count; i++)
        {
            results.Add(ProcessPiece(policy, filters, context, i, splits[i]));
        }

        return TextFilterResult.Combine(results, context, splitService.GetSeparator());
    }

    private TextFilterResult ProcessPiece(PhileasPolicy policy, IList<AbstractFilter> filters, string context,
        int piece, string input)
    {
        var (spans, regexTimeouts) = Detect(policy, filters, context, piece, input);
        return Apply(policy, context, piece, input, spans, regexTimeouts);
    }

    /// <summary>Runs every filter over <paramref name="input" /> without applying any replacement.</summary>
    private static (IList<Span> Spans, IList<string> RegexTimeouts) Detect(PhileasPolicy policy,
        IList<AbstractFilter> filters, string context, int piece, string input)
    {
        var allSpans = new List<Span>();
        var regexTimeouts = new List<string>();
        for (var i = 0; i < filters.Count; i++)
        {
            var filtered = filters[i].Filter(policy, context, piece, input);
            foreach (var span in filtered.Spans)
                span.FilterIndex = i;
            allSpans.AddRange(filtered.Spans);
            regexTimeouts.AddRange(filters[i].DrainRegexTimeouts());
        }

        return (allSpans, regexTimeouts);
    }

    /// <summary>Resolves competing spans and applies their replacements to <paramref name="input" />.</summary>
    private TextFilterResult Apply(PhileasPolicy policy, string context, int piece, string input,
        IList<Span> spans, IList<string> regexTimeouts)
    {
        // The policy's ignore lists come first, so an ignored value does not hide a value another filter found in it.
        var ignoredTerms = ReadGlobalIgnored(policy);
        IList<Span> WithoutIgnored(IList<Span> found) =>
            ApplyGlobalIgnoredPatterns(policy, ApplyGlobalIgnored(ignoredTerms, found), regexTimeouts);
        spans = DropIgnoredSpans(spans, WithoutIgnored(spans));

        // Resolve spans that compete at the same location (same text classified as different types) using
        // their surrounding context, before overlapping spans are dropped. A no-op service leaves the
        // spans untouched.
        //
        // Both have to agree: the host enables the feature by which service it supplies, and the policy
        // can decline it. A policy cannot turn it on, because a host that disabled it supplied a
        // service that does nothing. See philterd/phileas-dotnet#52.
        // Read as "unless the policy said no": a policy with no analysis block at all gets the default,
        // rather than a null reference on the way to it.
        //
        // Spans that yield to another go first: disambiguation gives spans covering the same text one filter type,
        // which could otherwise be the type of the span that yields.
        spans = Span.DropYieldingSpans(spans);
        var disambiguatedSpans = policy.Config.Analysis?.SpanDisambiguation != false
            ? _disambiguationService.Disambiguate(context, spans)
            : spans;

        var finalSpans = Span.ResolveOverlappingSpans(disambiguatedSpans, input);

        // A span trimmed to the text another span does not cover is replaced by what its filter makes of that text.
        foreach (var span in finalSpans)
            span.ReplaceTrimmedText();
        // What is left of a trimmed span can also be on an ignore list.
        var trimmed = finalSpans.Where(span => span.MatchedText != null).ToList();
        if (trimmed.Count > 0)
        {
            var dropped = trimmed.Except(WithoutIgnored(trimmed), ReferenceEqualityComparer.Instance).ToHashSet();
            finalSpans = finalSpans.Where(span => !dropped.Contains(span)).ToList();
        }

        var (filteredText, incrementalRedactions) = ApplyReplacements(input, finalSpans);

        return new TextFilterResult(filteredText, context, piece, finalSpans, incrementalRedactions,
            TokenCounter.CountTokens(input), regexTimeouts);
    }

    /// <summary>
    ///     Applies the policy's document-scoped <c>ignoredPatterns</c>, removing any span whose entity
    ///     text matches one of them, regardless of which filter produced the span.
    ///     <para>
    ///         The sibling <c>ignored</c> list has always been applied here; this was declared by the
    ///         schema at the same level, documented as applying across all identifier types, and never
    ///         read. See philterd/phileas-dotnet#124.
    ///     </para>
    /// </summary>
    private static IList<Span> ApplyGlobalIgnoredPatterns(PhileasPolicy policy, IList<Span> spans,
        IList<string> regexTimeouts)
    {
        if (policy.IgnoredPatterns == null || policy.IgnoredPatterns.Count == 0)
            return spans;

        // The default match budget: this pass is document-scoped, so there is no filter configuration
        // to take one from, and nothing on the policy sets it either.
        //
        // A pattern that cannot be evaluated must not drop a detection, which would leave the value in
        // the clear; the post-filter keeps the span and reports the timeout, as the per-filter path does.
        return IgnoredPatternsPostFilter.Apply(spans, policy.IgnoredPatterns,
            RegexDefaults.MatchTimeout, regexTimeouts.Add);
    }

    /// <summary>
    ///     Applies the policy's document-scoped <c>ignored</c> sets, removing any span whose entity text
    ///     matches an ignored term (or a term loaded from an ignored file). Mirrors the Java
    ///     <c>IgnoredTermsFilter</c> post-filter, which applies regardless of which filter produced the span.
    /// </summary>
    private static IList<Span> ApplyGlobalIgnored(IList<(HashSet<string> Terms, bool CaseSensitive)> ignored,
        IList<Span> spans)
    {
        foreach (var (terms, caseSensitive) in ignored)
        {
            // A span trimmed where it overlapped another is also compared with what its filter matched.
            bool IsIgnored(string? text) =>
                text != null && terms.Contains(caseSensitive ? text : text.ToLowerInvariant());

            spans = spans.Where(span => !IsIgnored(span.Text) && !IsIgnored(span.MatchedText)).ToList();
        }

        return spans;
    }

    private static IList<(HashSet<string> Terms, bool CaseSensitive)> ReadGlobalIgnored(PhileasPolicy policy)
    {
        var sets = new List<(HashSet<string> Terms, bool CaseSensitive)>();
        foreach (var ignored in policy.Ignored ?? [])
        {
            var terms = new HashSet<string>();
            foreach (var term in ignored.Terms)
                terms.Add(ignored.CaseSensitive ? term : term.ToLowerInvariant());

            foreach (var file in ignored.Files)
            {
                if (!File.Exists(file))
                    continue;
                foreach (var line in File.ReadAllLines(file))
                    terms.Add(ignored.CaseSensitive ? line : line.ToLowerInvariant());
            }

            if (terms.Count > 0)
                sets.Add((terms, ignored.CaseSensitive));
        }

        return sets;
    }

    /// <summary>
    ///     Removes the spans that are not in <paramref name="kept" />, the ignored ones, and the lower-ranked spans of
    ///     the same filter that they overlap: ignoring "New York City" also leaves the "New York" in it. A span of
    ///     another filter stays, so an ignored value does not hide it. See philterd/phileas-dotnet#324.
    /// </summary>
    private static IList<Span> DropIgnoredSpans(IList<Span> spans, IList<Span> kept)
    {
        if (kept.Count == spans.Count)
            return spans;

        var remaining = new HashSet<Span>(kept, ReferenceEqualityComparer.Instance);
        foreach (var filterSpans in spans.GroupBy(span => span.FilterIndex).Select(group => group.ToList()))
        {
            if (filterSpans.All(remaining.Contains))
                continue;

            var ignored = Span.DropOverlappingSpans(filterSpans).Where(span => !remaining.Contains(span)).ToList();
            remaining.ExceptWith(filterSpans.Where(span => ignored.Any(other =>
                span.CharacterStart < other.CharacterEnd && other.CharacterStart < span.CharacterEnd)));
        }

        return spans.Where(remaining.Contains).ToList();
    }

    /// <inheritdoc />
    public EvaluationResult Evaluate(PhileasPolicy policy, string context, int piece, string input,
        IList<Span> groundTruthSpans, IContextService? contextService = null)
    {
        var result = Filter(policy, context, piece, input, contextService);
        var detectedSpans = result.Spans;

        var truePositives = detectedSpans.Count(d =>
            groundTruthSpans.Any(g => g.CharacterStart == d.CharacterStart && g.CharacterEnd == d.CharacterEnd));

        var falsePositives = detectedSpans.Count - truePositives;
        var falseNegatives = groundTruthSpans.Count(g =>
            !detectedSpans.Any(d => d.CharacterStart == g.CharacterStart && d.CharacterEnd == g.CharacterEnd));

        var precision = truePositives + falsePositives > 0
            ? (double)truePositives / (truePositives + falsePositives)
            : 0.0;

        var recall = truePositives + falseNegatives > 0
            ? (double)truePositives / (truePositives + falseNegatives)
            : 0.0;

        var f1 = precision + recall > 0
            ? 2.0 * precision * recall / (precision + recall)
            : 0.0;

        return new EvaluationResult(precision, recall, f1);
    }

    private IList<AbstractFilter> BuildFilters(PhileasPolicy policy, IContextService contextService)
    {
        // A policy built in code never passes through PolicySerializer, so its conditions are checked here,
        // before any text is filtered. See #143.
        PolicyConditions.Validate(policy);
        PolicyCueWords.Validate(policy);
        PolicyIgnoredPatterns.Validate(policy);

        var filters = new List<AbstractFilter>();
        var identifiers = policy.Identifiers;

        if (IsEnabled(identifiers.Age))
            filters.Add(BuildFilter<AgeFilter, AgeFilterStrategy>(identifiers.Age, policy, contextService));
        if (IsEnabled(identifiers.EmailAddress))
        {
            var emailConfig =
                BuildRegexConfig<EmailAddressFilterStrategy>(identifiers.EmailAddress, policy, contextService);
            filters.Add(new EmailAddressFilter(emailConfig, identifiers.EmailAddress.OnlyStrictMatches,
                identifiers.EmailAddress.OnlyValidTLDs));
        }
        if (IsEnabled(identifiers.PhoneNumber))
        {
            var phoneConfig =
                BuildRegexConfig<PhoneNumberFilterStrategy>(identifiers.PhoneNumber, policy, contextService);
            filters.Add(new PhoneNumberFilter(phoneConfig, identifiers.PhoneNumber.GetRegionOrDefault(),
                identifiers.PhoneNumber.GetLeniencyOrDefault()));
        }
        if (IsEnabled(identifiers.Ssn))
            filters.Add(BuildFilter<SsnFilter, SsnFilterStrategy>(identifiers.Ssn, policy, contextService));
        if (IsEnabled(identifiers.CanadaSin))
        {
            var canadaSinConfig =
                BuildRegexConfig<CanadaSinFilterStrategy>(identifiers.CanadaSin, policy, contextService);
            filters.Add(new CanadaSinFilter(canadaSinConfig, identifiers.CanadaSin.OnlyValidPrefixes));
        }
        if (IsEnabled(identifiers.Itin))
        {
            var itinConfig = BuildRegexConfig<ItinFilterStrategy>(identifiers.Itin, policy, contextService);
            filters.Add(new ItinFilter(itinConfig, identifiers.Itin.OnlyValidRanges));
        }
        if (IsEnabled(identifiers.Ein))
        {
            var einConfig = BuildRegexConfig<EinFilterStrategy>(identifiers.Ein, policy, contextService);
            filters.Add(new EinFilter(einConfig, identifiers.Ein.OnlyValidPrefixes));
        }
        if (IsEnabled(identifiers.ZipCode))
        {
            var zipConfig = BuildRegexConfig<ZipCodeFilterStrategy>(identifiers.ZipCode, policy, contextService);
            filters.Add(new ZipCodeFilter(zipConfig, identifiers.ZipCode.RequireDelimiter,
                identifiers.ZipCode.Validate));
        }
        if (IsEnabled(identifiers.CreditCard))
        {
            var creditCardConfig =
                BuildRegexConfig<CreditCardFilterStrategy>(identifiers.CreditCard, policy, contextService);
            filters.Add(new CreditCardFilter(creditCardConfig,
                identifiers.CreditCard.OnlyValidCreditCardNumbers, identifiers.CreditCard.OnlyWordBoundaries,
                identifiers.CreditCard.IgnoreWhenInUnixTimestamp));
        }
        if (IsEnabled(identifiers.IpAddress))
            filters.Add(
                BuildFilter<IpAddressFilter, IpAddressFilterStrategy>(identifiers.IpAddress, policy, contextService));
        if (IsEnabled(identifiers.Url))
        {
            var urlConfig = BuildRegexConfig<UrlFilterStrategy>(identifiers.Url, policy, contextService);
            filters.Add(new UrlFilter(urlConfig, identifiers.Url.RequireHttpWwwPrefix));
        }
        if (IsEnabled(identifiers.BitcoinAddress))
            filters.Add(BuildFilter<BitcoinAddressFilter, BitcoinAddressFilterStrategy>(identifiers.BitcoinAddress,
                policy, contextService));
        if (IsEnabled(identifiers.BankRoutingNumber))
            filters.Add(
                BuildFilter<BankRoutingNumberFilter, BankRoutingNumberFilterStrategy>(identifiers.BankRoutingNumber,
                    policy, contextService));
        if (IsEnabled(identifiers.MacAddress))
            filters.Add(
                BuildFilter<MacAddressFilter, MacAddressFilterStrategy>(identifiers.MacAddress, policy,
                    contextService));
        if (IsEnabled(identifiers.Vin))
            filters.Add(BuildFilter<VinFilter, VinFilterStrategy>(identifiers.Vin, policy, contextService));
        if (IsEnabled(identifiers.Date))
        {
            var dateConfig = BuildRegexConfig<DateFilterStrategy>(identifiers.Date, policy, contextService);
            filters.Add(new DateFilter(dateConfig, identifiers.Date.OnlyValidDates));
        }
        if (IsEnabled(identifiers.PassportNumber))
            filters.Add(BuildFilter<PassportNumberFilter, PassportNumberFilterStrategy>(identifiers.PassportNumber,
                policy, contextService));
        if (IsEnabled(identifiers.DriversLicense))
            filters.Add(BuildFilter<DriversLicenseFilter, DriversLicenseFilterStrategy>(identifiers.DriversLicense,
                policy, contextService));
        if (IsEnabled(identifiers.Npi))
            filters.Add(BuildFilter<NpiFilter, NpiFilterStrategy>(identifiers.Npi, policy, contextService));
        if (IsEnabled(identifiers.DeaNumber))
            filters.Add(BuildFilter<DeaNumberFilter, DeaNumberFilterStrategy>(identifiers.DeaNumber, policy, contextService));
        if (IsEnabled(identifiers.Mbi))
            filters.Add(BuildFilter<MbiFilter, MbiFilterStrategy>(identifiers.Mbi, policy, contextService));
        if (IsEnabled(identifiers.HealthPlanMemberId))
        {
            var memberId = identifiers.HealthPlanMemberId;
            filters.Add(new HealthPlanMemberIdFilter(
                BuildRegexConfig<HealthPlanMemberIdFilterStrategy>(memberId, policy, contextService), memberId.Patterns,
                memberId.CueWords, memberId.DefaultCueWords));
        }
        if (IsEnabled(identifiers.MedicalRecordNumber))
        {
            var recordNumber = identifiers.MedicalRecordNumber;
            filters.Add(new MedicalRecordNumberFilter(
                BuildRegexConfig<MedicalRecordNumberFilterStrategy>(recordNumber, policy, contextService),
                recordNumber.Patterns, recordNumber.CueWords, recordNumber.DefaultCueWords));
        }
        if (IsEnabled(identifiers.DeviceIdentifier))
        {
            var device = identifiers.DeviceIdentifier;
            filters.Add(new DeviceIdentifierFilter(
                BuildRegexConfig<DeviceIdentifierFilterStrategy>(device, policy, contextService), device.Patterns,
                device.CueWords, device.DefaultCueWords));
        }
        if (IsEnabled(identifiers.StreetAddress))
            filters.Add(BuildFilter<StreetAddressFilter, StreetAddressFilterStrategy>(identifiers.StreetAddress, policy,
                contextService));
        if (IsEnabled(identifiers.PhoneNumberExtension))
            filters.Add(
                BuildFilter<PhoneNumberExtensionFilter, PhoneNumberExtensionFilterStrategy>(
                    identifiers.PhoneNumberExtension, policy, contextService));
        if (IsEnabled(identifiers.TrackingNumber))
        {
            var trackingConfig =
                BuildRegexConfig<TrackingNumberFilterStrategy>(identifiers.TrackingNumber, policy, contextService);
            filters.Add(new TrackingNumberFilter(trackingConfig, identifiers.TrackingNumber.Ups,
                identifiers.TrackingNumber.Fedex, identifiers.TrackingNumber.Usps,
                identifiers.TrackingNumber.AllowSpaces));
        }
        if (IsEnabled(identifiers.IbanCode))
        {
            var ibanConfig = BuildRegexConfig<IbanCodeFilterStrategy>(identifiers.IbanCode, policy, contextService);
            filters.Add(new IbanCodeFilter(ibanConfig, identifiers.IbanCode.OnlyValidIBANCodes,
                identifiers.IbanCode.AllowSpaces));
        }
        if (IsEnabled(identifiers.Currency))
            filters.Add(
                BuildFilter<CurrencyFilter, CurrencyFilterStrategy>(identifiers.Currency, policy, contextService));

        if (identifiers.PhEyes != null)
            foreach (var phEye in identifiers.PhEyes.Where(IsEnabled))
            {
                // Built the same way as every other filter. PhEye used to copy its strategy settings field
                // by field and build its own configuration, which dropped MAP_REPLACE's mappings, mapping
                // files, caseSensitive, fallbackStrategy and generator, skipped ResolveMapReplace, and left
                // out the policy's crypto and fpe settings. See philterd/phileas-dotnet#161.
                var strategies = BuildStrategies(phEye.Strategies, () => new PhEyeFilterStrategy(), policy,
                    contextService);
                var config = BuildConfig(phEye, policy, strategies);

                filters.Add(
                    new PhEyeFilter(config, phEye.PhEyeConfiguration, phEye.RemovePunctuation, phEye.Thresholds));
            }

        // Dictionary-backed name/location filters (load the bundled term lists by filter type).
        if (IsEnabled(identifiers.City))
            filters.Add(BuildDictionaryFilter(identifiers.City, identifiers.City.Strategies, FilterType.LocationCity,
                identifiers.City.Terms, identifiers.City.Fuzzy, identifiers.City.Sensitivity,
                identifiers.City.Capitalized, policy, contextService));
        if (IsEnabled(identifiers.County))
            filters.Add(BuildDictionaryFilter(identifiers.County, identifiers.County.Strategies, FilterType.LocationCounty,
                identifiers.County.Terms, identifiers.County.Fuzzy, identifiers.County.Sensitivity,
                identifiers.County.Capitalized, policy, contextService));
        if (IsEnabled(identifiers.State))
            filters.Add(BuildDictionaryFilter(identifiers.State, identifiers.State.Strategies, FilterType.LocationState,
                identifiers.State.Terms, identifiers.State.Fuzzy, identifiers.State.Sensitivity,
                identifiers.State.Capitalized, policy, contextService));
        if (IsEnabled(identifiers.Hospital))
            filters.Add(BuildDictionaryFilter(identifiers.Hospital, identifiers.Hospital.Strategies, FilterType.Hospital,
                identifiers.Hospital.Terms, identifiers.Hospital.Fuzzy, identifiers.Hospital.Sensitivity,
                identifiers.Hospital.Capitalized, policy, contextService));
        if (IsEnabled(identifiers.FirstName))
            filters.Add(BuildDictionaryFilter(identifiers.FirstName, identifiers.FirstName.Strategies, FilterType.FirstName,
                identifiers.FirstName.Terms, identifiers.FirstName.Fuzzy, identifiers.FirstName.Sensitivity,
                identifiers.FirstName.Capitalized, policy, contextService));
        if (IsEnabled(identifiers.Surname))
            filters.Add(BuildDictionaryFilter(identifiers.Surname, identifiers.Surname.Strategies, FilterType.Surname,
                identifiers.Surname.Terms, identifiers.Surname.Fuzzy, identifiers.Surname.Sensitivity,
                identifiers.Surname.Capitalized, policy, contextService));

        if (identifiers.CustomDictionaries != null)
            for (var i = 0; i < identifiers.CustomDictionaries.Count; i++)
                if (IsEnabled(identifiers.CustomDictionaries[i]))
                    filters.Add(BuildCustomDictionaryFilter(identifiers.CustomDictionaries[i], i, policy, contextService));

        // Custom regex identifier filters.
        if (identifiers.CustomIdentifiers != null)
            foreach (var identifier in identifiers.CustomIdentifiers.Where(IsEnabled))
            {
                var config = BuildDictionaryConfig(identifier, identifier.Strategies, FilterType.Identifier, policy,
                    contextService);
                var validator = Validators.IdentifierValidators.FromPolicy(identifier.Validator);
                filters.Add(new IdentifierFilter(config, identifier.Classification, identifier.Pattern,
                    identifier.CaseSensitive, identifier.GroupNumber, validator, identifier.CueWords));
            }

        // Section filters.
        if (identifiers.Sections != null)
            foreach (var section in identifiers.Sections.Where(IsEnabled))
            {
                var config = BuildDictionaryConfig(section, section.Strategies, FilterType.Section, policy,
                    contextService);
                filters.Add(new SectionFilter(config, section.StartPattern ?? string.Empty,
                    section.EndPattern ?? string.Empty));
            }

        WireReplacementValidators(policy, filters);

        return filters;
    }

    /// <summary>
    ///     Injects a re-scan validator into every MAP_REPLACE strategy once the full filter set is built. The validator
    ///     runs all filters over a generated value to reject one that reintroduces PII. A no-op when no MAP_REPLACE
    ///     strategy is present.
    /// </summary>
    private static void WireReplacementValidators(PhileasPolicy policy, IList<AbstractFilter> filters)
    {
        IReplacementValidator? validator = null;

        foreach (var filter in filters)
            foreach (var strategy in filter.GetStrategies())
                if (strategy is StandardFilterStrategy standard
                    && string.Equals(standard.Strategy, AbstractFilterStrategy.MapReplace,
                        StringComparison.OrdinalIgnoreCase))
                {
                    validator ??= new PipelineReplacementValidator(policy, filters);
                    standard.ReplacementValidator = validator;
                }
    }

    private AbstractFilter BuildDictionaryFilter(AbstractPolicyFilter policyFilter,
        IEnumerable<Policy.Filters.Strategies.AbstractFilterStrategy>? policyStrategies, FilterType filterType,
        List<string>? terms, bool fuzzy, string sensitivity, bool capitalized, PhileasPolicy policy,
        IContextService contextService)
    {
        var config = BuildDictionaryConfig(policyFilter, policyStrategies, filterType, policy, contextService);

        // The policy's own terms replace the bundled list. An empty list is the same as none, as in Phileas for Java.
        if (terms is { Count: > 0 })
            return fuzzy
                ? new FuzzyDictionaryFilter(filterType, config, SensitivityLevels.FromName(sensitivity), terms, capitalized)
                : new SetDictionaryFilter(filterType, config, terms, classification: null);

        return fuzzy
            ? new FuzzyDictionaryFilter(filterType, config, SensitivityLevels.FromName(sensitivity), capitalized)
            : new SetDictionaryFilter(filterType, config);
    }

    private AbstractFilter BuildCustomDictionaryFilter(Policy.Filters.CustomDictionary customDictionary, int index,
        PhileasPolicy policy, IContextService contextService)
    {
        var config = BuildDictionaryConfig(customDictionary, customDictionary.Strategies, FilterType.CustomDictionary,
            policy, contextService);
        var terms = new List<string>(customDictionary.Terms ?? []);
        if (customDictionary.Files != null)
            terms.AddRange(PolicyFiles.ReadTerms($"/identifiers/dictionaries/{index}/files", customDictionary.Files));

        return customDictionary.Fuzzy
            ? new FuzzyDictionaryFilter(FilterType.CustomDictionary, config,
                SensitivityLevels.FromName(customDictionary.Sensitivity), terms, customDictionary.Capitalized,
                customDictionary.Classification)
            : new SetDictionaryFilter(FilterType.CustomDictionary, config, terms, customDictionary.Classification);
    }

    /// <summary>
    ///     Whether the policy declares this filter and has not switched it off. A filter with
    ///     <c>enabled: false</c> is not built at all, rather than built and then having its spans
    ///     discarded, so it costs nothing at filter time. See philterd/phileas-dotnet#123.
    /// </summary>
    private static bool IsEnabled([NotNullWhen(true)] AbstractPolicyFilter? policyFilter)
    {
        return policyFilter is { Enabled: true };
    }

    private FilterConfiguration BuildDictionaryConfig(AbstractPolicyFilter policyFilter,
        IEnumerable<Policy.Filters.Strategies.AbstractFilterStrategy>? policyStrategies, FilterType filterType,
        PhileasPolicy policy, IContextService contextService)
    {
        return BuildConfig(policyFilter, policy,
            BuildStrategies(policyStrategies, () => CreateDictionaryRuntimeStrategy(filterType), policy,
                contextService));
    }

    /// <summary>
    ///     Copies each policy strategy onto a runtime one and wires it up.
    ///     <para>
    ///         Shared by both construction paths. The dictionary path used to hand-copy eleven named
    ///         properties and skip <see cref="ResolveMapReplace" />, so a dictionary filter silently
    ///         lost <c>MAP_REPLACE</c>'s lookup table and every other property not on that list. A
    ///         third path cannot repeat that without going around this method. See
    ///         philterd/phileas-dotnet#125.
    ///     </para>
    /// </summary>
    /// <param name="policyStrategies">The strategies declared on the filter, or <see langword="null" />.</param>
    /// <param name="createRuntimeStrategy">Creates the runtime strategy this filter type takes.</param>
    /// <param name="policy">The active policy, for resolving generators and mapping files.</param>
    /// <param name="contextService">The context service each strategy is given.</param>
    private static List<AbstractFilterStrategy> BuildStrategies(IEnumerable? policyStrategies,
        Func<AbstractFilterStrategy> createRuntimeStrategy, PhileasPolicy policy, IContextService contextService)
    {
        var strategies = new List<AbstractFilterStrategy>();

        if (policyStrategies != null)
            foreach (var policyStrategy in policyStrategies)
            {
                var runtimeStrategy = createRuntimeStrategy();
                CopyStrategyProperties(policyStrategy, runtimeStrategy);
                runtimeStrategy.PolicyStrategy = policyStrategy;
                runtimeStrategy.ContextService = contextService;
                ResolveMapReplace(runtimeStrategy, policy);
                strategies.Add(runtimeStrategy);
            }

        if (strategies.Count == 0)
        {
            var runtimeStrategy = createRuntimeStrategy();
            runtimeStrategy.ContextService = contextService;
            strategies.Add(runtimeStrategy);
        }

        return strategies;
    }

    /// <summary>
    ///     Copies every property the runtime strategy shares with the policy strategy, by name. Copying
    ///     the properties rather than listing them means one added to the policy model reaches the
    ///     runtime without a second edit here.
    /// </summary>
    private static void CopyStrategyProperties(object policyStrategy, AbstractFilterStrategy runtimeStrategy)
    {
        var runtimeType = runtimeStrategy.GetType();

        foreach (var property in policyStrategy.GetType().GetProperties())
        {
            var target = runtimeType.GetProperty(property.Name);
            if (target == null || !target.CanWrite) continue;

            // A policy property left unset carries null. Where the runtime property cannot hold one,
            // leave the runtime default in place rather than throwing: that is what "the policy did
            // not say" means.
            var value = property.GetValue(policyStrategy);
            if (value == null && target.PropertyType.IsValueType
                              && Nullable.GetUnderlyingType(target.PropertyType) == null)
                continue;

            target.SetValue(runtimeStrategy, value);
        }
    }

    /// <summary>
    ///     Builds the filter configuration shared by both construction paths, so a filter cannot be
    ///     built without the policy's crypto and FPE settings: the dictionary path omitted them, and a
    ///     dictionary filter asking for <c>CRYPTO_REPLACE</c> threw "Missing crypto encryption
    ///     property" against a policy that supplied one.
    /// </summary>
    private FilterConfiguration BuildConfig(AbstractPolicyFilter policyFilter, PhileasPolicy policy,
        List<AbstractFilterStrategy> strategies)
    {
        var ignored = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (policyFilter.Ignored != null)
            foreach (var term in policyFilter.Ignored)
                ignored.Add(term);
        if (policyFilter.IgnoredFiles != null)
            ignored.UnionWith(PolicyFiles.ReadIgnoredTerms(policyFilter.IgnoredFiles));

        return new FilterConfiguration.Builder()
            .WithStrategies(strategies)
            .WithIgnored(ignored)
            .WithIgnoredPatterns(policyFilter.IgnoredPatterns ?? new List<IgnoredPattern>())
            .WithCrypto(policy.Crypto)
            .WithFpe(policy.Fpe)
            .WithHmac(policy.Hmac)
            .WithHmacCaseInsensitive(policyFilter is Policy.Filters.Identifier identifier
                                     && IsCaseInsensitive(identifier, policy))
            .WithWindowSize(policyFilter.GetWindowSizeOrDefault(DefaultWindowSize))
            .WithPriority(policyFilter.Priority)
            .WithPostFilters(policy.Config.PostFilters)
            .Build();
    }


    // Custom identifiers with one classification share one set of values, so a value is lowercased before it is hashed
    // only when none of them is case-sensitive.
    private static bool IsCaseInsensitive(Policy.Filters.Identifier identifier, PhileasPolicy policy)
    {
        return policy.Identifiers.CustomIdentifiers?
            .Where(other => other.Classification == identifier.Classification)
            .All(other => !other.CaseSensitive) ?? !identifier.CaseSensitive;
    }

    private static AbstractFilterStrategy CreateDictionaryRuntimeStrategy(FilterType filterType)
    {
        return filterType switch
        {
            FilterType.LocationCity => new Filters.Strategies.Rules.CityFilterStrategy(),
            FilterType.LocationCounty => new Filters.Strategies.Rules.CountyFilterStrategy(),
            FilterType.LocationState => new Filters.Strategies.Rules.StateFilterStrategy(),
            FilterType.Hospital => new Filters.Strategies.Rules.HospitalFilterStrategy(),
            FilterType.FirstName => new Filters.Strategies.Rules.FirstNameFilterStrategy(),
            FilterType.Surname => new Filters.Strategies.Rules.SurnameFilterStrategy(),
            FilterType.Identifier => new Filters.Strategies.Rules.IdentifierFilterStrategy(),
            FilterType.Section => new Filters.Strategies.Rules.SectionFilterStrategy(),
            _ => new Filters.Strategies.Rules.CustomDictionaryFilterStrategy()
        };
    }

    private TFilter BuildFilter<TFilter, TStrategy>(
        AbstractPolicyFilter policyFilter, PhileasPolicy policy, IContextService contextService)
        where TFilter : RulesFilter
        where TStrategy : AbstractFilterStrategy, new()
    {
        var config = BuildRegexConfig<TStrategy>(policyFilter, policy, contextService);
        return (TFilter)Activator.CreateInstance(typeof(TFilter), config)!;
    }

    private FilterConfiguration BuildRegexConfig<TStrategy>(
        AbstractPolicyFilter policyFilter, PhileasPolicy policy, IContextService contextService)
        where TStrategy : AbstractFilterStrategy, new()
    {
        // The filter's own strategy list, whose property type differs per filter.
        var policyStrategies = policyFilter.GetType().GetProperty("Strategies")?.GetValue(policyFilter)
            as IEnumerable;

        return BuildConfig(policyFilter, policy,
            BuildStrategies(policyStrategies, () => new TStrategy(), policy, contextService));
    }


    // Shared across generator calls; per-call timeouts are enforced with a CancellationToken in the generator.
    private static readonly HttpClient GeneratorHttpClient = new();

    /// <summary>
    ///     Wires a MAP_REPLACE runtime strategy: builds its lookup table (merging any TSV mapping files with the inline
    ///     mappings) and resolves its generator reference against the policy's <c>generators</c> block. A no-op for any
    ///     other strategy.
    /// </summary>
    private static void ResolveMapReplace(AbstractFilterStrategy strategy, PhileasPolicy policy)
    {
        if (strategy is not StandardFilterStrategy standard) return;
        if (!string.Equals(standard.Strategy, AbstractFilterStrategy.MapReplace, StringComparison.OrdinalIgnoreCase))
            return;

        standard.InitializeMappings(LoadMappingFiles(standard.MappingFiles));

        var generatorName = standard.Generator;
        if (string.IsNullOrEmpty(generatorName)) return;

        if (policy.Generators == null
            || !policy.Generators.TryGetValue(generatorName, out var generator)
            || generator == null)
            // The strategy references a generator that is not defined; it will use its fallback strategy.
            return;

        if (string.Equals(generator.Type, Generator.TypeOllama, StringComparison.OrdinalIgnoreCase))
            standard.ReplacementGenerator = new OllamaReplacementGenerator(generator, GeneratorHttpClient);
        // An unsupported generator type is ignored; the strategy uses its fallback strategy.
    }

    /// <summary>
    ///     Loads the MAP_REPLACE mapping files into a single lookup table. Each file is a TSV with one tab-delimited
    ///     key/value pair per row; a row without a tab is skipped. Later files override earlier ones for a duplicate
    ///     key; inline mappings later override the merged file entries.
    /// </summary>
    private static Dictionary<string, string> LoadMappingFiles(List<string>? mappingFiles)
    {
        var loaded = new Dictionary<string, string>();
        if (mappingFiles == null) return loaded;

        foreach (var fileName in mappingFiles)
        {
            if (!File.Exists(fileName)) continue;

            try
            {
                foreach (var line in File.ReadLines(fileName))
                {
                    if (line.Length == 0) continue;
                    var tab = line.IndexOf('\t');
                    // A row without a tab has no value; skip it rather than mapping to an empty string.
                    if (tab < 0) continue;
                    loaded[line[..tab]] = line[(tab + 1)..];
                }
            }
            catch (IOException)
            {
                // An unreadable mapping file is skipped; the strategy still applies inline mappings and its fallback.
            }
        }

        return loaded;
    }


    private (string FilteredText, IList<IncrementalRedaction> IncrementalRedactions) ApplyReplacements(
        string input, IList<Span> spans)
    {
        var incrementalRedactions = new List<IncrementalRedaction>();
        if (!spans.Any()) return (input, incrementalRedactions);

        // Apply the replacements in ascending start order, tracking the cumulative offset introduced by
        // replacements whose length differs from the original span. The spans do not overlap, so this
        // single left-to-right pass is safe.
        var sb = new StringBuilder(input);
        var offset = 0;

        foreach (var span in spans.OrderBy(s => s.CharacterStart))
        {
            var start = span.CharacterStart + offset;
            var length = span.CharacterEnd - span.CharacterStart;
            sb.Remove(start, length);
            sb.Insert(start, span.Replacement);
            offset += span.Replacement.Length - length;

            if (_incrementalRedactionsEnabled)
            {
                // Hash the document as it stands after this redaction.
                var snapshot = sb.ToString();
                incrementalRedactions.Add(new IncrementalRedaction(Sha256Hex(snapshot), span, snapshot));
            }
        }

        return (sb.ToString(), incrementalRedactions);
    }

    private static string Sha256Hex(string text)
    {
        var bytes = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}