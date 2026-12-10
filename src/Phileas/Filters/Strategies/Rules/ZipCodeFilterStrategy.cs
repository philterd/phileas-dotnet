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
using Phileas.Model.Metadata;
using Phileas.Policy;

namespace Phileas.Filters.Strategies.Rules;

/// <summary>
///     Runtime filter strategy for ZIP code detection. Delegates to
///     <see cref="Phileas.Filters.Strategies.StandardFilterStrategy" /> with <c>FilterType.ZipCode</c>.
///     Adds <see cref="AbstractFilterStrategy.ZeroLeading" /> and <see cref="AbstractFilterStrategy.SafeHarbor" />.
/// </summary>
public class ZipCodeFilterStrategy : StandardFilterStrategy
{
    // 45 CFR 164.514(b)(2)(i)(B): three digits may be kept only for an area of more than 20,000 people.
    private const int SafeHarborPopulation = 20_000;

    private static readonly Lazy<ZipCodeMetadataService> ZipCodeMetadata = new(() => new ZipCodeMetadataService());

    /// <inheritdoc />
    public override Replacement GetReplacement(string context, string token, string[] window, double confidence,
        string? classification, FilterPattern? filterPattern, Crypto? crypto, Fpe? fpe)
    {
        if (string.Equals(Strategy, ZeroLeading, StringComparison.OrdinalIgnoreCase) && token.Length >= 5)
            return new Replacement("000" + token[3..5], string.Empty);

        if (string.Equals(Strategy, SafeHarbor, StringComparison.OrdinalIgnoreCase))
            return new Replacement(SafeHarborPrefix(token), string.Empty);

        return GetStandardReplacement(context, token, window, confidence, classification, filterPattern, crypto, fpe,
            FilterType.ZipCode);
    }

    private static string SafeHarborPrefix(string token)
    {
        if (token.Length < 3) return "000";

        var prefix = token[..3];
        return ZipCodeMetadata.Value.GetPopulationForPrefix(prefix) > SafeHarborPopulation ? prefix : "000";
    }
}