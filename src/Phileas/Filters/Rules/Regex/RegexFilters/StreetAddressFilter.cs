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
///     Regex-based filter that detects street address entities in plain text.
/// </summary>
public class StreetAddressFilter : RegexFilter
{
    // A leading or trailing directional (pre-name "123 N Main St" or post-suffix quadrant "Main St NW").
    private const string Directional =
        "(?:Northeast|Northwest|Southeast|Southwest|North|South|East|West|NE|NW|SE|SW|N|S|E|W)";

    // A directional after the street type is a whole word, so the start of "serves" or "Wednesday" is not one. Unlike in
    // Java, neither is the first letter of "E-mail", "N/A", "w/", or "S&P". Only these, since other punctuation can
    // follow a real one, as in "'12 Oak Street N'" and "12 Oak Street N-Apt 4". See #239.
    private const string TrailingDirectional = @"(?!E-mail|N/A\b|(?-i:w/)|S&P\b)" + Directional + @"\b";

    // Recognized street-type tokens (longer forms before their abbreviations so the fuller match wins).
    private const string StreetType =
        @"(?:Street|St|Avenue|Ave|Boulevard|Blvd|Drive|Dr|Road|Rd|Lane|Ln|Way|Court|Ct|Place|Pl|" +
        @"Circle|Cir|Highway|Hwy|Parkway|Pkwy|Square|Sq|Trail|Trl|Terrace|Ter|Turnpike|Tpke|" +
        @"Expressway|Expy|Freeway|Fwy|Crossing|Xing|Crescent|Cres|Plaza|Plz|Landing|Lndg|" +
        @"Gardens|Garden|Gdns|Commons|Manor|Mnr|Ridge|Rdg|Point|Pt|Grove|Grv|Alley|Aly|" +
        @"Cove|Cv|Bend|Bnd|Loop|Pike|Path|Mews|Row|Run|Walk|Close)";

    // The street types that are abbreviations, so a period after one is part of the word.
    private const string AbbreviatedStreetType =
        @"(?:St|Ave|Blvd|Dr|Rd|Ln|Ct|Pl|Cir|Hwy|Pkwy|Sq|Trl|Ter|Tpke|Expy|Fwy|Xing|Cres|Plz|Lndg|Gdns|Mnr|Rdg|" +
        @"Pt|Grv|Aly|Cv|Bnd)";

    private const string UnitWord = @"(?:Apt|Apartment|Suite|Ste|Unit|Bldg|Building|Floor|Fl|Room|Rm)";

    // One space or tab, including a no-break space. The parts of an address are joined by these and not by line breaks, so
    // a ZIP code ending a line and "Dear Dr." on the next are not an address. See #185.
    private const string Space = @"[\t\p{Zs}]";

    private const string UnitNumber = @"\.?" + Space + "*#?" + Space + "*[A-Za-z0-9-]+";

    // A unit on the street's line, as in "123 Main St, Apt 4B".
    private const string SameLineUnit = @"[,\t\p{Zs}]+(?:" + UnitWord + "|#)" + UnitNumber;

    // Includes the vertical tab and line separator that text copied from a word processor can have.
    private const string LineBreak = @"(?:\r\n|[\n\v\f\r\u0085\u2028\u2029])";

    // A unit alone on the next line, so "Apt 4B" below the street is taken and "Room 5 is booked" is not.
    private const string NextLineUnit =
        @"[,\t\p{Zs}]*" + LineBreak + Space + "*(?:" + UnitWord + "(?![A-Za-z])|#)" + UnitNumber +
        "(?=" + Space + "*(?:" + LineBreak + @"|\z))";

    // Optional secondary unit designator, folded into the span.
    private const string Unit = "(?:" + SameLineUnit + "|" + NextLineUnit + ")?";

    // A period with a unit after it, as in "Main Street. Apt 4B".
    private const string PeriodBeforeUnit =
        @"\.(?=" + Space + "+" + UnitWord + @"(?![A-Za-z])\.?" + Space + "*#?" + Space + @"*[A-Za-z]*\d[A-Za-z0-9-]*\b|" +
        Space + "*#" + Space + @"*\d|" + NextLineUnit + ")";

    // The period after the street type. After an abbreviation, as in "Oak Ave.", it is part of the word. After a full
    // word, as in "Main Street.", it ends the sentence and is left out, unless a unit with a digit follows it, as in
    // "Main Street. Apt 4B", or a unit is alone on the next line. In "Main Street. Unit tests pass", none does. See #297.
    private const string StreetTypePeriod =
        @"(?:(?<=\b" + AbbreviatedStreetType + @")\.|" + PeriodBeforeUnit + ")?";

    // The directional after the street type: "N.W.", whose last period is part of it, or "NW", whose period is not unless
    // a unit follows it.
    private const string PostDirectional =
        @"(?:[NS]\.[EW](?:\.(?!\w)|(?![\w.]))|" + TrailingDirectional + "(?:" + PeriodBeforeUnit + ")?)";

    // House number (with optional range/letter, e.g. 123, 123-125, 123A), optional pre-directional, 1-5
    // street-name words (allowing ordinals like "5th" and saint/abbreviated forms like "St. Charles"),
    // a street type, then optional post-directional and unit.
    private const string StreetAddressPattern =
        @"\b\d{1,6}(?:-\d{1,6})?[A-Za-z]?" + Space + "+" +
        "(?:" + Directional + Space + "+)?" +
        "(?:[A-Za-z0-9'.-]+" + Space + "+){1,5}" +
        StreetType + @"\b" + StreetTypePeriod +
        "(?:" + Space + "+" + PostDirectional + ")?" +
        Unit;

    // Post office box, e.g. "PO Box 1234", "P.O. Box 56", "Post Office Box 789".
    private const string PoBoxPattern =
        @"\b(?:P\.?" + Space + @"?O\.?" + Space + "?Box|Post" + Space + "+Office" + Space + "+Box)" + Space + @"+\d+\b";

    /// <summary>Words near a match that raise its confidence; Phileas for Java's list.</summary>
    private static readonly HashSet<string> ContextualTerms = new() { "address", "location" };

    private static readonly Analyzer StreetAddressAnalyzer = new(ContextualTerms,
        new FilterPattern.Builder().WithPattern(StreetAddressPattern, RegexOptions.IgnoreCase)
            .WithInitialConfidence(0.85).Build(),
        new FilterPattern.Builder().WithPattern(PoBoxPattern, RegexOptions.IgnoreCase)
            .WithInitialConfidence(0.85).Build()
    );

    /// <summary>
    ///     Initializes a new <see cref="StreetAddressFilter" /> with the given configuration.
    /// </summary>
    /// <param name="configuration">Runtime filter configuration.</param>
    public StreetAddressFilter(FilterConfiguration configuration) : base(FilterType.StreetAddress, configuration)
    {
    }

    /// <inheritdoc />
    public override Filtered Filter(PhileasPolicy policy, string context, int piece, string input)
    {
        var spans = FindSpans(policy, StreetAddressAnalyzer, input, context, piece);
        spans = PostFilter(spans, input);
        spans = Span.DropOverlappingSpans(spans);
        return new Filtered(context, piece, spans);
    }
}