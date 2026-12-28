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

using Phileas.Services.Validators;

namespace Phileas.Services.Anonymization;

/// <summary>Anonymizes IbanCode tokens.</summary>
public class IbanCodeAnonymizationService : AbstractAnonymizationService
{
    public IbanCodeAnonymizationService(IContextService contextService) : base(contextService) { }

    public IbanCodeAnonymizationService(IContextService contextService, Random random) : base(contextService, random) { }

    public IbanCodeAnonymizationService(IContextService contextService, Random random, AnonymizationMethod method)
        : base(contextService, random, method) { }

    public IbanCodeAnonymizationService(IContextService contextService, Random random, List<string> candidates)
        : base(contextService, random, candidates) { }

    /// <summary>
    ///     A random IBAN laid out like the token: the country code and any spaces are kept, each character of the
    ///     account number is replaced with a random one of the same kind, and the check digits are computed. A
    ///     token that does not begin with a country code and two digits is replaced with a generated IBAN.
    /// </summary>
    protected override string GenerateRealistic(string token)
    {
        if (token.Length < 5 || !char.IsAsciiLetter(token[0]) || !char.IsAsciiLetter(token[1])
            || !char.IsAsciiDigit(token[2]) || !char.IsAsciiDigit(token[3])
            || !token[4..].Any(char.IsAsciiLetterOrDigit))
            return DataGenerator.Iban().Random();

        var country = token[..2];
        var account = ReplaceLikeForLike(token[4..]);
        var compact = string.Concat(account.Where(char.IsAsciiLetterOrDigit));

        return country + Mod97Validator.IbanCheckDigits(country, compact) + account;
    }
}
