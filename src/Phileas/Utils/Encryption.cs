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
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Phileas.Policy;

namespace Phileas.Utils;

/// <summary>
///     Authenticated encryption used by the <c>CRYPTO_REPLACE</c> strategy. Mirrors the Java reference:
///     AES-GCM with a fresh random nonce per value and a 128-bit authentication tag. The encryption key
///     is a hexadecimal-encoded AES key (128-, 192-, or 256-bit). The nonce is prepended to the
///     ciphertext so each encrypted value is self-contained: <c>nonce || ciphertext || tag</c>, Base64-encoded.
/// </summary>
public static class Encryption
{
    private const int GcmNonceLength = 12; // 96-bit nonce, recommended for GCM
    private const int GcmTagLength = 16; // 128-bit authentication tag

    // FF3 needs a domain of at least a million values (FF3Cipher.DomainMin), and takes at most 56 radix-10 digits.
    private static readonly BigInteger FpeMinDomain = FF3Cipher.DomainMin;
    private const int FpeMaxDigits = 56;

    /// <summary>
    ///     Encrypts a value with format-preserving encryption. Digits stay digits and ASCII letters stay letters, each
    ///     keeping its case, and every other character, such as a separator, is kept in place. The value's letters and
    ///     digits are read as one number, in base 10 at each digit and base 26 at each letter, which FF3 encrypts in
    ///     radix 10, repeating until the result is again a number that pattern can hold (cycle walking). For a value of
    ///     digits and separators only, this is FF3 on its digits. The <paramref name="fpe" /> key and tweak are
    ///     hex-encoded. Gives the same result as Phileas for Java for the same key, tweak, and value.
    /// </summary>
    /// <exception cref="FormatPreservingEncryptionException">
    ///     The value has a letter or digit outside ASCII, or its letters and digits allow fewer than a million or
    ///     more than 10^56 values. The value is not included in the message.
    /// </exception>
    public static string FormatPreservingEncrypt(Fpe fpe, string token) => FormatPreserving(fpe, token, encrypt: true);

    /// <summary>Reverses <see cref="FormatPreservingEncrypt" /> with the same key and tweak.</summary>
    public static string FormatPreservingDecrypt(Fpe fpe, string token) => FormatPreserving(fpe, token, encrypt: false);

    // Close to Java's Character.isDigit and isAlphabetic, which decide which characters Phileas for Java encrypts.
    // .NET has no test for Unicode's Other_Alphabetic characters (such as circled letters and Indic vowel signs),
    // which Java counts as letters and refuses, and which are kept in place here.
    private static bool IsLetterOrDigit(char c)
        => char.IsDigit(c) || char.IsLetter(c) || char.GetUnicodeCategory(c) == UnicodeCategory.LetterNumber;

