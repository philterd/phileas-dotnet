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
using Phileas.Services.Validators;
using PhileasPolicy = Phileas.Policy.Policy;

namespace Phileas.Filters.Rules.Regex.RegexFilters;

/// <summary>
///     Regex-based filter that detects US bank routing (ABA) number entities in plain text: nine digits passing
///     the ABA 3-7-1 checksum.
/// </summary>
public class BankRoutingNumberFilter : RegexFilter
{
    /// <summary>Words near a match that raise its confidence; Phileas for Java's list.</summary>
    private static readonly HashSet<string> ContextualTerms = new() { "routing", "bank" };

    private static readonly Analyzer BankRoutingAnalyzer = new(ContextualTerms,
        new FilterPattern.Builder().WithPattern(@"\b[0-9]{9}\b").WithInitialConfidence(0.95).Build()
    );

    /// <summary>
    ///     Initializes a new <see cref="BankRoutingNumberFilter" /> with the given configuration.
    /// </summary>
    /// <param name="configuration">Runtime filter configuration.</param>
    public BankRoutingNumberFilter(FilterConfiguration configuration) : base(FilterType.BankRoutingNumber,
        configuration)
    {
    }

    /// <inheritdoc />
    public override Filtered Filter(PhileasPolicy policy, string context, int piece, string input)
    {
        var spans = FindSpans(policy, BankRoutingAnalyzer, input, context, piece);
        spans = PostFilter(spans, input);

        // Only a nine-digit run passing the ABA checksum is a routing number, as Phileas for Java checks. Without
        // it every nine-digit number was claimed at 0.95, ahead of an unformatted SSN, ITIN or SIN.
        spans = spans.Where(span => AbaValidator.IsValid(span.Text)).ToList();
        spans = Span.DropOverlappingSpans(spans);
        return new Filtered(context, piece, spans);
    }
}