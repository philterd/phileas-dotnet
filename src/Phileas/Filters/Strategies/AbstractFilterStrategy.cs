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
using Phileas.Model;
using Phileas.Policy;
using Phileas.Services;
using Phileas.Services.Anonymization;
using Phileas.Services.Generators;

namespace Phileas.Filters;

/// <summary>
///     Base class for all runtime filter strategies. Defines the replacement-strategy constants,
///     per-strategy configuration properties, and the abstract methods that concrete strategies must implement.
/// </summary>
public abstract class AbstractFilterStrategy
{
    /// <summary>Replacement strategy constant: redact the entity with a format string.</summary>
    public const string Redact = "REDACT";

    /// <summary>Replacement strategy constant: replace with a consistent random value within a context.</summary>
    public const string RandomReplace = "RANDOM_REPLACE";

    /// <summary>Replacement strategy constant: replace with a configured static value.</summary>
    public const string StaticReplace = "STATIC_REPLACE";

    /// <summary>Replacement strategy constant: encrypt using AES with the policy's crypto settings.</summary>
    public const string CryptoReplace = "CRYPTO_REPLACE";

    /// <summary>Replacement strategy constant: encrypt using format-preserving encryption (FPE).</summary>
    public const string FpeEncryptReplace = "FPE_ENCRYPT_REPLACE";

    /// <summary>Replacement strategy constant: replace with the SHA-256 hash of the entity.</summary>
    public const string HashSha256Replace = "HASH_SHA256_REPLACE";

    /// <summary>Replacement strategy constant: replace with a keyed hash (HMAC-SHA256) of the entity.</summary>
    public const string HmacSha256Replace = "HMAC_SHA256_REPLACE";

    /// <summary>Replacement strategy constant: keep only the last four letters or digits.</summary>
    public const string Last4 = "LAST_4";

    /// <summary>Replacement strategy constant: mask the entity with a repeated mask character.</summary>
    public const string Mask = "MASK";

    /// <summary>Replacement strategy constant: reduce the entity to the initials of its words.</summary>
    public const string Abbreviate = "ABBREVIATE";

    /// <summary>Replacement strategy constant: replace via a lookup table, generator, then fallback.</summary>
    public const string MapReplace = "MAP_REPLACE";

    /// <summary>Replacement strategy constant: keep the original entity unchanged.</summary>
    public const string Same = "SAME";

    /// <summary>Replacement strategy constant: shift a detected date by configured days, months, and/or years.</summary>
    public const string ShiftDate = "SHIFT_DATE";

    /// <summary>
    ///     The name the redaction policy schema and the PhiSQL compiler use for date shifting.
    ///     <see cref="ShiftDate" /> is the name this port has always used and is still accepted, so a
    ///     policy written against either is honored.
    /// </summary>
    public const string Shift = "SHIFT";

    /// <summary>Replaces a date with its year alone. Date filters only.</summary>
    public const string TruncateToYear = "TRUNCATE_TO_YEAR";

    /// <summary>Replaces a date with a readable interval from today. Date filters only.</summary>
    public const string Relative = "RELATIVE";

    /// <summary>Replaces the first three digits of a ZIP code with zeros. ZIP code filters only.</summary>
    public const string ZeroLeading = "ZERO_LEADING";

    /// <summary>Applies the HIPAA Safe Harbor rule for ZIP codes. ZIP code filters only.</summary>
    public const string SafeHarbor = "SAFE_HARBOR";

    /// <summary>Replacement strategy constant: keep only the first character.</summary>
    public const string Truncate = "TRUNCATE";

    /// <summary>Default redaction format string; <c>%t</c> is replaced with the filter-type slug.</summary>
    public const string DefaultRedaction = "{{{REDACTED-%t}}}";

    /// <summary>Replacement-scope constant: anonymize each occurrence independently (the default).</summary>
    public const string ReplacementScopeDocument = "DOCUMENT";

    /// <summary>Replacement-scope constant: reuse a token's replacement across the context (referential integrity).</summary>
    public const string ReplacementScopeContext = "CONTEXT";

