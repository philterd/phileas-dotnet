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

using System.Text.Json;

namespace Phileas.Policy;

/// <summary>
///     Refuses a policy that sets something the policy schema defines but this library does not read yet. Loading it
///     would drop the setting and could leave values the policy redacts in the output.
/// </summary>
internal static class UnsupportedSettings
{
    /// <summary>The location of each setting. Remove one when the library supports it.</summary>
    public static readonly IReadOnlyList<string> Locations =
    [
        "/tabular",
        "/config/csv",
        "/config/excel",
        "/config/word",
        LeftoverCheck,
        "/identifiers/deaNumber",
        "/identifiers/deviceIdentifier",
        "/identifiers/healthPlanMemberId",
        "/identifiers/mbi",
        "/identifiers/medicalRecordNumber",
        "/identifiers/npi"
    ];

    private const string LeftoverCheck = "/config/review/leftoverCheck";

    /// <summary>Throws <see cref="PolicyValidationException" /> when the policy sets any of <see cref="Locations" />.</summary>
    public static void Validate(string json)
    {
        using var document = JsonDocument.Parse(json);

        var errors = Locations
            .Where(location => Find(document.RootElement, location.Split('/')[1..])
                .Any(value => location != LeftoverCheck || !IsOff(value)))
            .Select(location => $"{location}: {location.Split('/')[^1]} is not supported by this version of Phileas, so it "
                                + "would be ignored; remove it from the policy")
            .ToList();

        if (errors.Count > 0)
            throw new PolicyValidationException(errors, "The policy has settings that are not supported");
    }

    // Names are matched in any case, as binding does. A null sets nothing.
    private static IEnumerable<JsonElement> Find(JsonElement element, string[] path)
    {
        if (path.Length == 0)
            return element.ValueKind == JsonValueKind.Null ? [] : [element];

        return element.ValueKind != JsonValueKind.Object
            ? []
            : element.EnumerateObject()
                .Where(property => string.Equals(property.Name, path[0], StringComparison.OrdinalIgnoreCase))
                .SelectMany(property => Find(property.Value, path[1..]));
    }

    // "off" is the default mode.
    private static bool IsOff(JsonElement leftoverCheck)
        => leftoverCheck.ValueKind == JsonValueKind.Object
           && Find(leftoverCheck, ["mode"]).All(mode => mode.ValueKind == JsonValueKind.String
                                                        && string.Equals(mode.GetString(), "off",
                                                            StringComparison.OrdinalIgnoreCase));
}
