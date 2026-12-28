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

using System.Collections.Concurrent;
using Phileas.Model;
using Phileas.Services.Validators;
using Rx = System.Text.RegularExpressions.Regex;
using RegexOptions = System.Text.RegularExpressions.RegexOptions;
using PhileasPolicy = Phileas.Policy.Policy;

namespace Phileas.Filters.Rules.Regex.RegexFilters;

/// <summary>
///     Regex-based filter that detects credit card number entities in plain text.
///     <para>
///         Detection happens in two stages. The patterns match any number of 12 to 19 digits, separators
///         allowed between them, and the issuer prefix is checked afterwards along with the Luhn
///         checksum as part of <c>onlyValidCreditCardNumbers</c>. Keeping issuer prefixes out of the
///         pattern is deliberate: when they were in it, a card in a range the pattern did not list went
///         undetected rather than merely unvalidated, which is the worse way for a redaction filter to
///         fail. Mastercard's 2221-2720 range had been missing since it opened in 2017.
///     </para>
///     <para>
///         The consequence is that <c>onlyValidCreditCardNumbers</c> carries more weight than its name
///         suggests. With it on, which is the default, only issuer-shaped numbers passing the checksum
///         are kept. With it off, every number of 12 to 19 digits is, which is when
///         <c>ignoreWhenInUnixTimestamp</c> becomes worth enabling.
///     </para>
/// </summary>
public class CreditCardFilter : RegexFilter
{
    /// <summary>
    ///     A number of 13 to 16 digits with any spaces or hyphens. It ends at the first word boundary from the
    ///     13th digit on, so an expiration date or a security code after a card is not taken with it. The digit
    ///     class is spelled out because .NET's <c>\d</c> spans every Unicode decimal digit, which would let a
    ///     fullwidth-digit run be redacted as a card whenever validation is switched off. Issuer prefixes are
    ///     left to <see cref="IsKnownBrand" />.
    /// </summary>
    private const string SeparatedCard = @"(?:[0-9][ -]*?){13,16}";

    /// <summary>A number of 12 to 19 digits with no separators. Whatever digits are near it, it is one number.</summary>
    private const string UnseparatedCard = @"\b[0-9]{12,19}\b";

    /// <summary>
    ///     As many digits as there are up to 19, for a longer card with separators. It neither starts nor ends at
    ///     a hyphen between digits, so it is not cut out of two phone numbers next to each other.
    /// </summary>
    private const string LongestSeparatedCard = @"(?<![0-9]-)\b[0-9](?:(?>[ -]*)[0-9]){11,18}\b(?!-[0-9])";

    /// <summary>Words near a match that raise its confidence; Phileas for Java's list.</summary>
    private static readonly HashSet<string> ContextualTerms = new() { "credit", "card", "american express", "amex", "discover", "jcb", "diners" };

    // Each network's leading digits and lengths, as in Phileas for Java, applied after the separators are
    // stripped. Sources:
    // Discover, Diners Club, and JCB: the IIN range table in Discover Global Network's compliance update,
    // https://web.archive.org/web/20170822221741/https://www.discovernetwork.com/downloads/IPP_VAR_Compliance.pdf
    // Maestro 6390 and 67: https://developer.mastercard.com/bin-lookup/documentation/support/
    // The others: https://en.wikipedia.org/wiki/Payment_card_number
    private static readonly Rx BrandedNumber = new(
        @"^(?:4[0-9]{12}(?:[0-9]{3}){0,2}"                                    // Visa, 13, 16, or 19 digits
        + @"|(?:5[1-5][0-9]{2}|222[1-9]|22[3-9][0-9]|2[3-6][0-9]{2}|27[01][0-9]|2720)[0-9]{12}" // Mastercard, 16
        + @"|3[47][0-9]{13}"                                                  // American Express, 15
        + @"|3(?:0[0-5][0-9]|095|[689][0-9]{2})[0-9]{10,15}"                  // Diners Club, 14 to 19
        + @"|6(?:011|4[4-9][0-9]|5[0-9]{2})[0-9]{12,15}"                      // Discover, 16 to 19
        + @"|(?:2131|1800)[0-9]{11}"                                          // JCB, 15
        + @"|35[0-9]{14,17}"                                                  // JCB, 16 to 19
        + @"|62[0-9]{14,17}"                                                  // UnionPay, 16 to 19
        + @"|220[0-4][0-9]{12,15}"                                            // Mir, 16 to 19
        + @"|(?:5018|5020|5038|5893|6304|6390|67[0-9]{2})[0-9]{8,15}"         // Maestro, 12 to 19
        + @"|(?:508|60[0-9]|65[0-9]|8[12][0-9])[0-9]{13})$",                  // RuPay, 16
        RegexOptions.None, RegexDefaults.MatchTimeout);

    /// <summary>
    ///     A thirteen-digit epoch millisecond count, with any separate digits that were matched after it. No
    ///     card number begins this way. Under a brand-agnostic pattern such a run is a
    ///     candidate, which is what <c>ignoreWhenInUnixTimestamp</c> exists to suppress.
    /// </summary>
    private static readonly Rx UnixTimestamp = new(@"^1[5-8][0-9]{11}(?:[ -].*)?$", RegexOptions.None,
        RegexDefaults.MatchTimeout);

