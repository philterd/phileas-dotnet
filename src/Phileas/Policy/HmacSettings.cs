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

using Phileas.Policy.Filters.Strategies;

namespace Phileas.Policy;

/// <summary>Checks the settings of <c>HMAC_SHA256_REPLACE</c>, whether a policy is loaded from JSON or built in code.</summary>
internal static class HmacSettings
{
    /// <summary>How many hex characters are kept when a strategy does not set <c>hmacLength</c>: all of them.</summary>
    public const int DefaultLength = 64;

    /// <summary>The fewest hex characters a strategy may keep.</summary>
    public const int MinLength = 16;

    /// <summary>The template used when a strategy does not set <c>hmacFormat</c>: the token alone.</summary>
    public const string DefaultFormat = "%h";

    /// <summary>Returns what is wrong with a strategy's settings, or <see langword="null" />. Never includes the key.</summary>
    public static string? GetError(string? strategy, string? fallbackStrategy, int? length, string? format, Hmac? hmac)
    {
        if (IsHmac(strategy) || (Is(strategy, AbstractFilterStrategy.MapReplace) && IsHmac(fallbackStrategy)))
        {
            if (string.IsNullOrEmpty(hmac?.Key))
                return "HMAC_SHA256_REPLACE needs the policy's hmac key";
            if (string.IsNullOrEmpty(hmac.GetKey()))
                return $"the hmac key names the environment variable {hmac.Key["env:".Length..]}, which is not set or is empty";
        }

        if (length is < MinLength or > DefaultLength)
            return $"hmacLength is {length}; it must be from {MinLength} to {DefaultLength}";

        // %v would write the original value.
        if (format != null && (!format.Contains("%h", StringComparison.Ordinal)
                               || format.Contains("%v", StringComparison.Ordinal)))
            return "hmacFormat must contain %h and must not contain %v";

        return null;
    }

    private static bool IsHmac(string? strategy) => Is(strategy, AbstractFilterStrategy.HmacSha256Replace);

    private static bool Is(string? strategy, string name)
        => string.Equals(strategy, name, StringComparison.OrdinalIgnoreCase);
}
