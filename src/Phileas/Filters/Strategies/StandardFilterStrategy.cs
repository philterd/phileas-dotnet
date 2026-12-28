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

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Phileas.Filters.Conditions;
using Phileas.Model;
using Phileas.Policy;

namespace Phileas.Filters.Strategies;

/// <summary>
///     Concrete base strategy that implements <see cref="EvaluateCondition" /> using
///     <see cref="ConditionEvaluator" /> and provides <see cref="GetStandardReplacement" />
///     which dispatches to the correct algorithm based on <see cref="AbstractFilterStrategy.Strategy" />.
///     All type-specific filter strategies in the <c>Strategies.Rules</c> namespace inherit from this class.
/// </summary>
public abstract class StandardFilterStrategy : AbstractFilterStrategy
{
    /// <inheritdoc />
    public override bool EvaluateCondition(string context, string token, string[] window, double confidence,
        string? classification, FilterPattern? filterPattern)
    {
        if (string.IsNullOrEmpty(Condition)) return true;
        return ConditionEvaluator.Evaluate(Condition, context, token, confidence, classification, window);
    }

    /// <summary>
    ///     Computes the replacement value for the detected entity using the configured
    ///     <see cref="AbstractFilterStrategy.Strategy" />.
    /// </summary>
    /// <param name="context">The context identifier.</param>
    /// <param name="token">The original entity text.</param>
    /// <param name="window">Words surrounding the entity.</param>
    /// <param name="confidence">Confidence score of the detection.</param>
    /// <param name="classification">Optional entity classification label.</param>
    /// <param name="filterPattern">The pattern that produced the match.</param>
    /// <param name="crypto">AES crypto settings, or <see langword="null" />.</param>
    /// <param name="fpe">Format-preserving encryption settings, or <see langword="null" />.</param>
    /// <param name="filterType">The type of filter invoking this method (used for default redaction format).</param>
    /// <returns>A <see cref="Replacement" /> containing the replacement value and optional salt.</returns>
    protected Replacement GetStandardReplacement(string context, string token, string[] window, double confidence,
        string? classification, FilterPattern? filterPattern, Crypto? crypto, Fpe? fpe, FilterType filterType)
    {
        var salt = Salt ? GenerateSalt() : string.Empty;

        // The strategy that actually produces the replacement. For MAP_REPLACE this becomes the fallback
        // strategy when the token is absent from the lookup table and no generator produces a value; for
        // every other strategy it is simply the strategy itself. Upper-cased because a strategy name is
        // matched without regard to case: the schema's enum is uppercase, so this is leniency toward a
        // hand-written policy rather than a second accepted spelling.
        var effectiveStrategy = Strategy?.ToUpperInvariant();

        if (string.Equals(Strategy, MapReplace, StringComparison.OrdinalIgnoreCase))
        {
            // In CONTEXT scope a token is replaced consistently: reuse the replacement resolved for it earlier
            // in the context so a repeated value yields the same output and the generator is not invoked again.
            // Both mapped and generated values route through this same cache, shared with RANDOM_REPLACE.
            // DOCUMENT scope does the same within the document.
            if (HasContextScope)
            {
                var cached = ContextService!.Get(context, token);
                if (cached != null)
                    return new Replacement(cached, salt);
            }

            // Lookup table (inline mappings merged over any loaded from mappingFiles), then the generator. A
            // miss, or a generator failure/timeout/rejected output, returns null and falls through to the
            // fallback strategy so the detected value is never left in the clear.
            var resolved = !HasContextScope && Document is { } document
                ? document.GetOrAddReplacement(this, filterType, token, () => ResolveMapReplacement(token, classification))
                : ResolveMapReplacement(token, classification);
            if (resolved != null)
            {
                if (HasContextScope)
                    ContextService!.Put(context, token, resolved);
                return new Replacement(resolved, salt);
            }

            // Fallback. The fallback enum never includes MAP_REPLACE, but guard against recursion anyway so a
            // hand-written policy can never loop.
            effectiveStrategy = string.IsNullOrEmpty(FallbackStrategy) ? Redact : FallbackStrategy.ToUpperInvariant();
            if (string.Equals(effectiveStrategy, MapReplace, StringComparison.OrdinalIgnoreCase))
                effectiveStrategy = Redact;
        }

        return effectiveStrategy switch
        {
            Redact => new Replacement(GetRedactedToken(token, classification, filterType), salt),
            RandomReplace => new Replacement(GetOrCreateRandomReplacement(context, token, filterType), salt),
            StaticReplace => new Replacement(
                !string.IsNullOrEmpty(StaticReplacement)
                    ? StaticReplacement
                    : GetRedactedToken(token, classification, filterType), salt),
            Mask => new Replacement(MaskToken(token), salt),
            Abbreviate => new Replacement(AbbreviateToken(token), salt),
            // The last four are most of a ZIP code or a short name, or a date's year, so these are redacted, as in
            // Phileas for Java.
            Last4 when filterType is FilterType.ZipCode or FilterType.Date or FilterType.PhEye =>
                new Replacement(GetRedactedToken(token, classification, filterType), salt),
            Last4 => new Replacement(Last4Token(token, classification, filterType), salt),
            HashSha256Replace => new Replacement(HashSha256(token + salt), salt),
            HmacSha256Replace => new Replacement(HmacToken(token, classification, filterType), string.Empty),
            CryptoReplace => crypto != null
                ? new Replacement("{{" + Utils.Encryption.Encrypt(token, crypto) + "}}", salt)
                : new Replacement(GetRedactedToken(token, classification, filterType), salt),
            FpeEncryptReplace => fpe != null
                ? FpeReplacement(context, token, window, confidence, classification, filterPattern, filterType, fpe, salt)
                : new Replacement(GetRedactedToken(token, classification, filterType), salt),
            Same => new Replacement(token, salt, false),
            Truncate => new Replacement(TruncateToken(token), salt),
            _ => new Replacement(GetRedactedToken(token, classification, filterType), salt)
        };
    }

