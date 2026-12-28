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
///     Detects DEA registration numbers: two capital letters, or a capital letter and 9, followed by seven digits, kept
///     only when the last digit is the check digit. Mirrors the Java <c>DeaNumberFilter</c>.
/// </summary>
public class DeaNumberFilter : RegexFilter
{
    private const string Pattern =
        IdentifierSeparators.NotWordBefore + "[A-Z][A-Z9][0-9]{7}" + IdentifierSeparators.NotWordAfter;

    private static readonly Analyzer DeaNumberAnalyzer = new(
        new HashSet<string> { "dea", "registration" },
        new FilterPattern.Builder().WithPattern(Pattern).WithInitialConfidence(0.90).Build());

    /// <summary>Initializes a new <see cref="DeaNumberFilter" /> with the given configuration.</summary>
    /// <param name="configuration">Runtime filter configuration.</param>
    public DeaNumberFilter(FilterConfiguration configuration) : base(FilterType.DeaNumber, configuration)
    {
    }

    /// <inheritdoc />
    public override Filtered Filter(PhileasPolicy policy, string context, int piece, string input) =>
        new(context, piece, PostFilter(FindSpans(policy, DeaNumberAnalyzer, input, context, piece), input));

    private protected override bool Accepts(string input, int characterStart, int characterEnd,
        FilterPattern filterPattern) =>
        CheckDigit(input.AsSpan(characterStart + 2, 6)) == input[characterEnd - 1] - '0';

    /// <summary>
    ///     The check digit for the first six digits of a DEA number: the last digit of the sum of the first, third, and
    ///     fifth digits plus twice the sum of the second, fourth, and sixth.
    /// </summary>
    internal static int CheckDigit(ReadOnlySpan<char> sixDigits)
    {
        var sum = 0;
        for (var i = 0; i < 6; i++)
            sum += (sixDigits[i] - '0') * (i % 2 == 0 ? 1 : 2);

        return sum % 10;
    }
}
