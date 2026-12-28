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

/// <summary>Anonymizes PassportNumber tokens.</summary>
public class PassportNumberAnonymizationService : AbstractAnonymizationService
{
    public PassportNumberAnonymizationService(IContextService contextService) : base(contextService) { }

    public PassportNumberAnonymizationService(IContextService contextService, Random random) : base(contextService, random) { }

    public PassportNumberAnonymizationService(IContextService contextService, Random random, AnonymizationMethod method)
        : base(contextService, random, method) { }

    public PassportNumberAnonymizationService(IContextService contextService, Random random, List<string> candidates)
        : base(contextService, random, candidates) { }

    // The two-digit prefixes of the US passport numbers the passport filter detects.
    private static readonly string[] UsPrefixes =
    {
        "01", "02", "03", "04", "05", "06", "07", "08", "09", "10", "11", "12", "13", "14", "15", "16", "17",
        "20", "21", "30", "40", "50", "60", "80", "90"
    };

    /// <summary>
    ///     A random passport number with the token's shape. A token that begins with two digits and is not a
    ///     nine-digit number is given one of the US prefixes, so the passport filter would detect the replacement.
    /// </summary>
    protected override string GenerateRealistic(string token)
    {
        var replaced = ReplaceLikeForLike(token);

        return token.Length > 2 && char.IsDigit(token[0]) && char.IsDigit(token[1])
               && !(token.Length == 9 && token.All(char.IsAsciiDigit))
            ? UsPrefixes[Random.Next(UsPrefixes.Length)] + replaced[2..]
            : replaced;
    }
}
