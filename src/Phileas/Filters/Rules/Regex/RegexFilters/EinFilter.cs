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
using PhileasPolicy = Phileas.Policy.Policy;

namespace Phileas.Filters.Rules.Regex.RegexFilters;

/// <summary>
///     Regex-based filter that detects US Employer Identification Number (EIN) entities in plain text. The form is
///     <c>NN-NNNNNNN</c> (two digits, a hyphen, seven digits), which is also the shape of a taxpayer identification
///     number written for an employer, so this filter and not <see cref="SsnFilter" /> is what detects a TIN. The
///     hyphen position distinguishes it from an SSN (<c>NNN-NN-NNNN</c>), so the hyphenated form needs no cue word.
///     The spaced form (<c>NN NNNNNNN</c>) and the bare nine-digit form are detected only next to a cue word
///     (<c>EIN</c>, <c>FEIN</c>, <c>Employer Identification Number</c>, <c>Tax ID</c> or <c>TIN</c>), because
///     without one a nine-digit run could be an SSN; see philterd/phileas-dotnet#309.
///     <para>
///         The separator and boundary fragments come from <see cref="IdentifierSeparators" />, shared with
///         <see cref="SsnFilter" />, so the two filters agree on which hyphens count, on an identifier wrapped across
///         a line break, and on what a digit is.
///     </para>
/// </summary>
public class EinFilter : RegexFilter
{
    private const string Digit = IdentifierSeparators.Digit;

    /// <summary>Words near a match that raise its confidence; the Java port's list.</summary>
    private static readonly HashSet<string> ContextualTerms = new() { "ein", "fein", "employer", "tax" };

    // The cue words that license the spaced and bare forms, the same list as the Java and Python
    // ports (philterd/phileas#674, philterd/phileas-python#203). Longest first, so the phrase is
    // preferred over any shorter cue it contains.
    private const string CueWord =
        "(?:employer" + IdentifierSeparators.HorizontalSpace + "+identification"
        + IdentifierSeparators.HorizontalSpace + "+number|tax" + IdentifierSeparators.HorizontalSpace
        + "+id|ein|fein|tin)";

    // Between a cue word and the number: punctuation and horizontal space, and the linking words
    // of "EIN is ..." / "... is the EIN". No other word may intervene, so a cue elsewhere in the
    // sentence does not license a bare nine-digit run.
    private const string CueGap =
        "(?:" + IdentifierSeparators.HorizontalSpace + "|[:=#()\\-])*(?:(?:is|was)"
        + IdentifierSeparators.HorizontalSpace + "+(?:the" + IdentifierSeparators.HorizontalSpace + "+)?)?"
        + "(?:" + IdentifierSeparators.HorizontalSpace + "|[:=#()\\-])*";

    // The spaced and bare forms, captured on their own so the span covers the number and not the
    // cue word. The boundaries keep the match out of a longer run of digits or a hyphenated
    // identifier, as for the hyphenated form.
    private const string CueLicensedNumber =
        "(" + IdentifierSeparators.NotWordOrHyphenBefore
        + "(?:" + Digit + "{2}" + IdentifierSeparators.HorizontalSpace + "+" + Digit + "{7}|" + Digit + "{9})"
        + IdentifierSeparators.NotWordOrHyphenAfter + ")";

    private static readonly Analyzer EinAnalyzer = new(ContextualTerms,
        new FilterPattern.Builder()
            .WithPattern(IdentifierSeparators.NotWordOrHyphenBefore
                         + Digit + "{2}" + IdentifierSeparators.Wrap + Digit + "{7}"
                         + IdentifierSeparators.NotWordOrHyphenAfter)
            .WithInitialConfidence(0.95).Build(),
        // Cue word before the number: "EIN 82 1234567", "Tax ID: 821234567".
        new FilterPattern.Builder()
            .WithPattern(IdentifierSeparators.NotWordBefore + CueWord + "(?![0-9A-Za-z_])"
                         + CueGap + CueLicensedNumber, RegexOptions.IgnoreCase)
            .WithGroupNumber(1)
            .WithInitialConfidence(0.95).Build(),
        // Cue word after the number: "82 1234567 (EIN)", "821234567 is the EIN".
        new FilterPattern.Builder()
            .WithPattern(CueLicensedNumber + CueGap
                         + CueWord + "(?![0-9A-Za-z_])", RegexOptions.IgnoreCase)
            .WithGroupNumber(1)
            .WithInitialConfidence(0.95).Build()
    );

    /// <summary>
    ///     The two-digit prefixes the IRS currently issues (the campus/online codes from the IRS "How EINs are
    ///     Assigned and Valid EIN Prefixes" list). Used only when <c>onlyValidPrefixes</c> is enabled.
    /// </summary>
    private static readonly HashSet<string> ValidPrefixes = new()
    {
        "01", "02", "03", "04", "05", "06",
        "10", "11", "12", "13", "14", "15", "16",
        "20", "21", "22", "23", "24", "25", "26", "27",
        "30", "31", "32", "33", "34", "35", "36", "37", "38", "39",
        "40", "41", "42", "43", "44", "45", "46", "47", "48",
        "50", "51", "52", "53", "54", "55", "56", "57", "58", "59",
        "60", "61", "62", "63", "64", "65", "66", "67", "68",
        "71", "72", "73", "74", "75", "76", "77",
        "80", "81", "82", "83", "84", "85", "86", "87", "88",
        "90", "91", "92", "93", "94", "95", "98", "99"
    };

    private readonly bool _onlyValidPrefixes;

    /// <summary>
    ///     Initializes a new <see cref="EinFilter" /> with the given configuration.
    /// </summary>
    /// <param name="configuration">Runtime filter configuration.</param>
    /// <param name="onlyValidPrefixes">
    ///     When <see langword="true" />, keep only matches whose two-digit prefix is one the IRS currently issues.
    /// </param>
    public EinFilter(FilterConfiguration configuration, bool onlyValidPrefixes = false)
        : base(FilterType.Ein, configuration)
    {
        _onlyValidPrefixes = onlyValidPrefixes;
    }

    /// <inheritdoc />
    public override Filtered Filter(PhileasPolicy policy, string context, int piece, string input)
    {
        var spans = FindSpans(policy, EinAnalyzer, input, context, piece);
        spans = PostFilter(spans, input);

        if (_onlyValidPrefixes)
            spans = spans.Where(span => span.Text.Length >= 2 && ValidPrefixes.Contains(span.Text[..2])).ToList();

        spans = Span.DropOverlappingSpans(spans);
        return new Filtered(context, piece, spans);
    }
}