    /// <summary>
    ///     Analyzers are keyed by the options that change the pattern, so each distinct configuration
    ///     compiles once per process rather than once per request.
    /// </summary>
    private static readonly ConcurrentDictionary<bool, Analyzer> Analyzers = new();

    private readonly bool _ignoreWhenInUnixTimestamp;
    private readonly bool _onlyValidCreditCardNumbers;
    private readonly bool _onlyWordBoundaries;

    /// <summary>
    ///     Initializes a new <see cref="CreditCardFilter" /> with the given configuration.
    /// </summary>
    /// <param name="configuration">Runtime filter configuration.</param>
    /// <param name="onlyValidCreditCardNumbers">Keep only issuer-shaped numbers that pass Luhn.</param>
    /// <param name="onlyWordBoundaries">Require the number to sit on a word boundary.</param>
    /// <param name="ignoreWhenInUnixTimestamp">Drop digit runs that look like a Unix timestamp.</param>
    public CreditCardFilter(FilterConfiguration configuration, bool onlyValidCreditCardNumbers = true,
        bool onlyWordBoundaries = true, bool ignoreWhenInUnixTimestamp = false)
        : base(FilterType.CreditCard, configuration)
    {
        _onlyValidCreditCardNumbers = onlyValidCreditCardNumbers;
        _onlyWordBoundaries = onlyWordBoundaries;
        _ignoreWhenInUnixTimestamp = ignoreWhenInUnixTimestamp;
    }

    /// <summary>Whether <paramref name="text" /> is, or begins with, a Unix timestamp in epoch milliseconds.</summary>
    internal static bool IsUnixTimestamp(string text)
    {
        return UnixTimestamp.IsMatch(text);
    }

    /// <summary>Whether the digits of <paramref name="text" /> carry a known issuer prefix.</summary>
    internal static bool IsKnownBrand(string text)
    {
        return BrandedNumber.IsMatch(Digits(text));
    }

    private static string Digits(string text)
    {
        return new string(text.Where(char.IsAsciiDigit).ToArray());
    }

    // The Java filter's confidence modifiers: a hyphen against the number lowers it to 0.6, or 0.5 with one
    // on both sides. Without word boundaries a number standing between spaces or hyphens gains 0.2. See
    // philterd/phileas-dotnet#159.
    private static List<ConfidenceModifier> ConfidenceModifiers(bool onlyWordBoundaries)
    {
        var modifiers = new List<ConfidenceModifier>
        {
            new() { Condition = ConfidenceCondition.CharacterSequenceBefore, Characters = "-", Confidence = 0.6 },
            new() { Condition = ConfidenceCondition.CharacterSequenceAfter, Characters = "-", Confidence = 0.6 },
            new() { Condition = ConfidenceCondition.CharacterSequenceSurrounding, Characters = "-", Confidence = 0.5 }
        };
        if (!onlyWordBoundaries)
            modifiers.Add(new ConfidenceModifier
            {
                Condition = ConfidenceCondition.CharacterRegexSurrounding,
                MatchingPattern = new Rx(@"^[\s\-]$"),
                ConfidenceDelta = 0.2
            });
        return modifiers;
    }

    private static Analyzer AnalyzerFor(bool onlyWordBoundaries)
    {
        return Analyzers.GetOrAdd(onlyWordBoundaries, wordBoundaries =>
        {
            // Without the boundaries a number embedded in a longer token is still found, at the cost
            // of precision, so it carries a lower initial confidence. The lookahead form lets
            // overlapping candidates be found, matching the Java filter. Only this pattern looks inside a
            // longer run of digits: with 12 to 19 digits from every position, too many numbers would pass
            // the checks by chance, and a longer one that overlaps the card would hide it.
            var confidence = wordBoundaries ? 0.90 : 0.70;
            var modifiers = ConfidenceModifiers(wordBoundaries);

            FilterPattern.Builder Pattern(string pattern) => new FilterPattern.Builder()
                .WithPattern(pattern).WithInitialConfidence(confidence).WithConfidenceModifiers(modifiers);

            var separatedCard = wordBoundaries
                ? Pattern(@"\b" + SeparatedCard + @"\b")
                : Pattern("(?=(" + SeparatedCard + "))").WithGroupNumber(1);

            return new Analyzer(ContextualTerms, separatedCard.Build(), Pattern(UnseparatedCard).Build(),
                Pattern(LongestSeparatedCard).Build());
        });
    }

    /// <inheritdoc />
    public override Filtered Filter(PhileasPolicy policy, string context, int piece, string input)
    {
        var spans = FindSpans(policy, AnalyzerFor(_onlyWordBoundaries), input, context, piece);
        spans = PostFilter(spans, input);

        // Ordered as in the Java filter: the timestamp guard runs first, so it still applies when
        // validation is switched off, which is exactly when the shape pattern is at its noisiest.
        if (_ignoreWhenInUnixTimestamp)
            spans = spans.Where(span => !IsUnixTimestamp(span.Text)).ToList();

        // Validation is both halves: a known issuer prefix and the Luhn checksum. Luhn alone would
        // admit roughly one in ten arbitrary digit runs.
        if (_onlyValidCreditCardNumbers)
            spans = spans.Where(span => IsKnownBrand(span.Text) && LuhnValidator.IsValid(span.Text))
                .ToList();

        // The patterns can find the same card with and without the digits after it.
        spans = Span.DropOverlappingSpans(spans);
        return new Filtered(context, piece, spans);
    }
}