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

using Phileas.Filters.Rules.Regex.RegexFilters;

namespace Phileas.Data.Generators;

/// <summary>Generates random National Provider Identifiers (NPI), ending in the NPI check digit.</summary>
public class NpiGenerator : IGenerator<string>
{
    private readonly Random _random;

    /// <summary>Creates a new <see cref="NpiGenerator" />.</summary>
    public NpiGenerator(Random random)
    {
        _random = random;
    }

    /// <inheritdoc />
    public string Random()
    {
        var nine = $"{_random.Next(1, 3)}{_random.Next(100_000_000):D8}";
        return nine + NpiFilter.CheckDigit(nine);
    }

    /// <inheritdoc />
    public long PoolSize() => 2 * 100_000_000L;
}
