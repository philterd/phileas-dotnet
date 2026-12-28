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

using System.Security.Cryptography;
using System.Text;
using Phileas.Model;
using Phileas.Policy;

namespace Phileas.Filters.Strategies;

/// <summary>
///     Computes <c>HMAC_SHA256_REPLACE</c> replacements as the redaction policy schema defines them (<c>$defs/hmac</c>),
///     so every Phileas port gives the same token for the same value and key.
/// </summary>
internal static class HmacReplacement
{
    /// <summary>
    ///     Returns the first <paramref name="length" /> characters of the lowercase hex HMAC-SHA256 of the normalized
    ///     value, written in <paramref name="format" />.
    /// </summary>
    public static string Create(string value, FilterType filterType, string? label, string key, bool caseInsensitive,
        int? length, string? format)
    {
        var normalized = Normalize(value, NormalizedAs(filterType, label), caseInsensitive);
        var hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(normalized));
        var token = Convert.ToHexString(hash).ToLowerInvariant()[..(length ?? HmacSettings.DefaultLength)];

        return Format(format ?? HmacSettings.DefaultFormat, token, filterType.GetFilterTypeName(), label);
    }

    /// <summary>
    ///     Normalizes a value by the rules of the policy schema's <c>hmac</c> definition (1.5.0), so the common ways of
    ///     writing one value give one token. Every value is first converted with Unicode NFKC. Then:
    ///     <list type="bullet">
    ///         <item>
    ///             An SSN, ITIN, Canadian SIN, credit card, EIN, ZIP code, bank routing number, or NPI keeps only its
    ///             ASCII digits; an IBAN, VIN, tracking number, or DEA number keeps only its ASCII letters and digits, upper-cased; and a
    ///             MAC address keeps only its hexadecimal digits, lowercased. A value with any character other than
    ///             those and separators, or with none of those, only has surrounding whitespace removed: removing
    ///             characters from <c>N/A</c> or a masked number would give different values one token.
    ///         </item>
    ///         <item>
    ///             A driver's license number, passport number, health plan member ID, medical record number, or MBI is
    ///             upper-cased, with spaces and hyphens removed.
    ///         </item>
    ///         <item>An email address has surrounding whitespace removed and is lowercased.</item>
    ///         <item>
    ///             A person's name, first name, surname, city, county, state, hospital, or custom dictionary term is
    ///             lowercased, with each run of whitespace as one space and none around it.
    ///         </item>
    ///         <item>
    ///             Any other value has surrounding whitespace removed, and is lowercased when
    ///             <paramref name="caseInsensitive" />.
    ///         </item>
    ///     </list>
    ///     A change here changes tokens, which must match the other Phileas ports.
    /// </summary>
    internal static string Normalize(string value, FilterType filterType, bool caseInsensitive)
    {
        var nfkc = ToNfkc(value);

        switch (filterType)
        {
            case FilterType.Ssn:
            case FilterType.Itin:
            case FilterType.Npi:
            case FilterType.CanadaSin:
            case FilterType.CreditCard:
            case FilterType.Ein:
            case FilterType.ZipCode:
            case FilterType.BankRoutingNumber:
                return KeepOnly(nfkc, char.IsAsciiDigit) ?? Trim(nfkc);
            case FilterType.IbanCode:
            case FilterType.Vin:
            case FilterType.TrackingNumber:
            case FilterType.DeaNumber:
                return KeepOnly(nfkc, char.IsAsciiLetterOrDigit)?.ToUpperInvariant() ?? Trim(nfkc);
            case FilterType.MacAddress:
                return KeepOnly(nfkc, char.IsAsciiHexDigit)?.ToLowerInvariant() ?? Trim(nfkc);
            case FilterType.DriversLicenseNumber:
            case FilterType.PassportNumber:
            case FilterType.HealthPlanMemberId:
            case FilterType.MedicalRecordNumber:
            case FilterType.Mbi:
                return Uppercase(nfkc).Replace(" ", "").Replace("-", "");
            case FilterType.EmailAddress:
                return Lowercase(Trim(nfkc));
            case FilterType.Person:
            case FilterType.FirstName:
            case FilterType.Surname:
            case FilterType.LocationCity:
            case FilterType.LocationCounty:
            case FilterType.LocationState:
            case FilterType.Hospital:
            case FilterType.CustomDictionary:
                return Trim(CollapseWhitespace(Lowercase(nfkc)));
            default:
                return caseInsensitive ? Lowercase(Trim(nfkc)) : Trim(nfkc);
        }
    }

    // A PhEye strategy has the type PhEye whatever the model found, so the label says whether the value is a name.
    private static FilterType NormalizedAs(FilterType filterType, string? label)
        => filterType == FilterType.PhEye
           && (string.Equals(label, "person", StringComparison.OrdinalIgnoreCase)
               || string.Equals(label, "name", StringComparison.OrdinalIgnoreCase))
            ? FilterType.Person
            : filterType;

    // The characters of a value that a rule keeps, or null when it has none of them or has a character that is
    // neither one of them nor a separator.
    private static string? KeepOnly(string value, Func<char, bool> isKept)
    {
        var kept = new StringBuilder(value.Length);
        foreach (var c in value)
            if (isKept(c)) kept.Append(c);
            else if (!IsSeparator(c)) return null;

        return kept.Length == 0 ? null : kept.ToString();
    }

    // The policy schema's separators, after NFKC. They include every one the filters match.
    private static bool IsSeparator(char c)
        => IsWhitespace(c) || c is '\u0085' or '\u180E' or '-' or '\u00AD' or (>= '\u2010' and <= '\u2015') or '\u2212'
            or '.' or ':';

    // The policy schema's whitespace, which is not char.IsWhiteSpace: that includes U+0085 and leaves out U+001C to
    // U+001F. NFKC has already turned the other Unicode spaces into U+0020.
    private static bool IsWhitespace(char c)
        => c is (>= '\u0009' and <= '\u000D') or (>= '\u001C' and <= '\u0020') or '\u1680' or '\u2028' or '\u2029';

    private static string Trim(string value)
    {
        var start = 0;
        var end = value.Length;
        while (start < end && IsWhitespace(value[start])) start++;
        while (end > start && IsWhitespace(value[end - 1])) end--;
        return value[start..end];
    }

    private static string CollapseWhitespace(string value)
    {
        var collapsed = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
            if (!IsWhitespace(value[i])) collapsed.Append(value[i]);
            else if (i == 0 || !IsWhitespace(value[i - 1])) collapsed.Append(' ');

        return collapsed.ToString();
    }

    // The invariant culture leaves a dotted capital I (U+0130) as it is, where Unicode's full mapping, and Java, give i
    // and a combining dot. The schema then writes a final sigma (U+03C2) as a sigma (U+03C3).
    private static string Lowercase(string value)
        => value.ToLowerInvariant().Replace("\u0130", "i\u0307").Replace('\u03C2', '\u03C3');

    // The Unicode full uppercase mapping, as Java's toUpperCase(Locale.ROOT). The invariant culture maps one character to
    // one, so it leaves out the dotless i and every letter whose uppercase is more than one character, such as U+00DF.
    private static string Uppercase(string value)
    {
        if (Ascii.IsValid(value)) return value.ToUpperInvariant();

        var upper = new StringBuilder(value.Length);
        foreach (var rune in value.EnumerateRunes())
        {
            var c = rune.ToString();
            upper.Append(rune.Value switch
            {
                0x00DF => "SS",
                0x0131 => "I",
                0x01F0 or 0x0390 or 0x03B0 or (>= 0x1E96 and <= 0x1E99) or (>= 0x1F50 and <= 0x1FFC)
                    => UppercaseComposed(c),
                _ => c.ToUpperInvariant()
            });
        }

        return upper.ToString();
    }

    // A letter with an iota subscript is written as the uppercase of the letter without it, and a capital iota. One with
    // no uppercase of its own is written as the uppercase of its base letter, and its combining marks.
    private static string UppercaseComposed(string c)
    {
        const char iotaSubscript = '\u0345';
        var parts = c.Normalize(NormalizationForm.FormD);

        if (parts.Contains(iotaSubscript))
            return Uppercase(parts.Replace("\u0345", "").Normalize(NormalizationForm.FormC)) + "\u0399";

        var upper = c.ToUpperInvariant();
        return upper == c && char.IsLower(c[0]) ? parts.ToUpperInvariant() : upper;
    }

    // One pass, left to right, so a substituted value, such as a label containing %h, is never scanned again. Any
    // other character, including a % not followed by h, t or l, is written as it is.
    private static string Format(string format, string token, string type, string? label)
    {
        var output = new StringBuilder(format.Length + token.Length);

        for (var i = 0; i < format.Length; i++)
        {
            var next = format[i] == '%' && i + 1 < format.Length ? format[i + 1] : '\0';
            switch (next)
            {
                case 'h': output.Append(token); i++; break;
                case 't': output.Append(type); i++; break;
                case 'l': output.Append(label); i++; break;
                default: output.Append(format[i]); break;
            }
        }

        return output.ToString();
    }

    // Normalize() throws on U+FFFE, which NFKC leaves as it is and never combines with another character, so the text on
    // each side of it is converted on its own.
    private static string ToNfkc(string value)
        => string.Join('\uFFFE', ReplaceLoneSurrogates(value).Split('\uFFFE')
            .Select(part => part.Normalize(NormalizationForm.FormKC)));

    // Normalize() throws on half of a surrogate pair. Java encodes one as '?', so do the same.
    private static string ReplaceLoneSurrogates(string value)
    {
        StringBuilder? fixedValue = null;

        for (var i = 0; i < value.Length; i++)
        {
            if (!char.IsSurrogate(value[i])) continue;
            if (i + 1 < value.Length && char.IsSurrogatePair(value[i], value[i + 1]))
            {
                i++;
                continue;
            }

            fixedValue ??= new StringBuilder(value);
            fixedValue[i] = '?';
        }

        return fixedValue?.ToString() ?? value;
    }
}
