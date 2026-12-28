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
///     Regex-based filter that detects currency amount entities in plain text.
/// </summary>
public class CurrencyFilter : RegexFilter
{
    /// <summary>Words near a match that raise its confidence; Phileas for Java's list.</summary>
    private static readonly HashSet<string> ContextualTerms = new() { "dollars", "amount", "euros", "pounds", "yen", "rupees", "currency", "price", "cost", "fee", "balance" };

    private const string H = IdentifierSeparators.HorizontalSpace;
    private const string SymbolCharacters = @"$\u20AC\u00A3\u00A5\u20B9";
    private const string Symbol = "[" + SymbolCharacters + "]";

    // An amount written before its symbol or code. It starts at the start of the run of digits and separators and is
    // matched atomically, so a long run is read once.
    private const string AmountBefore = "(?<![0-9.," + SymbolCharacters + "])(?>[0-9.,]+)(?<=[0-9])";
    private const string AmountAfter = "[0-9.,]*[0-9]";

    // An amount before a currency name. A symbol or a leading decimal point is part of it ("$100 dollars",
    // ".50 dollars").
    private const string Number = @"(?<![\w" + SymbolCharacters + "])(?<![0-9][.,])(?:" + Symbol + H + @"*)?(?:\.(?=[0-9]))?"
                                  + "(?>[0-9]+)(?>(?:[.,]+[0-9]+)*)";

    private const string Suffix = @"(?:k|m|bn?)\b";
    private const string OptionalSuffix = "(?>(?:" + Suffix + ")?)";
    private const string ScaleWord = "(?:thousand|million|billion|trillion)";

    // A comma or period with two or three digits after the last one ("3,000", "250.50"), as amounts of money are
    // written, so "1.5 hours" and "2.5 years" are not amounts. Any decimal is allowed before a k, M, B, or bn suffix.
    // Atomic so a dosage such as "2.55MG" cannot backtrack to "2.5" to get past the dosage guard.
    private const string GroupedOrDecimalAmount =
        "(?>[0-9.,]*[.,](?>[0-9]{2,3})(?![.,]?[0-9])|(?=[0-9]*[.,])(?>[0-9.,]+)(?<=[0-9])(?=" + Suffix + "))";

    private const string DosageUnits =
        "mg|mcg|g|kg|ml|l|cc|iu|mmol|meq|units?|tablets?|tabs?|caps?|capsules?|drops?|puffs?|patches|doses?"
        + "|tsp|tbsp|oz|cm|mm|steps?|min(?:ute)?s?|h(?:ou)?rs?|days?|weeks?|wks?|months?|y(?:ea)?rs?";

    // A word in capitals next to an ambiguous code means the text is written in capitals, where "TRY" and "RUB" are
    // words, or that the number is a lab value ("BNP 1,200 CHF exacerbation"). The pronoun "I" does not count.
    private const string CapitalizedWord = @"(?-i:(?!I\b)(?>\p{Lu}+))\b";
    private const string DosageGuard = "(?!" + H + "*(?:" + DosageUnits + @")\b)(?!" + H + "*" + CapitalizedWord + ")";
    private const string LabValueGuard = @"(?<![0-9.,])(?<!\b(?-i:\p{Lu}{2,10})" + H + ")";

    // Codes identified in any case ("500 eur"), and those identified in uppercase only.
    private const string IsoCodes = "USD|EUR|GBP|JPY|CAD|AUD|INR";
    private const string UppercaseIsoCodes = "SEK|NOK|CZK|HUF|NZD|HKD|SGD|KRW|MXN|BRL|ZAR|BGN|ISK|UAH|HRK";

    // Codes that are also abbreviations ("PLN" for plan, "CNY" for Chinese New Year, "DKK" for a gene). They are
    // uppercase only and, before the amount, follow the rules for the ambiguous codes.
    private const string AbbreviationIsoCodes = "DKK|PLN|CNY";

    // Codes that are also words, names, or abbreviations ("try", "Ron", "CHF" for heart failure). They are uppercase
    // only and need a comma or period in the number, so "CHF 3,000" matches and "CHF 3 years" does not.
    private const string AmbiguousIsoCodes = "RUB|TRY|RON|CHF";

    private const string PrefixIso = "(?:" + IsoCodes + "|(?-i:" + UppercaseIsoCodes + "))";
    private const string SuffixIso = "(?:" + IsoCodes + "|(?-i:" + UppercaseIsoCodes + "|" + AbbreviationIsoCodes + "))";
    private const string AmbiguousPrefixIso = "(?-i:" + AmbiguousIsoCodes + "|" + AbbreviationIsoCodes + ")";
    private const string AmbiguousSuffixIso = "(?-i:" + AmbiguousIsoCodes + ")";
    private const string AnyIso = "(?:" + SuffixIso + "|" + AmbiguousSuffixIso + ")";

    private static readonly string[] Nationalities =
    {
        @"U\.S\.", "US", @"U\.K\.", "UK",
        "American", "Australian", "Austrian", "Belgian", "British", "Bulgarian", "Canadian", "Chinese", "Croatian",
        "Cypriot", "Czech", "Czechoslovak", "Danish", "Dutch", "Egyptian", "English", "Estonian", "European",
        "Finnish", "French", "German", "Gibraltar", "Greek", "Hungarian", "Icelandic", "Indian", "Irish", "Italian",
        "Japanese", "Lebanese", "Maltese", "Mexican", "Norwegian", "Polish", "Portuguese", "Romanian", "Russian",
        "Scottish", "Slovak", "Spanish", "Sudanese", "Swedish", "Swiss", "Syrian", "Turkish", "Ukrainian"
    };

