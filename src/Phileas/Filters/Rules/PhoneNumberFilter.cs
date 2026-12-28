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
using System.Text.RegularExpressions;
using Phileas.Model;
using PhoneNumbers;
using PhileasPolicy = Phileas.Policy.Policy;
// Alias the policy model: the libphonenumber namespace PhoneNumbers declares its own PhoneNumber type.
using PolicyPhoneNumber = Phileas.Policy.Filters.PhoneNumber;
// Alias the BCL type: the sibling namespace Phileas.Filters.Rules.Regex otherwise shadows the name `Regex`.
using SysRegex = System.Text.RegularExpressions.Regex;

namespace Phileas.Filters.Rules;

/// <summary>
///     Detects phone numbers with Google's libphonenumber (the maintained <c>libphonenumber-csharp</c> port),
///     scanning text with <see cref="PhoneNumberUtil.FindNumbers(string, string, PhoneNumberUtil.Leniency, long)" />.
///     Text is scanned once per configured region (the policy's <c>region</c> property, <c>US</c> by default) at the
///     configured leniency (the policy's <c>leniency</c> property, <see cref="PhoneNumberUtil.Leniency.POSSIBLE" /> by
///     default), and the results are merged and de-duplicated. A
///     <c>+</c>-prefixed international number is found regardless of region, matching the Java Phileas phone filter.
///     This is a scanner, not a regex filter: it extends <see cref="RulesFilter" /> directly.
/// </summary>
public class PhoneNumberFilter : RulesFilter
{
    // A fully NANP-formatted number (optional country code, 3-3-4 grouping). A found number that matches is
    // scored highest; other found numbers are scored by length, mirroring the Java PhoneNumberRulesFilter.
    /// <summary>Words near a match that raise its confidence; Phileas for Java's list.</summary>
    private static readonly HashSet<string> ContextualTerms = new() { "phone", "telephone", "fax", "cell", "mobile" };

    private static readonly SysRegex NanpPattern =
        new(@"^(\+\d{1,2}\s)?\(?\d{3}\)?[\s.-]\d{3}[\s.-]\d{4}$", RegexOptions.Compiled,
            RegexDefaults.MatchTimeout);

    // A bare "1" country code followed by a phone-formatted number punctuated with the same separator throughout,
    // such as "1-112-997-5633". Without a "+", libphonenumber strips the "1" as the country code and then an area
    // code's leading "1" as a national prefix, leaving too few digits for a possible number, so the match is
    // dropped (#176). A number punctuated differently from the "1", as in "Item 1 112-997-5633", is not rewritten.
    private const string BareCountryCode = @"(?<![0-9+])1([-. ])(?=\(?[0-9]{3}\)?\1[0-9]{3}\1[0-9]{4})";

    // The digits a number needs before a period for the period to end the number rather than separate its groups,
    // as in "412. 555. 0187". Seven is the length of a North American local number.
    private const int MinDigitsBeforeNumberEnd = 7;

    private static readonly PhoneNumberUtil PhoneUtil = PhoneNumberUtil.GetInstance();

    private static readonly HashSet<int> SupportedCallingCodes = new(PhoneUtil.GetSupportedCallingCodes());

    private readonly PhoneNumberUtil.Leniency _leniency;

    // The first configured region that uses country code 1, or null when none does.
    private readonly string? _northAmericanRegion;

    private readonly List<string> _regions;

    /// <summary>
    ///     Initializes a new <see cref="PhoneNumberFilter" /> with the given configuration and the default
    ///     region (<see cref="PolicyPhoneNumber.DefaultRegion" />).
    /// </summary>
    /// <param name="configuration">Runtime filter configuration.</param>
    public PhoneNumberFilter(FilterConfiguration configuration) : this(configuration, null)
    {
    }

    /// <summary>Initializes a new <see cref="PhoneNumberFilter" /> with the given configuration and regions.</summary>
    /// <param name="configuration">Runtime filter configuration.</param>
    /// <param name="regions">
    ///     The ISO 3166-1 alpha-2 region(s) used to interpret numbers written without a <c>+</c> country code.
    ///     <see langword="null" /> or empty falls back to <see cref="PolicyPhoneNumber.DefaultRegion" />.
    /// </param>
    public PhoneNumberFilter(FilterConfiguration configuration, IEnumerable<string>? regions)
        : this(configuration, regions, PhoneNumberUtil.Leniency.POSSIBLE)
    {
    }

