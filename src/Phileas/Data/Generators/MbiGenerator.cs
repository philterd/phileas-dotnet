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

/// <summary>Generates random Medicare Beneficiary Identifiers (MBI) in the format CMS publishes, unformatted.</summary>
public class MbiGenerator : IGenerator<string>
{
    private const string Letters = MbiFilter.Letters;
    private const string Digits = "0123456789";

    // The characters allowed in each of the eleven positions.
    private static readonly string[] Positions =
    [
        "123456789", Letters, Letters + Digits, Digits, Letters, Letters + Digits, Digits, Letters, Letters, Digits, Digits
    ];

    private readonly Random _random;

    /// <summary>Creates a new <see cref="MbiGenerator" />.</summary>
    public MbiGenerator(Random random)
    {
        _random = random;
    }

    /// <inheritdoc />
    public string Random()
    {
        return string.Concat(Positions.Select(allowed => allowed[_random.Next(allowed.Length)]));
    }

    /// <inheritdoc />
    public long PoolSize() => Positions.Aggregate(1L, (size, allowed) => size * allowed.Length);
}
