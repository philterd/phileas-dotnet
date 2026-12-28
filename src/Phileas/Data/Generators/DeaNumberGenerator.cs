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

/// <summary>Generates random DEA registration numbers, ending in their check digit.</summary>
public class DeaNumberGenerator : IGenerator<string>
{
    private readonly Random _random;

    /// <summary>Creates a new <see cref="DeaNumberGenerator" />.</summary>
    public DeaNumberGenerator(Random random)
    {
        _random = random;
    }

    /// <inheritdoc />
    public string Random()
    {
        var six = _random.Next(1_000_000).ToString("D6");
        return $"{Letter()}{Letter()}{six}{DeaNumberFilter.CheckDigit(six)}";

        char Letter() => (char)('A' + _random.Next(26));
    }

    /// <inheritdoc />
    public long PoolSize() => 26 * 26 * 1_000_000L;
}