    /// <summary>Gets or sets the replacement strategy name. Defaults to <see cref="Redact" />.</summary>
    public string Strategy { get; set; } = Redact;

    /// <summary>
    ///     Gets or sets the redaction format string used by the <see cref="Redact" /> strategy. Defaults to
    ///     <see cref="DefaultRedaction" />.
    /// </summary>
    public string RedactionFormat { get; set; } = DefaultRedaction;

    /// <summary>
    ///     Gets or sets the optional color of the bar drawn over a span this strategy redacts when rendering a PDF or
    ///     image. When unset, the policy-wide <c>config.pdf.redactionColor</c> applies. Has no effect on text redaction.
    /// </summary>
    public string? Color { get; set; }

    /// <summary>Gets or sets the static replacement value used by the <see cref="StaticReplace" /> strategy.</summary>
    public string StaticReplacement { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the character used for masking when the <see cref="Mask" /> strategy is active. Defaults to
    ///     <c>"*"</c>.
    /// </summary>
    public string MaskCharacter { get; set; } = "*";

    /// <summary>
    ///     Gets or sets the mask length for the <see cref="Mask" /> strategy. Use <c>"same"</c> to match the entity
    ///     length, or a numeric string for a fixed length.
    /// </summary>
    public string MaskLength { get; set; } = "same";

    /// <summary>
    ///     Gets or sets how many characters the <see cref="Truncate" /> strategy leaves visible. <see langword="null" />
    ///     means 4.
    /// </summary>
    public int? TruncateLeaveCharacters { get; set; }

    /// <summary>
    ///     Gets or sets which end of the value the <see cref="Truncate" /> strategy keeps: <c>LEADING</c> or
    ///     <c>TRAILING</c>. <see langword="null" /> means <c>LEADING</c>.
    /// </summary>
    public string? TruncateDirection { get; set; }

    /// <summary>
    ///     Gets or sets the character put in place of each character the <see cref="Truncate" /> strategy removes.
    ///     <see langword="null" /> means <c>"*"</c>.
    /// </summary>
    public string? TruncateCharacter { get; set; }

    /// <summary>
    ///     Gets or sets an optional filter condition expression. When <see langword="null" /> or empty the strategy
    ///     always applies.
    /// </summary>
    public string? Condition { get; set; }

    /// <summary>
    ///     Gets or sets a value indicating whether a random cryptographic salt is appended before hashing. Defaults to
    ///     <see langword="false" />.
    /// </summary>
    public bool Salt { get; set; } = false;

    /// <summary>
    ///     Gets or sets how many hex characters the <see cref="HmacSha256Replace" /> strategy keeps, from 16 to 64.
    ///     <see langword="null" /> means 64.
    /// </summary>
    public int? HmacLength { get; set; }

    /// <summary>
    ///     Gets or sets the template of an <see cref="HmacSha256Replace" /> replacement. <see langword="null" /> means
    ///     <c>"%h"</c>, the token alone.
    /// </summary>
    public string? HmacFormat { get; set; }

    /// <summary>The policy's HMAC key. Set when the filter is built. Not serialized.</summary>
    [JsonIgnore]
    public Hmac? Hmac { get; set; }

    /// <summary>
    ///     Whether the value is lowercased before it is hashed, for a case-insensitive custom identifier. Set when the
    ///     filter is built. Not serialized.
    /// </summary>
    [JsonIgnore]
    public bool HmacCaseInsensitive { get; set; }

    /// <summary>
    ///     Gets or sets the context service used to persist random replacements across calls. May be
    ///     <see langword="null" />.
    /// </summary>
    public IContextService? ContextService { get; set; }

    /// <summary>
    ///     Gets or sets the anonymization service that produces realistic fake values for the
    ///     <see cref="RandomReplace" /> strategy. When <see langword="null" />, RANDOM_REPLACE falls back to
    ///     a random UUID.
    /// </summary>
    public IAnonymizationService? AnonymizationService { get; set; }

    /// <summary>
    ///     Gets or sets how the <see cref="RandomReplace" /> strategy produces replacements:
    ///     <c>"realistic"</c> (default), <c>"from_list"</c>, or <c>"uuid"</c>.
    /// </summary>
    public string? AnonymizationMethod { get; set; }

    /// <summary>
    ///     Gets or sets the candidate values the <see cref="RandomReplace" /> strategy draws from. When
    ///     non-empty, the wired anonymization service picks from this list instead of generating realistic values.
    /// </summary>
    public List<string>? AnonymizationCandidates { get; set; }

    /// <summary>
    ///     Gets or sets the scope over which a <see cref="RandomReplace" /> replacement is reused.
    ///     <see cref="ReplacementScopeContext" /> reuses a token's previously generated replacement (referential
    ///     integrity across the context); <see cref="ReplacementScopeDocument" /> (the default) reuses it within one
    ///     document and never stores it in the <see cref="ContextService" />. A strategy used on its own, rather than
    ///     through a filter service, has no document, so each occurrence gets its own replacement. Also applies to
    ///     <see cref="MapReplace" /> and a random date shift.
    /// </summary>
    public string ReplacementScope { get; set; } = ReplacementScopeDocument;

    /// <summary>Whether replacements are kept in the context service.</summary>
    private protected bool HasContextScope =>
        ContextService != null
        && string.Equals(ReplacementScope, ReplacementScopeContext, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    ///     The document being filtered, or <see langword="null" /> outside a filter service. Checking a generated
    ///     value runs the filters on text that is not in the document, so it has none either.
    /// </summary>
    private protected DocumentContextService? Document => IsRescanning ? null : ContextService as DocumentContextService;

    /// <summary>The policy strategy this one was made from, or <see langword="null" />.</summary>
    internal object? PolicyStrategy { get; set; }

    private string? _ruleSettings;

    /// <summary>
    ///     What makes two strategies one rule in a document: the policy strategy's type and settings, without its
    ///     <c>id</c> and <c>color</c>, which do not change a replacement. A strategy made without a policy is a rule of
    ///     its own.
    /// </summary>
    internal string RuleSettings => _ruleSettings ??= DescribeRule();

    private string DescribeRule()
    {
        if (PolicyStrategy == null)
            return Guid.NewGuid().ToString();

        var settings = JsonSerializer.SerializeToNode(PolicyStrategy, PolicyStrategy.GetType())!.AsObject();
        settings.Remove("id");
        settings.Remove("color");
        return GetType().FullName + settings.ToJsonString();
    }

    /// <summary>
    ///     <c>MAP_REPLACE</c> inline lookup table (detected value to replacement). Inline entries take precedence over
    ///     any loaded from <see cref="MappingFiles" />. Copied from the policy strategy; the resolved, case-normalized
    ///     table is built by the filter service (see <see cref="ResolvedMappings" />).
    /// </summary>
    public Dictionary<string, string>? Mappings { get; set; }

    /// <summary><c>MAP_REPLACE</c> local TSV file paths merged into the lookup table at policy-load time.</summary>
    public List<string>? MappingFiles { get; set; }

    /// <summary><c>MAP_REPLACE</c> whether lookup-table keys are matched case-sensitively. Defaults to <see langword="false" />.</summary>
    public bool CaseSensitive { get; set; } = false;

    /// <summary><c>MAP_REPLACE</c> name of a generator declared in the policy's top-level <c>generators</c> block.</summary>
    public string? Generator { get; set; }

    /// <summary>
    ///     <c>MAP_REPLACE</c> terminal strategy applied when a detected value is absent from the lookup table and no
    ///     generator produces a value. Defaults to <see cref="Redact" />.
    /// </summary>
    public string FallbackStrategy { get; set; } = Redact;

    /// <summary>
    ///     The resolved, case-normalized <c>MAP_REPLACE</c> lookup table (inline <see cref="Mappings" /> merged over any
    ///     entries loaded from <see cref="MappingFiles" />). Populated by the filter service when the filter is built.
    ///     Not serialized.
    /// </summary>
    [JsonIgnore]
    public Dictionary<string, string>? ResolvedMappings { get; set; }

    /// <summary>
    ///     The resolved <c>MAP_REPLACE</c> generator, or <see langword="null" /> when the strategy declares none or the
    ///     name does not resolve. Invoked for a detected value absent from the lookup table. Not serialized.
    /// </summary>
    [JsonIgnore]
    public IReplacementGenerator? ReplacementGenerator { get; set; }

    /// <summary>
    ///     The re-scan validator that checks a generated <c>MAP_REPLACE</c> value for reintroduced PII, or
    ///     <see langword="null" /> when none is wired. Populated by the filter service when the filter is built. Not
    ///     serialized.
    /// </summary>
    [JsonIgnore]
    public IReplacementValidator? ReplacementValidator { get; set; }

    [ThreadStatic] private static bool _rescanning;

    /// <summary>
    ///     Whether the current thread is re-scanning a candidate <c>MAP_REPLACE</c> replacement. While re-scanning, the
    ///     generator is skipped so running the filter pipeline over a candidate cannot recurse back into generation.
    /// </summary>
    public static bool IsRescanning => _rescanning;

    /// <summary>Sets the current thread's <see cref="IsRescanning" /> flag.</summary>
    public static void SetRescanning(bool rescanning) => _rescanning = rescanning;

    /// <summary>
    ///     Computes the replacement value for a detected entity.
    /// </summary>
    /// <param name="context">The context identifier.</param>
    /// <param name="token">The original entity text.</param>
    /// <param name="window">Words surrounding the entity.</param>
    /// <param name="confidence">Confidence score of the detection.</param>
    /// <param name="classification">Optional entity classification label.</param>
    /// <param name="filterPattern">The pattern that produced the match.</param>
    /// <param name="crypto">AES crypto settings from the policy, or <see langword="null" />.</param>
    /// <param name="fpe">Format-preserving encryption settings from the policy, or <see langword="null" />.</param>
    /// <returns>A <see cref="Replacement" /> containing the replacement value and optional salt.</returns>
    public abstract Replacement GetReplacement(string context, string token, string[] window, double confidence,
        string? classification, FilterPattern? filterPattern, Crypto? crypto, Fpe? fpe);

    /// <summary>
    ///     Evaluates whether this strategy's condition is satisfied for the given entity.
    /// </summary>
    /// <param name="context">The context identifier.</param>
    /// <param name="token">The original entity text.</param>
    /// <param name="window">Words surrounding the entity.</param>
    /// <param name="confidence">Confidence score of the detection.</param>
    /// <param name="classification">Optional entity classification label.</param>
    /// <param name="filterPattern">The pattern that produced the match.</param>
    /// <returns><see langword="true" /> if the strategy should be applied; otherwise <see langword="false" />.</returns>
    public abstract bool EvaluateCondition(string context, string token, string[] window, double confidence,
        string? classification, FilterPattern? filterPattern);

    /// <summary>
    ///     Produces a redacted token string by substituting the filter-type slug, the label and the
    ///     original text into <see cref="RedactionFormat" />, as Phileas for Java does.
    /// </summary>
    /// <param name="token">The original entity text, substituted for the <c>%v</c> placeholder.</param>
    /// <param name="label">Label substituted for the <c>%l</c> placeholder; empty when <see langword="null" />.</param>
    /// <param name="filterType">The filter type whose slug replaces the <c>%t</c> placeholder.</param>
    /// <returns>The formatted redaction string.</returns>
    protected string GetRedactedToken(string token, string? label, FilterType filterType)
    {
        var format = RedactionFormat ?? DefaultRedaction;
        // %v goes last so that a %t or %l inside the original text is kept literally.
        return format
            .Replace("%t", filterType.GetFilterTypeName())
            .Replace("%l", label ?? string.Empty)
            .Replace("%v", token);
    }
}
