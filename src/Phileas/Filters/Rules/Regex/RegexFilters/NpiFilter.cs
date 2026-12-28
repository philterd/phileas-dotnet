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
///     Detects US National Provider Identifiers (NPI): ten digits beginning with 1 or 2, kept only when the last digit is
///     the NPI check digit. Mirrors the Java <c>NpiFilter</c>.
/// </summary>
public class NpiFilter : RegexFilter
{
    private const string Pattern = IdentifierSeparators.NotWordBefore + "[12][0-9]{9}" + IdentifierSeparators.NotWordAfter;

    private static readonly Analyzer NpiAnalyzer = new(
        new HashSet<string> { "npi", "provider" },
        new FilterPattern.Builder().WithPattern(Pattern).WithInitialConfidence(0.90).Build());

    /// <summary>Initializes a new <see cref="NpiFilter" /> with the given configuration.</summary>
    /// <param name="configuration">Runtime filter configuration.</param>
    public NpiFilter(FilterConfiguration configuration) : base(FilterType.Npi, configuration)
    {
    }

    /// <inheritdoc />
    public override Filtered Filter(PhileasPolicy policy, string context, int piece, string input) =>
        new(context, piece, PostFilter(FindSpans(policy, NpiAnalyzer, input, context, piece), input));

    private protected override bool Accepts(string input, int characterStart, int characterEnd,
        FilterPattern filterPattern) =>
        CheckDigit(input.AsSpan(characterStart, 9)) == input[characterEnd - 1] - '0';

    /// <summary>
    ///     The check digit for the first nine digits of an NPI: the Luhn check digit of the number with the prefix 80840,
    ///     as CMS specifies.
    /// </summary>
    internal static int CheckDigit(ReadOnlySpan<char> nineDigits)
    {
        // What the digits 80840 add to the sum.
        var sum = 24;
        for (var i = 0; i < 9; i++)
        {
            var digit = nineDigits[i] - '0';
            if (i % 2 == 0)
            {
                digit *= 2;
                if (digit > 9) digit -= 9;
            }

            sum += digit;
        }

        return (10 - sum % 10) % 10;
    }
}
