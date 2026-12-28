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

using System.Text.Json.Serialization;

namespace Phileas.Policy.Filters.Strategies;

/// <summary>
///     Base class for all policy-level filter strategy objects deserialized from a Phileas policy
///     JSON document. Defines the common replacement strategy properties shared by all concrete strategies.
/// </summary>
public abstract class AbstractFilterStrategy
{
    // These string constants are self-documenting canonical policy tokens (strategy names, replacement
    // scopes, condition tokens and operators) ported from the Java AbstractFilterStrategy. They are the
    // canonical values of the policy schema's "strategy" enums; SchemaConformanceTest asserts every
    // schema strategy has a matching constant here.
#pragma warning disable CS1591 // self-documenting string constants
    /// <summary>The default redaction format. The placeholder <c>%t</c> is replaced with the filter-type slug.</summary>
    public const string DefaultRedaction = "{{{REDACTED-%t}}}";

    // Replacement strategy names.
    public const string Redact = "REDACT";
    public const string RandomReplace = "RANDOM_REPLACE";
    public const string StaticReplace = "STATIC_REPLACE";
    public const string CryptoReplace = "CRYPTO_REPLACE";
    public const string FpeEncryptReplace = "FPE_ENCRYPT_REPLACE";
    public const string HashSha256Replace = "HASH_SHA256_REPLACE";
    public const string HmacSha256Replace = "HMAC_SHA256_REPLACE";
    public const string Last4 = "LAST_4";
    public const string Mask = "MASK";
    public const string Same = "SAME";
    public const string Truncate = "TRUNCATE";
    public const string Leading = "LEADING";
    public const string Trailing = "TRAILING";
    public const string Abbreviate = "ABBREVIATE";
    public const string MapReplace = "MAP_REPLACE";
    public const string TruncateToYear = "TRUNCATE_TO_YEAR";
    public const string Shift = "SHIFT";
    public const string Relative = "RELATIVE";
    public const string ZeroLeading = "ZERO_LEADING";
    public const string SafeHarbor = "SAFE_HARBOR";

    // Replacement scope.
    public const string ReplacementScopeDocument = "DOCUMENT";
    public const string ReplacementScopeContext = "CONTEXT";

    // Condition tokens.
    public const string Token = "token";
    public const string Context = "context";
    public const string Confidence = "confidence";
    public const string Birthdate = "birthdate";
    public const string Deathdate = "deathdate";
    public const string BirthdateOrDeathdate = "birthdate or deathdate";

    // Condition operators.
    public const string Startswith = "startswith";
    public const string EqualsOp = "==";
    public const string NotEquals = "!=";
    public const string GreaterThan = ">";
    public const string LessThan = "<";
    public const string GreaterThanEquals = ">=";
    public const string LessThanEquals = "<=";
    public const string Is = "is";
    public const string IsNot = "is not";
#pragma warning restore CS1591

    /// <summary>
    ///     Gets or sets an optional identifier for this strategy instance, so it can be named in logs
    ///     and diagnostics. Carries no PII and has no effect on the replacement produced.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    /// <summary>
    ///     Gets or sets the replacement strategy name (e.g. <c>"REDACT"</c>, <c>"STATIC_REPLACE"</c>). Defaults to
    ///     <c>"REDACT"</c>.
    /// </summary>
    [JsonPropertyName("strategy")]
    public string Strategy { get; set; } = Redact;

    /// <summary>
    ///     Gets or sets the redaction format string. <c>%t</c> is replaced with the filter-type slug, <c>%l</c> with
    ///     the classification label (empty when there is none), and <c>%v</c> with the original text, which keeps
    ///     the sensitive value in the output. Defaults to <c>"{{{REDACTED-%t}}}"</c>.
    /// </summary>
    [JsonPropertyName("redactionFormat")]
    public string RedactionFormat { get; set; } = "{{{REDACTED-%t}}}";

    /// <summary>Gets or sets the static replacement value used by the <c>STATIC_REPLACE</c> strategy.</summary>
    [JsonPropertyName("staticReplacement")]
    public string? StaticReplacement { get; set; }

    /// <summary>Gets or sets the character used for masking when the <c>MASK</c> strategy is active. Defaults to <c>"*"</c>.</summary>
    [JsonPropertyName("maskCharacter")]
    public string MaskCharacter { get; set; } = "*";

    /// <summary>
    ///     Gets or sets the mask length for the <c>MASK</c> strategy. Use <c>"same"</c> to match the entity length, or a
    ///     numeric string for a fixed length.
    /// </summary>
    [JsonPropertyName("maskLength")]
    [JsonConverter(typeof(StringOrIntegerConverter))]
    public string MaskLength { get; set; } = "same";

    /// <summary>
    ///     Gets or sets how many characters the <c>TRUNCATE</c> strategy leaves visible. Defaults to 4 when unset.
    /// </summary>
    [JsonPropertyName("truncateLeaveCharacters")]
    public int? TruncateLeaveCharacters { get; set; }

    /// <summary>
    ///     Gets or sets which end of the value the <c>TRUNCATE</c> strategy keeps: <c>LEADING</c> or <c>TRAILING</c>.
    ///     Defaults to <c>LEADING</c> when unset.
    /// </summary>
    [JsonPropertyName("truncateDirection")]
    public string? TruncateDirection { get; set; }

    /// <summary>
    ///     Gets or sets the character the <c>TRUNCATE</c> strategy puts in place of each character it removes. Defaults
    ///     to <c>"*"</c> when unset.
    /// </summary>
    [JsonPropertyName("truncateCharacter")]
    public string? TruncateCharacter { get; set; }

