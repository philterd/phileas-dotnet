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

using Phileas.Model;
using PhileasPolicy = Phileas.Policy.Policy;

namespace Phileas.Filters.Rules.Regex.RegexFilters;

/// <summary>
///     Regex-based filter that detects US Social Security Number (SSN) entities in plain text.
/// </summary>
public class SsnFilter : RegexFilter
{
    private const string Digit = IdentifierSeparators.Digit;
    private const string Space = IdentifierSeparators.HorizontalSpace;

    /// <summary>Words near a match that raise its confidence; Phileas for Java's list.</summary>
    // "social security" is two words, so "social insurance", a Canadian SIN term, does not also raise an SSN.
    private static readonly HashSet<string> ContextualTerms = new() { "ssn", "social security", "ssid" };

    // The digits of each group when written one to a box, with the area, group and serial checks.
    private static readonly string[] SpacedArea =
        ["(?!0" + Space + "0" + Space + "0|6" + Space + "6" + Space + "6|9)" + Digit, Digit, Digit];

    private static readonly string[] SpacedGroup = ["(?!0" + Space + "0)" + Digit, Digit];

    private static readonly string[] SpacedSerial =
        ["(?!0" + Space + "0" + Space + "0" + Space + "0)" + Digit, Digit, Digit, Digit];

    // SSNs and ITINs side by side, one digit to a box, as in the dependents table on Form 1040.
    private static readonly FilterPattern SpacedRunPattern = new FilterPattern.Builder()
        .WithPattern(IdentifierSeparators.SpacedRun)
        .WithInitialConfidence(IdentifierSeparators.SpacedRunConfidence).Build();

    private static readonly Analyzer SsnAnalyzer = new(ContextualTerms,
        new FilterPattern.Builder()
            // Both separators are hyphens (wrapped across a line break or not), both one horizontal
            // space, or both absent. The fragments are shared with EinFilter, ItinFilter and
            // CanadaSinFilter through IdentifierSeparators.
            //
            // A match may not begin or end partway through a longer run of digits. Repeating the SSN
            // between the boundaries keeps SSNs written with nothing between them redacted, as one
            // span covering the run, while a run that does not divide evenly into SSNs (an account
            // number, say) still matches nothing. Bounded as in Phileas for Java (philterd/phileas#343).
            .WithPattern(IdentifierSeparators.NotWordBefore
                         + "(?:" + IdentifierSeparators.Join("(?!000|666|9" + Digit + "{2})" + Digit + "{3}",
                             "(?!00)" + Digit + "{2}", "(?!0000)" + Digit + "{4}") + "){1,8}"
                         + IdentifierSeparators.NotWordAfter
                         // Or one digit to a box, as in Form 1040's SSN fields, with the same area,
                         // group and serial checks.
                         + "|" + IdentifierSeparators.SpacedDigits([.. SpacedArea, .. SpacedGroup, .. SpacedSerial]))
            .WithInitialConfidence(0.90).Build(),
        // One digit to a box with wider gaps or a dash between the groups of boxes, as on Form W-7.
        new FilterPattern.Builder()
            .WithPattern(IdentifierSeparators.SpacedDigitGroups(SpacedArea, SpacedGroup, SpacedSerial))
            .WithInitialConfidence(IdentifierSeparators.SpacedDigitGroupsConfidence).Build(),
        SpacedRunPattern
    );

    /// <summary>
    ///     Initializes a new <see cref="SsnFilter" /> with the given configuration.
    /// </summary>
    /// <param name="configuration">Runtime filter configuration.</param>
    public SsnFilter(FilterConfiguration configuration) : base(FilterType.Ssn, configuration)
    {
    }

    /// <summary>Takes each SSN from a run of side-by-side values, leaving the ITINs to <see cref="ItinFilter" />.</summary>
    private protected override IEnumerable<(int Start, int End)> Parts(FilterPattern filterPattern, string input,
        int start, int end)
    {
        return filterPattern == SpacedRunPattern
            ? IdentifierSeparators.SpacedRunParts(input, start, end, itins: false)
            : base.Parts(filterPattern, input, start, end);
    }

    /// <inheritdoc />
    public override Filtered Filter(PhileasPolicy policy, string context, int piece, string input)
    {
        var spans = FindSpans(policy, SsnAnalyzer, input, context, piece);
        spans = PostFilter(spans, input);
        spans = Span.DropOverlappingSpans(spans);
        return new Filtered(context, piece, spans);
    }
}
