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

namespace Phileas.Services.Anonymization;

/// <summary>
///     Anonymizes Medicare Beneficiary Identifier (MBI) tokens with a random value that passes the filter's own check, in the card's grouping when the token uses it.
/// </summary>
public class MbiAnonymizationService : AbstractAnonymizationService
{
    public MbiAnonymizationService(IContextService contextService) : base(contextService) { }

    public MbiAnonymizationService(IContextService contextService, Random random) : base(contextService, random) { }

    public MbiAnonymizationService(IContextService contextService, Random random, AnonymizationMethod method)
        : base(contextService, random, method) { }

    public MbiAnonymizationService(IContextService contextService, Random random, List<string> candidates)
        : base(contextService, random, candidates) { }

    protected override string GenerateRealistic(string token)
    {
        var mbi = DataGenerator.Mbi().Random();
        return token.Contains('-') ? $"{mbi[..4]}-{mbi[4..7]}-{mbi[7..]}" : mbi;
    }
}
