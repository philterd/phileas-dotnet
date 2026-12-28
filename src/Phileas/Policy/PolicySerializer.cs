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
using System.Text.Json.Serialization;

namespace Phileas.Policy;

/// <summary>
///     Provides methods to serialize and deserialize a <see cref="Policy" /> to and from
///     JSON.
/// </summary>
public static class PolicySerializer
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        // Mirror the Java reference (gson), which omits null fields. The canonical policy schema is
        // additionalProperties:false and types optional objects (crypto, fpe) as objects, so emitting
        // an explicit null would make otherwise-valid policies fail schema validation.
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // Resolve whole-value ${NAME} placeholders to environment variables on deserialization.
        Converters = { new PlaceholderStringConverter() }
    };

    /// <summary>
    ///     Deserializes a <see cref="Policy" /> from a JSON string, validating it against the redaction
    ///     policy schema first.
    /// </summary>
    /// <param name="json">The JSON representation of the policy.</param>
    /// <param name="validate">
    ///     Whether to validate against the schema. On by default: a key the schema does not define is a
    ///     policy that does not do what it says, and reporting it beats loading it. Pass
    ///     <see langword="false" /> to load a policy written for a different schema version, accepting
    ///     that whatever the schema would have rejected is skipped rather than applied.
    /// </param>
    /// <returns>The deserialized <see cref="Policy" />.</returns>
    /// <exception cref="PolicyValidationException">
    ///     The policy does not match the schema and <paramref name="validate" /> is
    ///     <see langword="true" />, or, whatever <paramref name="validate" /> is, a strategy condition does not parse,
    ///     an ignored pattern is not a valid regular expression, an <c>HMAC_SHA256_REPLACE</c> setting or key is missing or invalid, a date strategy sets <c>shiftKey</c>,
    ///     <c>config.review.samplingRate</c> is not from 0.0 to 1.0, or the policy sets the removed
    ///     <c>identifiers.stateAbbreviation</c> or a setting this library does not support yet.
    /// </exception>
    public static Policy DeserializeFromJson(string json, bool validate = true)
    {
        // Validated before binding, not after: System.Text.Json skips a key it does not recognise, so a
        // misspelled filter used to load as an absent one and simply never run. The policy was accepted
        // and then quietly did not do what it said.
        if (validate)
        {
            // Normalized first, so the spellings this port documents as accepted (any casing, the
            // SHIFT_DATE alias, the deprecated dictionary key) are not reported as schema errors. What
            // is left is what the policy genuinely got wrong.
            var errors = PolicySchema.GetValidationErrors(json, normalize: true);
            if (errors.Count > 0)
                throw new PolicyValidationException(errors.Select(ExplainRetiredIdentifier).ToList());
        }

        // Also whatever validate is: binding drops these settings without an error. See #340.
        UnsupportedSettings.Validate(json);

        var policy = JsonSerializer.Deserialize<Policy>(json, JsonOptions)
                     ?? throw new ArgumentException("Unable to deserialize policy from JSON.", nameof(json));

        // Checked whether or not validate is set: a condition that does not parse cannot be applied under any
        // schema version, and rejecting it here is better than failing on the first document. See #143.
        PolicyConditions.Validate(policy);

        // Also whatever validate is: ignoring these settings would give output the policy did not ask for.
        PolicyStrategies.Validate(policy);

        PolicyCueWords.Validate(policy);

        PolicyIgnoredPatterns.Validate(policy);

        // Also checked whether or not validate is set, as in Phileas for Java: no rate outside 0.0 to 1.0 can be applied.
        policy.Config?.Review?.Validate();

        // Refused whether or not validate is set, as in Phileas for Java, so a policy that relied on the removed filter
        // does not silently stop redacting state codes.
        if (policy.Identifiers?.HasStateAbbreviation == true)
            throw new PolicyValidationException([StateAbbreviationLocation + ": " + StateAbbreviationRemoved],
                "The policy uses a removed identifier");

        return policy;
    }

    private const string StateAbbreviationLocation = "/identifiers/stateAbbreviation";

    private const string StateAbbreviationRemoved =
        "the stateAbbreviation filter has been removed: it matched common words such as \"or\" and \"in\" as state "
        + "abbreviations. Remove identifiers.stateAbbreviation from the policy. To redact full state names, use the "
        + "state filter; to redact two-letter state codes in a particular context, such as between a city and a ZIP "
        + "code, use a custom identifier.";

    // The schema's own message for the removed key ("All values fail against the false schema") does not say why.
    private static string ExplainRetiredIdentifier(string error)
        => error.StartsWith(StateAbbreviationLocation + ":", StringComparison.OrdinalIgnoreCase)
            ? StateAbbreviationLocation + ": " + StateAbbreviationRemoved
            : error;

    /// <summary>
    ///     Serializes a <see cref="Policy" /> to a JSON string.
    /// </summary>
    /// <param name="policy">The policy to serialize.</param>
    /// <returns>The JSON representation of the policy.</returns>
    public static string SerializeToJson(Policy policy)
    {
        return JsonSerializer.Serialize(policy, JsonOptions);
    }

}