    // "US pounds" are a weight, not a currency.
    private static readonly string[] NotBeforePoundsOrCrowns = { @"U\.S\.", "US", "American" };

    private const string StandaloneName =
        "(?:pounds?" + H + "+sterling|dollars?|cents?|euros?|yen|yuan|rupees?|francs?|schillings?"
        + @"|kronor|kroner|krona|krone|koruny|korunas?|korun|zlotys?|z\u0142otys?|forints?|rubles?|roubles?|liras?|lire"
        + "|pesetas?|guilders?|drachmas?|kunas?|hryvnias?|pesos?|rands?)";

    // Bare "pounds" and "crowns" are usually a weight and dental crowns, so they need a nationality in front ("British
    // pounds", "Swedish crowns") or "pounds sterling". Without a nationality, "Cent" and "Rand" in title case are names
    // ("50 Cent", "3 Rand").
    private static readonly string CurrencyName =
        "(?:" + NationalityPrefix(Nationalities.Except(NotBeforePoundsOrCrowns)) + "(?:pounds?(?:" + H + "+sterling)?|crowns?)"
        + "|" + NationalityPrefix(Nationalities) + StandaloneName
        + @"|(?!(?-i:Cent|Rand)\b)" + StandaloneName
        + "|(?-i:German|Deutsche|Finnish|GERMAN|DEUTSCHE|FINNISH)" + H + "+marks?)";

    // Phileas for Java's patterns, and four more: two for a code with no space before it, and two for a scale word before
    // or after a currency.
    private static readonly Analyzer CurrencyAnalyzer = new(ContextualTerms,
        // A symbol first: €1,450.00, € 1.500,00, $35.53, $1.5M, $5 million, $3,450.75 USD
        Pattern(Symbol + @"\s*" + AmountAfter + @"(?:\s?" + ScaleWord + "|" + OptionalSuffix + @")(?:\s*" + AnyIso + @"\b)?"),
        // A symbol last: 1.450,00 €, 5000 ¥
        Pattern(AmountBefore + @"\s*" + Symbol + "(?![0-9])"),
        // A code first: GBP 250.00, USD 1.5M, USD .50
        Pattern(@"\b" + PrefixIso + @"\b\s*" + AmountAfter + OptionalSuffix),
        // An ambiguous code first: TRY 3,000, PLN 3,000
        Pattern(@"\b" + AmbiguousPrefixIso + @"\b(?>\s*)" + GroupedOrDecimalAmount + OptionalSuffix + DosageGuard),
        // A code last: .50 USD, 500 EUR, 235,000 SEK
        Pattern(AmountBefore.Replace(SymbolCharacters, "") + OptionalSuffix + @"\s+" + SuffixIso + @"\b"),
        // An ambiguous code last: 3,000 TRY, 250.00 CHF
        Pattern(LabValueGuard + GroupedOrDecimalAmount + OptionalSuffix + @"\s+" + AmbiguousSuffixIso + @"\b(?!" + H + "+"
                + CapitalizedWord + ")"),
        // A code last with no space: 500USD, 3,000CHF. Only in capitals and after a number that stands alone, since
        // "cad" is also the end of many hexadecimal values.
        Pattern(@"(?<![\w.,])(?>[0-9.,]+)(?<=[0-9])(?-i:" + IsoCodes + "|" + UppercaseIsoCodes + "|" + AbbreviationIsoCodes + @")\b"),
        Pattern(@"(?<!\w)" + LabValueGuard + GroupedOrDecimalAmount + AmbiguousSuffixIso + @"\b(?!" + H + "+" + CapitalizedWord + ")"),
        // A currency name: 235,000 Swedish crowns, 5,000 euros
        Pattern(Number + H + "+" + CurrencyName + @"\b"),
        // USD 5 million, CHF 5 million
        Pattern(@"\b" + AnyIso + @"\b\s*" + AmountAfter + H + "?" + ScaleWord + @"\b"),
        // 5 million euros, 5 million USD, 5 million €
        Pattern(Number + H + "?" + ScaleWord + @"\b(?:\s*" + Symbol + @"(?![0-9])|\s*" + AnyIso + @"\b|" + H + "+" + CurrencyName
                + @"\b)")
    );

    private static FilterPattern Pattern(string pattern)
    {
        return new FilterPattern.Builder()
            .WithPattern(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            .WithInitialConfidence(0.80).Build();
    }

    // A nationality is capitalized ("Polish" or "POLISH"), so "2 polish crowns" is not read as currency.
    private static string NationalityPrefix(IEnumerable<string> nationalities)
    {
        var names = nationalities.SelectMany(name => new[] { name, name.ToUpperInvariant() }).Distinct();
        return "(?:new" + H + "+)?(?-i:" + string.Join("|", names) + ")" + H + "+(?:new" + H + "+)?";
    }

    /// <summary>
    ///     Initializes a new <see cref="CurrencyFilter" /> with the given configuration.
    /// </summary>
    /// <param name="configuration">Runtime filter configuration.</param>
    public CurrencyFilter(FilterConfiguration configuration) : base(FilterType.Currency, configuration)
    {
    }

    /// <inheritdoc />
    public override Filtered Filter(PhileasPolicy policy, string context, int piece, string input)
    {
        var spans = FindSpans(policy, CurrencyAnalyzer, input, context, piece);
        spans = PostFilter(spans, input);
        spans = Span.DropOverlappingSpans(spans);
        return new Filtered(context, piece, spans);
    }
}