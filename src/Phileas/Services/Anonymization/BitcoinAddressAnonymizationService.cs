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

using Phileas.Data.Generators;

namespace Phileas.Services.Anonymization;

/// <summary>Anonymizes BitcoinAddress tokens.</summary>
public class BitcoinAddressAnonymizationService : AbstractAnonymizationService
{
    public BitcoinAddressAnonymizationService(IContextService contextService) : base(contextService) { }

    public BitcoinAddressAnonymizationService(IContextService contextService, Random random) : base(contextService, random) { }

    public BitcoinAddressAnonymizationService(IContextService contextService, Random random, AnonymizationMethod method)
        : base(contextService, random, method) { }

    public BitcoinAddressAnonymizationService(IContextService contextService, Random random, List<string> candidates)
        : base(contextService, random, candidates) { }

    /// <summary>
    ///     A random address of the same form as the token, with a valid checksum: a legacy address beginning with
    ///     the same 1 or 3, or a segregated witness address of the same version and length. An upper-case
    ///     segregated witness address stays upper case.
    /// </summary>
    protected override string GenerateRealistic(string token)
    {
        var generator = new BitcoinAddressGenerator(Random);

        if (token.StartsWith("bc1", StringComparison.OrdinalIgnoreCase))
        {
            // A version 0 address is 42 characters for a 20-byte program and 62 for a 32-byte one.
            var address = token.StartsWith("bc1p", StringComparison.OrdinalIgnoreCase)
                ? generator.Segwit(1, 32)
                : generator.Segwit(0, token.Length > 42 ? 32 : 20);

            return token == token.ToUpperInvariant() ? address.ToUpperInvariant() : address;
        }

        return generator.Legacy(token.StartsWith('3')
            ? BitcoinAddressGenerator.P2ShVersion
            : BitcoinAddressGenerator.P2PkhVersion);
    }
}
