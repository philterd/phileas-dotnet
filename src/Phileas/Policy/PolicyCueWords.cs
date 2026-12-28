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
using Phileas.Policy.Filters;

namespace Phileas.Policy;

/// <summary>
///     Checks the cue word filters of a policy, so one that could find nothing, or whose pattern cannot be used, is
///     refused when the policy is loaded.
/// </summary>
internal static class PolicyCueWords
{
    /// <summary>Throws <see cref="PolicyValidationException" /> when a cue word filter cannot work as written.</summary>
    public static void Validate(Policy policy)
    {
        var errors = new List<string>();
        Check(policy.Identifiers?.HealthPlanMemberId, "/identifiers/healthPlanMemberId", errors);
        Check(policy.Identifiers?.MedicalRecordNumber, "/identifiers/medicalRecordNumber", errors);
        Check(policy.Identifiers?.DeviceIdentifier, "/identifiers/deviceIdentifier", errors);

        if (errors.Count > 0)
            throw new PolicyValidationException(errors, "The policy has cue word settings that cannot be applied");
    }

    private static void Check(AbstractCueWordPolicyFilter? filter, string location, List<string> errors)
    {
        if (filter == null) return;

        if (!filter.DefaultCueWords && filter.CueWords?.Any(cueWord => !string.IsNullOrWhiteSpace(cueWord)) != true)
            errors.Add(location + "/defaultCueWords: false needs at least one entry in cueWords, since otherwise no "
                       + "value could follow a cue word");

        for (var i = 0; i < (filter.Patterns?.Count ?? 0); i++)
            if (PatternError(filter.Patterns![i]) is { } reason)
                errors.Add($"{location}/patterns/{i}: {reason}");
    }

    // The reason never quotes the pattern, which may hold a value from the data.
    private static string? PatternError(string? pattern)
    {
        if (string.IsNullOrEmpty(pattern)) return "the pattern is empty";

        try
        {
            _ = new Regex(pattern, RegexOptions.None, RegexDefaults.MatchTimeout);
        }
        catch (RegexParseException e)
        {
            return $"the pattern is not a valid .NET regular expression ({e.Error} at offset {e.Offset})";
        }

        return HasNestedClass(pattern)
            ? "the pattern has a [ or && inside a character class, which Java and .NET read differently; escape the "
              + "character, or write the class without it"
            : null;
    }

    // Java reads [a-z&&[^aeiou]] as an intersection and [a[bc]] as a union. .NET compiles both and means something else.
    private static bool HasNestedClass(string pattern)
    {
        var inClass = false;
        for (var i = 0; i < pattern.Length; i++)
        {
            switch (pattern[i])
            {
                case '\\':
                    i++;
                    break;
                case '[' when inClass:
                case '&' when inClass && i + 1 < pattern.Length && pattern[i + 1] == '&':
                    return true;
                case '[':
                    inClass = true;
                    break;
                case ']':
                    inClass = false;
                    break;
            }
        }

        return false;
    }
}