    // Keeps TruncateLeaveCharacters characters at the LEADING or TRAILING end and puts TruncateCharacter in place
    // of each of the others, so the value keeps its length, as Phileas for Java does. The settings were not bound
    // and every value was cut to its first character. See philterd/phileas-dotnet#160.
    //
    // At most length - 1 characters are kept, so at least one is always replaced, as in Phileas for Java. A value no
    // longer than the characters to leave used to be returned whole, so a short detected value was left in the
    // output. See philterd/phileas-dotnet#163.
    private string TruncateToken(string token)
    {
        var leave = Math.Min(Math.Max(TruncateLeaveCharacters ?? 4, 1), Math.Max(token.Length - 1, 0));

        var removed = string.Concat(Enumerable.Repeat(TruncateCharacter ?? "*", token.Length - leave));
        return string.Equals(TruncateDirection ?? "LEADING", "LEADING", StringComparison.OrdinalIgnoreCase)
            ? token[..leave] + removed
            : removed + token[^leave..];
    }

    // The last four letters or digits of the value, with the spaces, hyphens, dots and other
    // separators between them left out, so a value written with and without separators gives the
    // same last four: "GB82 WEST 1234 5698 7654 32" and "GB82WEST12345698765432" both end in
    // "5432". Counting characters instead kept a separator that fell among the last four, so the
    // grouped IBAN ended in "4 32". See philterd/phileas-dotnet#308.
    //
    // A value is redacted whole when its last four could be all of it: it has four or fewer
    // digits, or, with no digits, four or fewer letters. Letters are not counted with digits
    // because they can be a word matched with the value, as in "age 39" or "x1234". See
    // philterd/phileas-dotnet#319. A combining mark, such as an accent, stays with its letter and
    // is not counted.
    private string Last4Token(string token, string? classification, FilterType filterType)
    {
        var kept = new List<string>();
        var digits = 0;
        var followsKept = false;
        foreach (var rune in token.EnumerateRunes())
        {
            if (Rune.IsLetterOrDigit(rune))
            {
                kept.Add(rune.ToString());
                followsKept = true;
                if (Rune.IsDigit(rune)) digits++;
            }
            else if (followsKept && Rune.GetUnicodeCategory(rune) is (UnicodeCategory.NonSpacingMark
                         or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark))
            {
                kept[^1] += rune.ToString();
            }
            else
            {
                followsKept = false;
            }
        }

        return (digits > 0 ? digits : kept.Count) <= 4
            ? GetRedactedToken(token, classification, filterType)
            : string.Concat(kept.TakeLast(4));
    }

    private static string AbbreviateToken(string token)
    {
        var words = token.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var initials = new StringBuilder(words.Length);
        foreach (var word in words)
            initials.Append(char.ToUpperInvariant(word[0]));
        return initials.ToString();
    }

    private string GetOrCreateRandomReplacement(string context, string token, FilterType filterType)
    {
        // Produce a realistic fake value via the anonymization service when one is wired in; otherwise
        // fall back to a UUID.
        string Generate() =>
            AnonymizationService != null ? AnonymizationService.Anonymize(token) : Guid.NewGuid().ToString();

        // CONTEXT scope: reuse a token's previously generated replacement so the same value is anonymized
        // consistently across the context (referential integrity). DOCUMENT scope (the default) reuses it
        // within the document and does not consult the context.
        if (HasContextScope)
        {
            var existing = ContextService!.Get(context, token);
            if (existing != null) return existing;
            var replacement = Generate();
            ContextService.Put(context, token, replacement);
            return replacement;
        }

        return Document?.GetOrAddReplacement(this, filterType, token, Generate) ?? Generate();
    }

