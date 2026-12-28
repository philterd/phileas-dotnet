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
///     Detects Medicare Beneficiary Identifiers (MBI) in the format CMS publishes: eleven characters, a digit from 1 to 9,
///     then letters in the 2nd, 5th, 8th, and 9th positions, a letter or digit in the 3rd and 6th, and digits in the
///     rest, never using S, L, O, I, B, or Z. Written unformatted or in the card's grouping (<c>1EG4-TE5-MK73</c>). The
///     MBI has no check digit. Mirrors the Java <c>MbiFilter</c>.
/// </summary>
public class MbiFilter : RegexFilter
{
    /// <summary>The letters an MBI uses: A to Z without S, L, O, I, B, and Z.</summary>
    internal const string Letters = "ACDEFGHJKMNPQRTUVWXY";

    private const string Letter = "[" + Letters + "]";
    private const string LetterOrDigit = "[" + Letters + "0-9]";

    // Both of the card's hyphens, or neither.
    private const string Pattern =
        "(?<![A-Za-z0-9_-])[1-9]" + Letter + LetterOrDigit + "[0-9](-?)" + Letter + LetterOrDigit + @"[0-9]\1" + Letter
        + Letter + "[0-9]{2}(?![A-Za-z0-9_-])";

    private static readonly Analyzer MbiAnalyzer = new(
        new HashSet<string> { "mbi", "medicare", "beneficiary" },
        new FilterPattern.Builder().WithPattern(Pattern).WithInitialConfidence(0.90).Build());

    /// <summary>Initializes a new <see cref="MbiFilter" /> with the given configuration.</summary>
    /// <param name="configuration">Runtime filter configuration.</param>
    public MbiFilter(FilterConfiguration configuration) : base(FilterType.Mbi, configuration)
    {
    }

    /// <inheritdoc />
    public override Filtered Filter(PhileasPolicy policy, string context, int piece, string input) =>
        new(context, piece, PostFilter(FindSpans(policy, MbiAnalyzer, input, context, piece), input));
}
