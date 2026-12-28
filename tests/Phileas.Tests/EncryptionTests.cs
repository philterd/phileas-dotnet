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
using Phileas.Policy;
using Phileas.Utils;
using Xunit;

namespace Phileas.Tests;

public class EncryptionTests
{
    private const string Key = "9EE7A356FDFE43F069500B0086758346E66D8583E0CE1CFCA04E50F67ECCE5D1";

    [Theory]
    [InlineData("D8E7920AFA330A73", "890121234567890000", "750918814058654607")]
    [InlineData("9A768A92F60E12D8", "890121234567890000", "018989839189395384")]
    [InlineData("D8E7920AFA330A73", "89012123456789000000789000000", "48598367162252569629397416226")]
    public void FormatPreservingEncryptionMatchesFf3Vectors(string tweak, string plainText, string expected)
    {
        var fpe = new Fpe("EF4359D8D580AA4F7F036D6F04FC6A94", tweak);

        var encrypted = Encryption.FormatPreservingEncrypt(fpe, plainText);

        Assert.Equal(expected, encrypted);
        Assert.Equal(plainText, Encryption.FormatPreservingDecrypt(fpe, encrypted));
    }

    [Fact]
    public void FormatPreservingEncryptionRejectsShortInput()
    {
        var fpe = new Fpe("EF4359D8D580AA4F7F036D6F04FC6A94", "D8E7920AFA330A73");
        Assert.Throws<FormatPreservingEncryptionException>(() => Encryption.FormatPreservingEncrypt(fpe, "12345"));
    }

    [Fact]
    public void FormatPreservingEncryptionRejectsLongInput()
    {
        var fpe = new Fpe("EF4359D8D580AA4F7F036D6F04FC6A94", "D8E7920AFA330A73");
        var tooLong = new string('1', 57);
        Assert.Throws<FormatPreservingEncryptionException>(() => Encryption.FormatPreservingEncrypt(fpe, tooLong));
    }

    private static readonly Fpe LettersFpe = new("EF4359D8D580AA4F7F036D6F04FC6A94", "D8E7920AFA330A73");