    /// <summary>
    ///     Builds the resolved <c>MAP_REPLACE</c> lookup table by merging the inline <see cref="AbstractFilterStrategy.Mappings" />
    ///     over any entries provided from <paramref name="fileMappings" />, normalizing each key for the configured case
    ///     sensitivity. Called once when the filter is built.
    /// </summary>
    /// <param name="fileMappings">Entries loaded from <c>mappingFiles</c>, or <see langword="null" /> if none.</param>
    public void InitializeMappings(IDictionary<string, string>? fileMappings)
    {
        var resolved = new Dictionary<string, string>();

        if (fileMappings != null)
            foreach (var entry in fileMappings)
                resolved[NormalizeMappingKey(entry.Key)] = entry.Value;

        // Inline mappings override entries loaded from files.
        if (Mappings != null)
            foreach (var entry in Mappings)
                resolved[NormalizeMappingKey(entry.Key)] = entry.Value;

        ResolvedMappings = resolved;
    }

    /// <summary>
    ///     Looks up a detected token in the resolved <c>MAP_REPLACE</c> lookup table.
    /// </summary>
    /// <param name="token">The detected value.</param>
    /// <returns>The mapped replacement, or <see langword="null" /> if the token is absent from the table.</returns>
    private string? LookupMapping(string token)
    {
        // The lookup table is normally built by the filter service when the strategy is wired up; fall back
        // to the inline mappings only (single-threaded callers such as unit tests) if it was not.
        if (ResolvedMappings == null)
            InitializeMappings(null);

        return ResolvedMappings!.GetValueOrDefault(NormalizeMappingKey(token));
    }

    private string NormalizeMappingKey(string key)
    {
        return CaseSensitive ? key : key.ToLowerInvariant();
    }

    /// <summary>
    ///     Resolves a <c>MAP_REPLACE</c> replacement from the lookup table or the generator. Returns the mapped value
    ///     if the token is in the table; otherwise the generator's output if one is configured and it produces an
    ///     accepted value; otherwise <see langword="null" /> to signal that the caller should apply the fallback
    ///     strategy.
    /// </summary>
    private string? ResolveMapReplacement(string token, string? label)
    {
        var mapped = LookupMapping(token);
        if (mapped != null) return mapped;

        // Skip the generator while re-scanning a previously generated value: the re-scan runs the filter
        // pipeline over a candidate, and invoking a generator there would recurse.
        if (ReplacementGenerator != null && !IsRescanning)
        {
            try
            {
                var generated = ReplacementGenerator.Generate(token, label);
                if (IsAcceptableGeneratedValue(token, generated))
                    return generated;
            }
            catch (Exception)
            {
                // The token is not logged. The caller applies the fallback strategy.
            }
        }

        return null;
    }

    /// <summary>
    ///     Whether a generated <c>MAP_REPLACE</c> value may be used: it must be non-blank, must not simply repeat the
    ///     original token (case-insensitively), and must not reintroduce detectable PII (re-scanned via
    ///     <see cref="AbstractFilterStrategy.ReplacementValidator" />).
    /// </summary>
    private bool IsAcceptableGeneratedValue(string token, string? generated)
    {
        if (string.IsNullOrWhiteSpace(generated))
            return false;

        // Reject a replacement that is just the original value again (case-insensitively), which would leave
        // the token effectively unredacted.
        if (string.Equals(generated.Trim(), token.Trim(), StringComparison.OrdinalIgnoreCase))
            return false;

        // Re-scan the generated value to confirm the generator did not reintroduce PII.
        if (ReplacementValidator != null && ReplacementValidator.ContainsPii(generated))
            return false;

        return true;
    }

    private string MaskToken(string token)
    {
        // A fixed length is not capped at the value's, which would show how long a shorter value was. As in Phileas for
        // Java, a length below 1 is 5.
        var length = int.TryParse(MaskLength, NumberStyles.Integer, CultureInfo.InvariantCulture, out var fixedLength)
            ? fixedLength
            : token.Length;
        return new string(MaskCharacter[0], length < 1 ? 5 : length);
    }

    private static string GenerateSalt()
    {
        var bytes = new byte[16];
        RandomNumberGenerator.Fill(bytes);
        return Convert.ToBase64String(bytes);
    }

    private static string HashSha256(string input)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(bytes).ToLower();
    }

    private string HmacToken(string token, string? classification, FilterType filterType)
    {
        // Checked when the filter is built, so this is reached only by a strategy used without its filter.
        var key = Hmac?.GetKey();
        if (string.IsNullOrEmpty(key))
            throw new InvalidOperationException("HMAC_SHA256_REPLACE needs the policy's hmac key.");

        return HmacReplacement.Create(token, filterType, classification, key, HmacCaseInsensitive, HmacLength,
            HmacFormat);
    }

    private Replacement FpeReplacement(string context, string token, string[] window, double confidence,
        string? classification, FilterPattern? filterPattern, FilterType filterType, Fpe fpe, string salt)
    {
        try
        {
            return new Replacement(Utils.Encryption.FormatPreservingEncrypt(fpe, token), salt);
        }
        catch (Exception)
        {
            // The value cannot be format-preserving encrypted (for example its letters and digits allow too
            // few or too many values for FF3); fall back to redaction, matching the Java reference.
            return new Replacement(GetRedactedToken(token, classification, filterType), salt);
        }
    }
}