    private static string FormatPreserving(Fpe fpe, string value, bool encrypt)
    {
        // Each letter or digit's base (10 or 26), in order. Other characters stay where they are.
        var bases = new int[value.Length];
        var count = 0;
        var domain = BigInteger.One;
        var number = BigInteger.Zero;

        foreach (var c in value)
        {
            if (!IsLetterOrDigit(c))
            {
                continue;
            }

            int numberBase;
            int digit;
            if (c is >= '0' and <= '9')
            {
                numberBase = 10;
                digit = c - '0';
            }
            else if (c is >= 'a' and <= 'z')
            {
                numberBase = 26;
                digit = c - 'a';
            }
            else if (c is >= 'A' and <= 'Z')
            {
                numberBase = 26;
                digit = c - 'A';
            }
            else
            {
                throw new FormatPreservingEncryptionException(
                    "The value has a letter or digit outside ASCII, which format-preserving encryption does not support.");
            }

            bases[count++] = numberBase;
            domain *= numberBase;
            number = number * numberBase + digit;
        }

        // FF3 needs at least a million values, and its radix-10 input is at most 56 digits.
        var width = (domain - 1).ToString(CultureInfo.InvariantCulture).Length;
        if (domain < FpeMinDomain || width > FpeMaxDigits)
        {
            throw new FormatPreservingEncryptionException(
                "The value has too few or too many letters and digits for format-preserving encryption, which needs "
                + $"at least a million possible values and at most 10^{FpeMaxDigits}.");
        }

        try
        {
            var cipher = new FF3Cipher(fpe.GetKey() ?? string.Empty, fpe.GetTweak() ?? string.Empty);

            // Cycle walking: the domain is at least a tenth of 10^width, so this repeats fewer than ten times on
            // average, and it is a permutation of the domain because FF3 is a permutation of 10^width.
            do
            {
                var digits = number.ToString(CultureInfo.InvariantCulture).PadLeft(width, '0');
                number = BigInteger.Parse(encrypt ? cipher.Encrypt(digits) : cipher.Decrypt(digits),
                    CultureInfo.InvariantCulture);
            } while (number >= domain);
        }
        catch (Exception ex)
        {
            // The value is intentionally not included in the message.
            throw new FormatPreservingEncryptionException(
                $"The value could not be format-preserving {(encrypt ? "encrypted" : "decrypted")}.", ex);
        }

        // Write the number back with the same pattern of digits and letters, each letter in the case it had.
        var result = value.ToCharArray();
        for (int i = result.Length - 1, k = count - 1; i >= 0; i--)
        {
            var c = result[i];
            if (!IsLetterOrDigit(c))
            {
                continue;
            }

            number = BigInteger.DivRem(number, bases[k--], out var remainder);
            var d = (int)remainder;
            result[i] = c <= '9' ? (char)('0' + d) : c <= 'Z' ? (char)('A' + d) : (char)('a' + d);
        }

        return new string(result);
    }

    /// <summary>
    ///     Encrypts <paramref name="token" /> with AES-GCM using the (hex-encoded) key from
    ///     <paramref name="crypto" />. Returns Base64 of <c>nonce || ciphertext || tag</c>.
    /// </summary>
    public static string Encrypt(string token, Crypto crypto)
    {
        var key = Convert.FromHexString(crypto.GetKey() ?? string.Empty);
        var nonce = RandomNumberGenerator.GetBytes(GcmNonceLength);
        var plaintext = Encoding.UTF8.GetBytes(token);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[GcmTagLength];

        using (var aes = new AesGcm(key, GcmTagLength))
        {
            aes.Encrypt(nonce, plaintext, ciphertext, tag);
        }

        // Lay out nonce || ciphertext || tag so the value is self-contained and matches the Java
        // reference (whose GCM output is ciphertext || tag).
        var output = new byte[nonce.Length + ciphertext.Length + tag.Length];
        Buffer.BlockCopy(nonce, 0, output, 0, nonce.Length);
        Buffer.BlockCopy(ciphertext, 0, output, nonce.Length, ciphertext.Length);
        Buffer.BlockCopy(tag, 0, output, nonce.Length + ciphertext.Length, tag.Length);
        return Convert.ToBase64String(output);
    }

    /// <summary>
    ///     Decrypts a value produced by <see cref="Encrypt" />, validating the authentication tag.
    /// </summary>
    public static string Decrypt(string encrypted, Crypto crypto)
    {
        var key = Convert.FromHexString(crypto.GetKey() ?? string.Empty);
        var input = Convert.FromBase64String(encrypted);
        if (input.Length < GcmNonceLength + GcmTagLength)
        {
            throw new ArgumentException("The encrypted value is too short to contain a nonce and tag.");
        }

        var nonce = new byte[GcmNonceLength];
        var tag = new byte[GcmTagLength];
        var ciphertext = new byte[input.Length - GcmNonceLength - GcmTagLength];
        Buffer.BlockCopy(input, 0, nonce, 0, GcmNonceLength);
        Buffer.BlockCopy(input, GcmNonceLength, ciphertext, 0, ciphertext.Length);
        Buffer.BlockCopy(input, GcmNonceLength + ciphertext.Length, tag, 0, GcmTagLength);

        var plaintext = new byte[ciphertext.Length];
        using (var aes = new AesGcm(key, GcmTagLength))
        {
            aes.Decrypt(nonce, ciphertext, tag, plaintext);
        }

        return Encoding.UTF8.GetString(plaintext);
    }
}
