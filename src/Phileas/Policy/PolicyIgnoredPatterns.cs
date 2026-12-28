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

using System.Text.RegularExpressions;
using Phileas.Model;

namespace Phileas.Policy;

/// <summary>
///     Checks the <c>ignoredPatterns</c> of a policy and its filters, so one that is not a regular expression
///     is refused when the policy is loaded, rather than failing on the first document with a value to compare.
/// </summary>
internal static class PolicyIgnoredPatterns
{
    /// <summary>Throws <see cref="PolicyValidationException" /> when an ignored pattern does not compile.</summary>
    public static void Validate(Policy policy)
    {
        var errors = new List<string>();
        PolicyConditions.Walk<IgnoredPattern>(policy, "", (ignored, path, enabled) =>
        {
            if (ignored.Pattern == null) return;

            try
            {
                _ = new Regex(ignored.Pattern, RegexOptions.None, RegexDefaults.MatchTimeout);
            }
            catch (RegexParseException e)
            {
                // The pattern is not quoted, since it may hold a value from the data.
                errors.Add($"{path}/pattern: the pattern is not a valid .NET regular expression ({e.Error} at offset "
                           + $"{e.Offset})");
            }
        });

        if (errors.Count > 0)
            throw new PolicyValidationException(errors, "The policy has ignored patterns that cannot be applied");
    }
}