    /// <summary>
    ///     Initializes a new <see cref="PhoneNumberFilter" /> with the given configuration, regions and leniency.
    /// </summary>
    /// <param name="configuration">Runtime filter configuration.</param>
    /// <param name="regions">
    ///     The ISO 3166-1 alpha-2 region(s) used to interpret numbers written without a <c>+</c> country code.
    ///     <see langword="null" /> or empty falls back to <see cref="PolicyPhoneNumber.DefaultRegion" />.
    /// </param>
    /// <param name="leniency">The libphonenumber leniency every scan uses.</param>
    public PhoneNumberFilter(FilterConfiguration configuration, IEnumerable<string>? regions,
        PhoneNumberUtil.Leniency leniency)
        : base(FilterType.PhoneNumber, configuration)
    {
        _leniency = leniency;
        var configured = regions?.Where(region => !string.IsNullOrWhiteSpace(region)).ToList();
        _regions = configured is { Count: > 0 }
            ? configured
            : new List<string> { PolicyPhoneNumber.DefaultRegion };
        _northAmericanRegion = _regions.FirstOrDefault(region => PhoneUtil.GetCountryCodeForRegion(region) == 1);
    }

    /// <inheritdoc />
    public override Filtered Filter(PhileasPolicy policy, string context, int piece, string input)
    {
        var spans = new List<Span>();

        if (!policy.Identifiers.HasFilter(FilterType))
            return new Filtered(context, piece, spans);

        // Scan once per configured region and merge the results. A "+"-prefixed number is found under every
        // region and a bare national-format number may match in several, so overlapping matches are de-duplicated.
        var matches = new List<PhoneNumberMatch>();
        foreach (var region in _regions)
            matches.AddRange(FindNumbers(input, region));

        // Also scan, once, a copy in which a bare "1" country code becomes "+1", so "1-112-997-5633" is found as
        // "+1 112-997-5633" is. "1-" and "+1" are the same length, so offsets in the copy are offsets in the input.
        // Only when a configured region uses country code 1, so a policy for another region does not read these as
        // North American numbers. Java keeps a copy's match only where the input had none, but this libphonenumber
        // port finds "112 997 5633" in "1 112 997 5633", which Java does not, so here the copy's match replaces it.
        if (_northAmericanRegion != null)
            AddBareCountryCodeMatches(input, matches);

        foreach (var match in Dedupe(matches))
        {
            // From the input rather than RawString, which is the rewritten text for a match found in the copy.
            var text = input.Substring(match.Start, match.Length);
            var start = match.Start;
            var end = match.Start + match.Length;

            // Confidence mirrors the Java filter: a cleanly NANP-formatted match scores highest; other found
            // numbers (e.g. international formats) score by length.
            var confidence = ApplyContextualTerms(ContextualTerms,
                CompiledRegex.Run(NanpPattern, regex => regex.IsMatch(text)) ? 0.95 : text.Length > 14 ? 0.75 : 0.60,
                input, start, end);

            var window = GetWindow(input, start, end);
            var replacement = GetReplacement(policy, context, text, window, confidence, Classification, null);
            if (replacement == null) continue; // no strategy's condition was satisfied: leave it

            var span = Span.Make(start, end, FilterType, context, confidence, text,
                replacement.Value, replacement.Salt, IsIgnored(text), replacement.Applied, window, Priority,
                replacement.Color);
            span.Replacer = token => GetReplacement(policy, context, token, window, confidence, Classification, null,
                conditionToken: text);
            spans.Add(span);
        }

        var filtered = PostFilter(spans, input);
        filtered = Span.DropOverlappingSpans(filtered);
        return new Filtered(context, piece, filtered);
    }