    /// <summary>
    ///     Gets or sets an optional condition expression. When <see langword="null" /> or empty the strategy always
    ///     applies.
    /// </summary>
    [JsonPropertyName("condition")]
    public string? Condition { get; set; }

    /// <summary>
    ///     Gets or sets a value indicating whether a random cryptographic salt is used. Defaults to
    ///     <see langword="false" />.
    /// </summary>
    [JsonPropertyName("salt")]
    public bool Salt { get; set; } = false;

    /// <summary>
    ///     Gets or sets how many lowercase hex characters of the HMAC the <c>HMAC_SHA256_REPLACE</c> strategy keeps,
    ///     from 16 to 64. Defaults to 64 when unset.
    /// </summary>
    [JsonPropertyName("hmacLength")]
    public int? HmacLength { get; set; }

    /// <summary>
    ///     Gets or sets the template of an <c>HMAC_SHA256_REPLACE</c> replacement: <c>%h</c> is the token, <c>%t</c>
    ///     the filter-type slug, and <c>%l</c> the classification label (empty when there is none). It must contain
    ///     <c>%h</c> and must not contain <c>%v</c>. Defaults to <c>"%h"</c> when unset.
    /// </summary>
    [JsonPropertyName("hmacFormat")]
    public string? HmacFormat { get; set; }

    /// <summary>
    ///     Gets or sets how the <c>RANDOM_REPLACE</c> strategy produces replacement values:
    ///     <c>"realistic"</c> (default), <c>"from_list"</c>, or <c>"uuid"</c>.
    /// </summary>
    [JsonPropertyName("anonymizationMethod")]
    public string? AnonymizationMethod { get; set; }

    /// <summary>
    ///     Gets or sets the candidate values the <c>RANDOM_REPLACE</c> strategy draws from. When
    ///     non-empty, replacements are taken from this list.
    /// </summary>
    [JsonPropertyName("anonymizationCandidates")]
    public List<string>? AnonymizationCandidates { get; set; }

    /// <summary>
    ///     Gets or sets the scope over which a <c>RANDOM_REPLACE</c> replacement is reused.
    ///     <see cref="ReplacementScopeContext" /> reuses a previously generated replacement for the same
    ///     token (referential integrity across the context); <see cref="ReplacementScopeDocument" /> (the
    ///     default) anonymizes each occurrence independently.
    /// </summary>
    [JsonPropertyName("replacementScope")]
    public string ReplacementScope { get; set; } = ReplacementScopeDocument;

    /// <summary>
    ///     <c>MAP_REPLACE</c> inline lookup table mapping a detected value to its replacement. Inline entries take
    ///     precedence over any loaded from <see cref="MappingFiles" />.
    /// </summary>
    [JsonPropertyName("mappings")]
    public Dictionary<string, string>? Mappings { get; set; }

    /// <summary>
    ///     <c>MAP_REPLACE</c> local TSV file paths (one tab-delimited key/value pair per row) merged into the lookup
    ///     table at policy-load time. Inline <see cref="Mappings" /> override entries loaded from files.
    /// </summary>
    [JsonPropertyName("mappingFiles")]
    public List<string>? MappingFiles { get; set; }

    /// <summary>
    ///     <c>MAP_REPLACE</c> whether lookup-table keys are matched case-sensitively. Defaults to
    ///     <see langword="false" />.
    ///     <para>
    ///         Nullable so an unset value is omitted when the policy is written. The schema's date
    ///         strategy is additionalProperties:false and does not carry the MAP_REPLACE fields, since
    ///         a date strategy cannot be MAP_REPLACE, so emitting this unconditionally made every
    ///         policy with a date strategy fail validation.
    ///     </para>
    /// </summary>
    [JsonPropertyName("caseSensitive")]
    public bool? CaseSensitive { get; set; }

    /// <summary>
    ///     <c>MAP_REPLACE</c> name of a generator declared in the policy's top-level <c>generators</c> block, invoked to
    ///     produce a replacement for a detected value absent from the lookup table.
    /// </summary>
    [JsonPropertyName("generator")]
    public string? Generator { get; set; }

    /// <summary>
    ///     <c>MAP_REPLACE</c> terminal strategy applied when a detected value is absent from the lookup table and no
    ///     generator is set, or when the generator fails, times out, or returns invalid output. Defaults to
    ///     <c>"REDACT"</c> when unset. A detected value is never left in the clear.
    ///     <para>
    ///         Left null rather than defaulted here so an unset value is omitted when the policy is
    ///         written, for the same reason as <see cref="CaseSensitive" />.
    ///     </para>
    /// </summary>
    [JsonPropertyName("fallbackStrategy")]
    public string? FallbackStrategy { get; set; }

    /// <summary>
    ///     Gets or sets the optional color of the bar drawn over a span this strategy redacts when rendering a PDF or
    ///     image. Overrides the policy-wide <c>config.pdf.redactionColor</c> for spans this strategy redacts; when
    ///     unset the policy-wide color (default black) applies. Accepts a named color (<c>black</c>, <c>white</c>,
    ///     <c>red</c>, <c>orange</c>, <c>yellow</c>, <c>green</c>, <c>blue</c>, <c>gray</c>) or a 6-digit hex string
    ///     matching <c>^#[0-9A-Fa-f]{6}$</c>; an unrecognized or malformed value renders as black. Has no effect on
    ///     text redaction.
    /// </summary>
    [JsonPropertyName("color")]
    public string? Color { get; set; }
}