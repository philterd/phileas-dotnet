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
        var normalized = Normalize(value, filterType, caseInsensitive);
        var hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(normalized));
        var token = Convert.ToHexString(hash).ToLowerInvariant()[..(length ?? HmacSettings.DefaultLength)];

        return Format(format ?? HmacSettings.DefaultFormat, token, filterType.GetFilterTypeName(), label);
    }

    /// <summary>Normalizes a value so the ways of writing one identifier give one token.</summary>
    internal static string Normalize(string value, FilterType filterType, bool caseInsensitive)
    {
        var nfkc = ReplaceLoneSurrogates(value).Normalize(NormalizationForm.FormKC);

        switch (filterType)
        {
            case FilterType.Ssn:
            case FilterType.Itin:
            case FilterType.CanadaSin:
                return string.Concat(nfkc.Where(char.IsAsciiDigit));
            case FilterType.DriversLicenseNumber:
            case FilterType.PassportNumber:
                return nfkc.ToUpperInvariant().Replace(" ", "").Replace("-", "");
            default:
                var stripped = Strip(nfkc);
                // The invariant culture leaves a dotted capital I as it is; Java lowercases it to i and a combining dot.
                return caseInsensitive ? stripped.ToLowerInvariant().Replace("\u0130", "i\u0307") : stripped;
        }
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

    // Removes what Java's String.strip() removes, which differs from Trim() on five control characters.
    private static string Strip(string value)
    {
        var start = 0;
        var end = value.Length;
        while (start < end && IsJavaWhitespace(value[start])) start++;
        while (end > start && IsJavaWhitespace(value[end - 1])) end--;
        return value[start..end];
    }

    private static bool IsJavaWhitespace(char c)
        => c is >= '\u001C' and <= '\u001F' || (char.IsWhiteSpace(c) && c != '\u0085');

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