    /// <summary>
    ///     Finds the numbers in <paramref name="text" /> for <paramref name="region" />, as libphonenumber does, but
    ///     without a number running across the end of a sentence. libphonenumber reads <c>.</c> and whitespace as
    ///     separators, so in <c>SSN 123-45-6789. 57-year-old male.</c> it finds <c>123-45-6789. 57</c> (#190), and in
    ///     a run of numbers such as <c>(412) 555-0187. 412-555-0188. 78 people</c> it can find nothing at all. So a
    ///     same-length copy is also scanned, in which every period that ends a number is replaced by <c>;</c>, which
    ///     libphonenumber does not read as part of a number.
    /// </summary>
    private List<PhoneNumberMatch> FindNumbers(string text, string region)
    {
        var matches = PhoneUtil.FindNumbers(text, region, _leniency, long.MaxValue).ToList();

        var numberEnds = FindNumberEnds(text, 0, text.Length);
        if (numberEnds.Count == 0) return matches;

        var copy = text.ToCharArray();
        foreach (var position in numberEnds)
            copy[position] = ';';

        var copyMatches = PhoneUtil.FindNumbers(new string(copy), region, _leniency, long.MaxValue).ToList();

        // Drop the text's matches that run across the end of a number: one with enough digits before it in the match
        // itself, or one where a number in the copy ends, as "316717. 78" does in "07840 316717. 78 people".
        var copyEnds = copyMatches.Select(match => match.Start + match.Length).ToHashSet();
        var confirmedEnds = numberEnds.Where(copyEnds.Contains).ToList();
        var kept = matches.Where(match =>
        {
            var end = match.Start + match.Length;
            var next = confirmedEnds.BinarySearch(match.Start);
            if (next < 0) next = ~next;
            return (next == confirmedEnds.Count || confirmedEnds[next] >= end) &&
                   FindNumberEnds(text, match.Start, end).Count == 0;
        }).ToList();

        // Keep a match from the copy only where it takes in whole every kept match it overlaps, because the copy can
        // be cut inside a number, as after "412" in "412-555-0187 412. 555. 0188". Both lists are in text order.
        var found = new List<PhoneNumberMatch>(kept);
        var first = 0;
        foreach (var match in copyMatches)
        {
            var end = match.Start + match.Length;
            while (first < kept.Count && kept[first].Start + kept[first].Length <= match.Start) first++;

            var takesInWhole = true;
            for (var i = first; i < kept.Count && kept[i].Start < end; i++)
                takesInWhole &= match.Start <= kept[i].Start && kept[i].Start + kept[i].Length <= end;

            if (takesInWhole) found.Add(match);
        }

        return found;
    }

    /// <summary>
    ///     Returns the positions, from <paramref name="start" /> up to <paramref name="end" />, of the periods that
    ///     end a number: a period after a digit and before whitespace, including a non-breaking space, with at least
    ///     <see cref="MinDigitsBeforeNumberEnd" /> digits before it, counted from <paramref name="start" /> or the
    ///     last period that ended a number. A country code after a <c>+</c> is not counted, nor is a leading <c>1</c>
    ///     when a configured region uses country code 1. With fewer digits the period is one of the number's
    ///     separators, so <c>412. 555. 0187</c> stays whole and in <c>412. 555. 0187. 57</c> only the period after
    ///     <c>0187</c> ends the number.
    /// </summary>
    private List<int> FindNumberEnds(string text, int start, int end)
    {
        var ends = new List<int>();
        var digits = new List<int>();
        var international = false;

        for (var i = start; i < end; i++)
        {
            var c = text[i];
            if (char.IsDigit(c))
            {
                digits.Add(CharUnicodeInfo.GetDecimalDigitValue(c));
            }
            else if (c == '+' && digits.Count == 0)
            {
                international = true;
            }
            else if (c == '.' && i > start && char.IsDigit(text[i - 1]) && i + 1 < end &&
                     char.IsWhiteSpace(text[i + 1]))
            {
                if (digits.Count - CountryCodeLength(digits, international) < MinDigitsBeforeNumberEnd) continue;

                ends.Add(i);
                digits.Clear();
                international = false;
            }
            else if (!IsSeparator(c))
            {
                digits.Clear();
                international = false;
            }
        }

        return ends;
    }

