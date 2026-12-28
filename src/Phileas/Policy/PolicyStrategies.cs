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

/// <summary>
///     Refuses, when a policy is loaded, a strategy whose settings cannot be applied as the policy asks.
/// </summary>
internal static class PolicyStrategies
{
    /// <summary>Throws <see cref="PolicyValidationException" /> when any strategy's settings cannot be applied.</summary>
    public static void Validate(Policy policy)
    {
        var errors = new List<string>();

        PolicyConditions.Walk<AbstractFilterStrategy>(policy, "", (strategy, path, enabled) =>
        {
            var location = string.IsNullOrEmpty(strategy.Id) ? path : $"{path} (id \"{strategy.Id}\")";

            // A disabled filter replaces nothing, so it needs no key, as in Phileas for Java. One enabled after the policy
            // is loaded is checked when it is built.
            if (enabled && HmacSettings.GetError(strategy.Strategy, strategy.FallbackStrategy, strategy.HmacLength,
                    strategy.HmacFormat, policy.Hmac) is { } error)
                errors.Add($"{location}: {error}");

            // Ignoring it would shift each date by zero days and leave it in the output.
            if (strategy is DateFilterStrategy { HasShiftKey: true })
                errors.Add($"{location}: shiftKey is not supported by this version of Phileas, so the dates would not "
                           + "be shifted; use shiftRandom or the shiftDays, shiftMonths and shiftYears settings");
        });

        if (errors.Count > 0)
            throw new PolicyValidationException(errors, "The policy has strategies that cannot be applied");
    }
}
