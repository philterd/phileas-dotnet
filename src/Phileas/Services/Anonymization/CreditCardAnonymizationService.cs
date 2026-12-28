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
using Phileas.Data.Generators;
using Phileas.Model;

namespace Phileas.Services.Anonymization;

/// <summary>Anonymizes CreditCard tokens.</summary>
public class CreditCardAnonymizationService : AbstractAnonymizationService
{
    // The leading digits that identify a network, as the credit card filter checks them. For RuPay's 60 a third
    // digit is kept, so the replacement does not become a Discover number.
    private static readonly Regex NetworkPrefix = new(
        "^(?:222[1-9]|22[3-9][0-9]|2[3-6][0-9]{2}|27[01][0-9]|2720|220[0-4]|2131|1800|3095|6011|5018|5020|5038|5893|6304|6390"
        + "|30[0-5]|64[4-9]|508|60[02-9]"
        + "|3[4-9]|5[1-5]|6[257]|8[12]"
        + "|[0-9])", RegexOptions.None, RegexDefaults.MatchTimeout);

    public CreditCardAnonymizationService(IContextService contextService) : base(contextService) { }

    public CreditCardAnonymizationService(IContextService contextService, Random random) : base(contextService, random) { }

    public CreditCardAnonymizationService(IContextService contextService, Random random, AnonymizationMethod method)
        : base(contextService, random, method) { }

    public CreditCardAnonymizationService(IContextService contextService, Random random, List<string> candidates)
        : base(contextService, random, candidates) { }

    /// <summary>
    ///     A random card number laid out like the token: the same length and separators, the same network (its
    ///     leading digits are kept), random digits in between, and a valid Luhn check digit. A token with too few
    ///     digits to be a card number is replaced with a generated one.
    /// </summary>
    protected override string GenerateRealistic(string token)
    {
        var digits = token.Where(char.IsAsciiDigit).ToArray();
        if (digits.Length < 12)
            return new CreditCardNumberGenerator(Random, true).Random();

        for (var i = NetworkPrefixLength(new string(digits)); i < digits.Length - 1; i++)
            digits[i] = (char)('0' + Random.Next(10));
        digits[^1] = LuhnCheckDigit(digits);

        return InTokenFormat(token, new string(digits));
    }

    /// <summary>How many leading digits identify the network; one for a number of no known network.</summary>
    internal static int NetworkPrefixLength(string digits)
    {
        return NetworkPrefix.Match(digits).Length;
    }

    /// <summary>The Luhn check digit for every digit but the last.</summary>
    private static char LuhnCheckDigit(char[] digits)
    {
        var sum = 0;
        var doubled = true;
        for (var i = digits.Length - 2; i >= 0; i--)
        {
            var value = digits[i] - '0';
            if (doubled)
                value = value > 4 ? value * 2 - 9 : value * 2;
            sum += value;
            doubled = !doubled;
        }

        return (char)('0' + (10 - sum % 10) % 10);
    }
}
