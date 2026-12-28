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
///     Regex-based filter that detects Vehicle Identification Number (VIN) entities in plain text.
/// </summary>
public class VinFilter : RegexFilter
{
    /// <summary>Words near a match that raise its confidence; Phileas for Java's list.</summary>
    private static readonly HashSet<string> ContextualTerms = new() { "vin", "car", "truck", "vehicle", "automobile" };

    // Unlike Phileas for Java, the check digit is not checked: a mistyped VIN, or one from a country that does not use check
    // digits, can still identify a vehicle.
    private static readonly Analyzer VinAnalyzer = new(ContextualTerms,
        new FilterPattern.Builder().WithPattern(@"\b[A-HJ-NPR-Z0-9]{17}\b").WithInitialConfidence(0.90).Build()
    );

    /// <summary>
    ///     Initializes a new <see cref="VinFilter" /> with the given configuration.
    /// </summary>
    /// <param name="configuration">Runtime filter configuration.</param>
    public VinFilter(FilterConfiguration configuration) : base(FilterType.Vin, configuration)
    {
    }

    /// <inheritdoc />
    public override Filtered Filter(PhileasPolicy policy, string context, int piece, string input)
    {
        var spans = FindSpans(policy, VinAnalyzer, input, context, piece);
        spans = PostFilter(spans, input);
        spans = Span.DropOverlappingSpans(spans);
        return new Filtered(context, piece, spans);
    }
}