    private static bool IsSeparator(char c)
    {
        return char.IsWhiteSpace(c) || c is '.' or '-' or '(' or ')' or '/';
    }

    /// <summary>
    ///     The number of leading digits that are a country code: the first one to three digits after a <c>+</c> that
    ///     are a known calling code, which are prefix-free, or a leading <c>1</c> when a configured region uses
    ///     country code 1, since no North American area code starts with 1.
    /// </summary>
    private int CountryCodeLength(List<int> digits, bool international)
    {
        if (!international)
            return _northAmericanRegion != null && digits.Count > 0 && digits[0] == 1 ? 1 : 0;

        var countryCode = 0;
        for (var length = 1; length <= 3 && length <= digits.Count; length++)
        {
            countryCode = countryCode * 10 + digits[length - 1];
            if (SupportedCallingCodes.Contains(countryCode)) return length;
        }

        return 0;
    }

    /// <summary>
    ///     Scans a copy of <paramref name="input" /> in which each bare <c>1</c> country code is written <c>+1</c>,
    ///     and adds the numbers found there that include a rewritten <c>1</c>. Matches elsewhere in the copy are the
    ///     input's own and are left alone. A timeout is recorded rather than thrown, so a number this scan would have
    ///     found is reported as unsearched instead of silently missed.
    /// </summary>
    private void AddBareCountryCodeMatches(string input, List<PhoneNumberMatch> matches)
    {
        List<int> rewrites;
        try
        {
            rewrites = SysRegex.Matches(input, BareCountryCode, RegexOptions.None, RegexTimeout)
                .Select(match => match.Index).ToList();
        }
        catch (RegexMatchTimeoutException)
        {
            RecordRegexTimeout($"{FilterType} pattern '{BareCountryCode}'");
            return;
        }

        if (rewrites.Count == 0) return;

        var copy = input.ToCharArray();
        foreach (var index in rewrites)
        {
            copy[index] = '+';
            copy[index + 1] = '1';
        }

        foreach (var match in FindNumbers(new string(copy), _northAmericanRegion!))
        {
            var end = match.Start + match.Length;
            if (!rewrites.Any(index => match.Start <= index && index < end)) continue;

            // Replace the input's matches inside this one, so the "1" joins the span where the input found only the
            // rest ("112 997 5633" in "1 112 997 5633"); drop this one where it only partly overlaps a match.
            var overlapping = matches.Where(m => match.Start < m.Start + m.Length && m.Start < end).ToList();
            if (overlapping.Any(m => m.Start < match.Start || m.Start + m.Length > end)) continue;

            matches.RemoveAll(overlapping.Contains);
            matches.Add(match);
        }
    }

    /// <summary>
    ///     Merges the matches found across the configured regions, removing overlapping ones. When two matches
    ///     overlap the better one is kept: a valid number beats a merely-possible one, and among equally-valid
    ///     matches the longer span wins. Mirrors the Java <c>PhoneNumberRulesFilter</c>.
    /// </summary>
    private static List<PhoneNumberMatch> Dedupe(List<PhoneNumberMatch> matches)
    {
        // Best-first ordering so a greedy sweep keeps the strongest match in each overlapping cluster.
        var sorted = new List<PhoneNumberMatch>(matches);
        sorted.Sort((a, b) =>
        {
            var aValid = PhoneUtil.IsValidNumber(a.Number);
            var bValid = PhoneUtil.IsValidNumber(b.Number);
            if (aValid != bValid) return aValid ? -1 : 1;
            if (a.Length != b.Length) return b.Length.CompareTo(a.Length);
            return a.Start.CompareTo(b.Start);
        });

        var kept = new List<PhoneNumberMatch>();
        foreach (var candidate in sorted)
        {
            var overlaps = kept.Any(accepted =>
                candidate.Start < accepted.Start + accepted.Length &&
                accepted.Start < candidate.Start + candidate.Length);

            if (!overlaps) kept.Add(candidate);
        }

        // Restore document order so emitted spans are left-to-right.
        kept.Sort((a, b) => a.Start.CompareTo(b.Start));

        return kept;
    }
}