    // Generated with Phileas for Java's Encryption.formatPreservingEncrypt (philterd/phileas#577, 7dc5895f) and the
    // same key and tweak, so both runtimes give the same replacement for the same value.
    [Theory]
    [InlineData("123-45-6789", "096-61-6337")]
    [InlineData("AB1234567", "PC7813129")]
    [InlineData("CD1234567", "ML7118218")]
    [InlineData("Zz1234567", "Zs3645400")]
    [InlineData("XY1234567", "VS2447384")]
    [InlineData("Avery Example", "Zynhh Buzairp")]
    [InlineData("Jordan Sample", "Rmeufl Bydlcf")]
    [InlineData("GB82WEST12345698765432", "KI60EPTZ70625350983087")]
    [InlineData("O'Neil-Smith Jr.", "J'Lxrz-Gwbgf Nc.")]
    [InlineData("1HGCM82633A004352", "0ABWS86445J111238")]
    [InlineData("a1-B2-c3-D4", "m5-F6-g2-Z5")]
    [InlineData("AB1234", "HZ6322")]
    [InlineData("Avery", "Pzcne")]
    [InlineData("abcdefgh", "rjlulsvq")]
    [InlineData("ABCDEFGH", "RJLULSVQ")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "czvbiyaeqwuefngeufqjzssdjycqqqsoddxmnxm")]
    public void FormatPreservingEncryptionMatchesJava(string value, string expected)
    {
        Assert.Equal(expected, Encryption.FormatPreservingEncrypt(LettersFpe, value));
        Assert.Equal(value, Encryption.FormatPreservingDecrypt(LettersFpe, expected));
    }

    [Fact]
    public void FormatPreservingEncryptionGivesValuesThatDifferInTheirLettersDifferentReplacements()
    {
        string[] values = ["AB1234567", "CD1234567", "XY1234567", "Zz1234567"];
        var encrypted = values.Select(v => Encryption.FormatPreservingEncrypt(LettersFpe, v)).ToHashSet();
        Assert.Equal(values.Length, encrypted.Count);

        Assert.NotEqual(Encryption.FormatPreservingEncrypt(LettersFpe, "GB82WEST12345698765432"),
            Encryption.FormatPreservingEncrypt(LettersFpe, "GB82EAST12345698765432"));
        Assert.NotEqual(Encryption.FormatPreservingEncrypt(LettersFpe, "Avery Example"),
            Encryption.FormatPreservingEncrypt(LettersFpe, "Jordan Sample"));
    }

    [Theory]
    [InlineData("AB1234567")]
    [InlineData("Zz1234567")]
    [InlineData("GB82WEST12345698765432")]
    [InlineData("Avery Example")]
    [InlineData("O'Neil-Smith Jr.")]
    [InlineData("1HGCM82633A004352")]
    [InlineData("a1-B2-c3-D4")]
    public void FormatPreservingEncryptionKeepsEachCharactersKindCaseAndPosition(string value)
    {
        var encrypted = Encryption.FormatPreservingEncrypt(LettersFpe, value);
        Assert.Equal(value.Length, encrypted.Length);
        Assert.NotEqual(value, encrypted);

        for (var i = 0; i < value.Length; i++)
        {
            var p = value[i];
            var e = encrypted[i];
            if (char.IsDigit(p))
                Assert.InRange(e, '0', '9');
            else if (char.IsUpper(p))
                Assert.InRange(e, 'A', 'Z');
            else if (char.IsLower(p))
                Assert.InRange(e, 'a', 'z');
            else
                Assert.Equal(p, e);
        }
    }

    [Fact]
    public void FormatPreservingDecryptionRestoresLettersDigitsAndBoth()
    {
        var random = new Random(242);
        const string alphabet = "0123456789abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ-. ";
        var encrypted = new HashSet<string>();
        var values = new HashSet<string>();

        for (var i = 0; i < 3000; i++)
        {
            var length = 6 + random.Next(30);
            var value = new string(Enumerable.Range(0, length).Select(_ => alphabet[random.Next(alphabet.Length)]).ToArray());
            if (!values.Add(value))
                continue;

            string result;
            try
            {
                result = Encryption.FormatPreservingEncrypt(LettersFpe, value);
            }
            catch (FormatPreservingEncryptionException)
            {
                continue;
            }

            Assert.Equal(value, Encryption.FormatPreservingDecrypt(LettersFpe, result));
            Assert.True(encrypted.Add(result), "two values encrypted to " + result);
        }

        Assert.True(encrypted.Count > 2500, encrypted.Count.ToString());
    }

    [Fact]
    public void FormatPreservingEncryptionOfDigitsIsFf3OnTheDigits()
    {
        // Values of digits and separators get the replacements they got before letters were supported, so existing
        // replacements can still be decrypted.
        var random = new Random(60);
        var cipher = new FF3Cipher("EF4359D8D580AA4F7F036D6F04FC6A94", "D8E7920AFA330A73");

        for (var i = 0; i < 500; i++)
        {
            var value = new StringBuilder();
            var digits = new StringBuilder();
            var length = 6 + random.Next(51);
            for (var j = 0; j < length; j++)
            {
                var digit = (char)('0' + random.Next(10));
                value.Append(digit);
                digits.Append(digit);
                if (random.Next(4) == 0)
                    value.Append("-. /()"[random.Next(6)]);
            }

            var expectedDigits = cipher.Encrypt(digits.ToString());
            var expected = new StringBuilder();
            for (int j = 0, k = 0; j < value.Length; j++)
                expected.Append(char.IsDigit(value[j]) ? expectedDigits[k++] : value[j]);

            Assert.Equal(expected.ToString(), Encryption.FormatPreservingEncrypt(LettersFpe, value.ToString()));
        }
    }

    [Fact]
    public void FormatPreservingEncryptionNeedsAMillionToTenToThe56Values()
    {
        // 26 * 26 * 1,000 is fewer than a million values; 26 * 26 * 10,000 is enough.
        Assert.Throws<FormatPreservingEncryptionException>(() => Encryption.FormatPreservingEncrypt(LettersFpe, "AB123"));
        Assert.Equal(6, Encryption.FormatPreservingEncrypt(LettersFpe, "AB1234").Length);

        // Five letters are 11,881,376 values, four are 456,976.
        Assert.Equal(5, Encryption.FormatPreservingEncrypt(LettersFpe, "Avery").Length);
        Assert.Throws<FormatPreservingEncryptionException>(() => Encryption.FormatPreservingEncrypt(LettersFpe, "Jo-An"));

        // 26^39 is below 10^56, 26^40 above it.
        Assert.Equal(39, Encryption.FormatPreservingEncrypt(LettersFpe, new string('a', 39)).Length);
        Assert.Throws<FormatPreservingEncryptionException>(
            () => Encryption.FormatPreservingEncrypt(LettersFpe, new string('a', 40)));
        Assert.Throws<FormatPreservingEncryptionException>(
            () => Encryption.FormatPreservingDecrypt(LettersFpe, new string('a', 40)));
    }

    [Theory]
    [InlineData("Zoë Example")]
    [InlineData("Straße 12345")]
    [InlineData("١٢٣٤٥٦٧")]
    public void FormatPreservingEncryptionRefusesLettersAndDigitsOutsideAscii(string value)
    {
        var e = Assert.Throws<FormatPreservingEncryptionException>(() => Encryption.FormatPreservingEncrypt(LettersFpe, value));
        Assert.DoesNotContain(value[..2], e.Message);
    }

    [Theory]
    [InlineData("123-45-6789 \u00A9", "096-61-6337 \u00A9")] // a symbol that is not a letter is kept, as in Java
    [InlineData("AB1234567\u0301", "PC7813129\u0301")] // a combining accent that is not alphabetic, likewise
    public void FormatPreservingEncryptionKeepsNonAsciiCharactersJavaDoesNotCountAsLetters(string value, string expected)
    {
        Assert.Equal(expected, Encryption.FormatPreservingEncrypt(LettersFpe, value));
    }

    [Theory]
    [InlineData("\u24B61234567", "\u24B61842282")] // a circled letter
    [InlineData("AB1234567\u0363", "PC7813129\u0363")] // a combining small letter a
    public void FormatPreservingEncryptionKeepsOtherAlphabeticCharacters(string value, string expected)
    {
        // Java counts these as letters and refuses the value; .NET cannot tell them from other marks and symbols,
        // so it keeps them in place, as documented in filter-strategies.md.
        Assert.Equal(expected, Encryption.FormatPreservingEncrypt(LettersFpe, value));
    }

    [Fact]
    public void EncryptDecryptRoundTrips()
    {
        var crypto = new Crypto(Key, null);
        const string token = "346596542547526";

        var encrypted = Encryption.Encrypt(token, crypto);

        Assert.Equal(token, Encryption.Decrypt(encrypted, crypto));
    }

    [Fact]
    public void EncryptionIsNonDeterministic()
    {
        // A fresh random nonce per call means the same plaintext encrypts to different ciphertext, so
        // identical values do not produce identical redactions across the corpus.
        var crypto = new Crypto(Key, null);
        const string token = "346596542547526";

        Assert.NotEqual(Encryption.Encrypt(token, crypto), Encryption.Encrypt(token, crypto));
    }

    [Fact]
    public void DecryptRejectsTamperedCiphertext()
    {
        var crypto = new Crypto(Key, null);
        var encrypted = Encryption.Encrypt("sensitive-value", crypto);

        // Flip the last byte (part of the GCM authentication tag); decryption must fail.
        var raw = Convert.FromBase64String(encrypted);
        raw[^1] ^= 0x01;
        var tampered = Convert.ToBase64String(raw);

        Assert.ThrowsAny<CryptographicException>(() => Encryption.Decrypt(tampered, crypto));
    }
}
