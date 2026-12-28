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

using System.Net;
using System.Security.Cryptography;
using System.Text;
using Phileas.Filters;
using Phileas.Filters.PhEye;
using Phileas.Filters.Strategies;
using Phileas.Filters.Strategies.Rules;
using Phileas.Model;
using Phileas.Policy;
using Phileas.Policy.Filters;
using Phileas.Services;
using Xunit;
using PhileasPolicy = Phileas.Policy.Policy;

namespace Phileas.Tests;

/// <summary>
///     The normalization rules of <c>HMAC_SHA256_REPLACE</c>. The 16-character tokens are the examples of redaction
///     policy schema 1.5.0 under the key <c>test-key</c>, which Phileas for Java also gives.
/// </summary>
public class KeyedHashNormalizationTests
{
    private const string Strategy = "[{ \"strategy\": \"HMAC_SHA256_REPLACE\", \"hmacLength\": 16 }]";

    private static string Token(string value)
        => Convert.ToHexString(HMACSHA256.HashData("test-key"u8, Encoding.UTF8.GetBytes(value))).ToLowerInvariant()[..16];

    private static string Filter(string identifiers, string text)
        => new FilterService().Filter(PolicySerializer.DeserializeFromJson(
            "{ \"hmac\": { \"key\": \"test-key\" }, \"identifiers\": {" + identifiers + "} }"), "context", 0, text).FilteredText;

    [Theory]
    [InlineData("creditCard", "creditCardFilterStrategies", "4111 1111 1111 1111", "b9a296a413d12fc6")]
    [InlineData("creditCard", "creditCardFilterStrategies", "4111-1111-1111-1111", "b9a296a413d12fc6")]
    [InlineData("creditCard", "creditCardFilterStrategies", "4111111111111111", "b9a296a413d12fc6")]
    [InlineData("ibanCode", "ibanCodeFilterStrategies", "GB82 WEST 1234 5698 7654 32", "b10e95a22aa5a578")]
    [InlineData("ibanCode", "ibanCodeFilterStrategies", "GB82WEST12345698765432", "b10e95a22aa5a578")]
    [InlineData("macAddress", "macAddressFilterStrategies", "00:1A:2B:3C:4D:5E", "7337b2b296f83c50")]
    [InlineData("macAddress", "macAddressFilterStrategies", "00-1a-2b-3c-4d-5e", "7337b2b296f83c50")]
    [InlineData("emailAddress", "emailAddressFilterStrategies", "Jane.Doe@Example.com", "6d478d476eced4d4")]
    [InlineData("emailAddress", "emailAddressFilterStrategies", "jane.doe@example.com", "6d478d476eced4d4")]
    [InlineData("ein", "einFilterStrategies", "12-3456789", "e14a1195aad4a72f")]
    public void AValueFoundInTextGetsTheSchemasToken(string filter, string strategies, string value, string token)
    {
        Assert.Equal($"Found {token} today.", Filter($"\"{filter}\": {{ \"{strategies}\": {Strategy} }}", $"Found {value} today."));
    }

    [Theory]
    [InlineData("ACME Corp", "f602f85bdcbdc398")]
    [InlineData("acme corp", "f602f85bdcbdc398")]
    [InlineData("ACME  Corp", "f602f85bdcbdc398")]
    [InlineData("New York", "f01cc9d6ac9e6acb")]
    [InlineData("NEW YORK", "f01cc9d6ac9e6acb")]
    [InlineData("John Smith", "c7d05f56f228f568")]
    [InlineData("Smith, John", "c769d0b887588682")]
    public void ADictionaryTermUsesTheNameRule(string value, string token)
    {
        var identifiers = "\"dictionaries\": [{ \"classification\": \"terms\", "
                          + "\"terms\": [\"Acme Corp\", \"New York\", \"John Smith\", \"Smith, John\"], "
                          + $"\"customFilterStrategies\": {Strategy} }}]";

        Assert.Equal($"Found {token} today.", Filter(identifiers, $"Found {value} today."));
    }

    // A misspelling is hashed as it is written, so a false match does not get the term's token.
    [Fact]
    public void AFuzzyDictionaryMatchIsHashedAsTheTextFound()
    {
        var identifiers = "\"dictionaries\": [{ \"classification\": \"terms\", \"terms\": [\"Washington\"], "
                          + $"\"fuzzy\": true, \"sensitivity\": \"low\", \"customFilterStrategies\": {Strategy} }}]";

        Assert.Equal($"From {Token("washingtom")} today.", Filter(identifiers, "From WASHINGTOM today."));
    }

    [Theory]
    [InlineData(FilterType.Person)]
    [InlineData(FilterType.FirstName)]
    [InlineData(FilterType.Surname)]
    [InlineData(FilterType.LocationCity)]
    [InlineData(FilterType.LocationCounty)]
    [InlineData(FilterType.LocationState)]
    [InlineData(FilterType.Hospital)]
    [InlineData(FilterType.CustomDictionary)]
    public void NamesIgnoreCaseAndSpacing(FilterType type)
    {
        Assert.Equal("new york", HmacReplacement.Normalize("New York", type, false));
        Assert.Equal("new york", HmacReplacement.Normalize("NEW YORK", type, false));
        Assert.Equal("new york", HmacReplacement.Normalize(" \tNEW \u00A0\n York\u2028", type, false));
        Assert.Equal("smith, john", HmacReplacement.Normalize("Smith, John", type, false));
        // U+001C to U+001F are whitespace and U+0085 is not, unlike char.IsWhiteSpace.
        Assert.Equal("a b", HmacReplacement.Normalize("\u001FA\u001C\u001D\u001EB", type, false));
        Assert.Equal("a\u0085b", HmacReplacement.Normalize("A\u0085B", type, false));
    }

    [Theory]
    [InlineData(FilterType.Surname, false)]
    [InlineData(FilterType.Identifier, true)]
    public void AFinalSigmaIsWrittenAsASigma(FilterType type, bool caseInsensitive)
    {
        foreach (var value in new[] { "ΝΙΚΟΣ", "Νικος", "νικοσ" })
            Assert.Equal("νικοσ", HmacReplacement.Normalize(value, type, caseInsensitive));
        Assert.Equal("6a8626f5941efcc7", Token("νικοσ"));
    }

    [Theory]
    [InlineData(FilterType.Ssn, "123.45.6789", "123456789")]
    [InlineData(FilterType.Itin, "912-70-1234", "912701234")]
    [InlineData(FilterType.CanadaSin, "046 454 286", "046454286")]
    [InlineData(FilterType.CreditCard, "4111.1111.1111.1111", "4111111111111111")]
    [InlineData(FilterType.Ein, "12-3456789", "123456789")]
    [InlineData(FilterType.ZipCode, "12345-6789", "123456789")]
    [InlineData(FilterType.BankRoutingNumber, "0210-0002-1", "021000021")]
    [InlineData(FilterType.IbanCode, "gb82-west-1234", "GB82WEST1234")]
    [InlineData(FilterType.Vin, "1hgcm82633a004352", "1HGCM82633A004352")]
    [InlineData(FilterType.TrackingNumber, "1z 999 aa1 01 2345 6784", "1Z999AA10123456784")]
    [InlineData(FilterType.MacAddress, "001A.2B3C.4D5E", "001a2b3c4d5e")]
    // A value that does not fit the rule is only trimmed, so different values keep different tokens.
    [InlineData(FilterType.ZipCode, " K1A 0B1 ", "K1A 0B1")]
    [InlineData(FilterType.ZipCode, "V1C 0D1", "V1C 0D1")]
    [InlineData(FilterType.CreditCard, "XXXX-XXXX-XXXX-1111", "XXXX-XXXX-XXXX-1111")]
    [InlineData(FilterType.CreditCard, "1111", "1111")]
    [InlineData(FilterType.Ssn, "N/A", "N/A")]
    [InlineData(FilterType.Ssn, "unknown", "unknown")]
    [InlineData(FilterType.Ssn, " - ", "-")]
    [InlineData(FilterType.Vin, " n/a ", "n/a")]
    [InlineData(FilterType.MacAddress, " Unknown ", "Unknown")]
    // Only ASCII letters and digits are kept: the first is an Arabic-Indic digit, which NFKC leaves as it is.
    [InlineData(FilterType.Ssn, "12-\u0663", "12-\u0663")]
    [InlineData(FilterType.IbanCode, "gb82-é", "gb82-é")]
    // An email address keeps the whitespace inside it, unlike a name.
    [InlineData(FilterType.EmailAddress, " \"A  B\"@Example.com ", "\"a  b\"@example.com")]
    // U+200B is not whitespace.
    [InlineData(FilterType.Surname, "\u200BLee", "\u200Blee")]
    [InlineData(FilterType.Surname, "\u0130lk", "i\u0307lk")]
    // These only have surrounding whitespace removed.
    [InlineData(FilterType.PhoneNumber, " (215) 555-0123 ", "(215) 555-0123")]
    [InlineData(FilterType.IpAddress, "2001:DB8::1", "2001:DB8::1")]
    [InlineData(FilterType.BitcoinAddress, "1BvBMSEYstWetqTFn5Au4m4GFg7xJaNVN2", "1BvBMSEYstWetqTFn5Au4m4GFg7xJaNVN2")]
    public void EachFilterHasItsRule(FilterType type, string value, string expected)
    {
        Assert.Equal(expected, HmacReplacement.Normalize(value, type, false));
    }

    [Fact]
    public void TheRuleAppliesWithEverySeparator()
    {
        const string separators = "\t\n\u000B\f\r\u001C\u001D\u001E\u001F \u0085\u00A0\u1680\u180E\u2000\u2007\u2028\u2029"
                                  + "\u202F\u205F\u3000-\u00AD\u2010\u2011\u2012\u2013\u2014\u2015\u2212\uFE58\uFE63\uFF0D.:";
        foreach (var c in separators)
            Assert.Equal("123456789", HmacReplacement.Normalize($"123{c}45{c}6789", FilterType.Ssn, false));
        foreach (var c in "/_*#,")
            Assert.Equal($"123{c}45", HmacReplacement.Normalize($"123{c}45", FilterType.Ssn, false));
    }

    // Each character left after NFKC whose uppercase in Java (Locale.ROOT) differs from ToUpperInvariant, and that
    // uppercase, in hex. U+019B and U+0264 are left out: theirs depends on the runtime's Unicode version.
    private const string JavaUppercase =
        "df=53 53;131=49;1f0=4a 30c;390=399 308 301;3b0=3a5 308 301;1e96=48 331;1e97=54 308;"
        + "1e98=57 30a;1e99=59 30a;1f50=3a5 313;1f52=3a5 313 300;1f54=3a5 313 301;1f56=3a5 313 342;1f80=1f08 399;"
        + "1f81=1f09 399;1f82=1f0a 399;1f83=1f0b 399;1f84=1f0c 399;1f85=1f0d 399;1f86=1f0e 399;1f87=1f0f 399;"
        + "1f88=1f08 399;1f89=1f09 399;1f8a=1f0a 399;1f8b=1f0b 399;1f8c=1f0c 399;1f8d=1f0d 399;1f8e=1f0e 399;"
        + "1f8f=1f0f 399;1f90=1f28 399;1f91=1f29 399;1f92=1f2a 399;1f93=1f2b 399;1f94=1f2c 399;1f95=1f2d 399;"
        + "1f96=1f2e 399;1f97=1f2f 399;1f98=1f28 399;1f99=1f29 399;1f9a=1f2a 399;1f9b=1f2b 399;1f9c=1f2c 399;"
        + "1f9d=1f2d 399;1f9e=1f2e 399;1f9f=1f2f 399;1fa0=1f68 399;1fa1=1f69 399;1fa2=1f6a 399;1fa3=1f6b 399;"
        + "1fa4=1f6c 399;1fa5=1f6d 399;1fa6=1f6e 399;1fa7=1f6f 399;1fa8=1f68 399;1fa9=1f69 399;1faa=1f6a 399;"
        + "1fab=1f6b 399;1fac=1f6c 399;1fad=1f6d 399;1fae=1f6e 399;1faf=1f6f 399;1fb2=1fba 399;1fb3=391 399;"
        + "1fb4=386 399;1fb6=391 342;1fb7=391 342 399;1fbc=391 399;1fc2=1fca 399;1fc3=397 399;1fc4=389 399;"
        + "1fc6=397 342;1fc7=397 342 399;1fcc=397 399;1fd2=399 308 300;1fd6=399 342;1fd7=399 308 342;1fe2=3a5 308 300;"
        + "1fe4=3a1 313;1fe6=3a5 342;1fe7=3a5 308 342;1ff2=1ffa 399;1ff3=3a9 399;1ff4=38f 399;1ff6=3a9 342;"
        + "1ff7=3a9 342 399;1ffc=3a9 399";

    [Fact]
    public void UppercasingMatchesJava()
    {
        static string Text(string hex) => string.Concat(hex.Split(' ').Select(h => char.ConvertFromUtf32(Convert.ToInt32(h, 16))));

        foreach (var pair in JavaUppercase.Split(';').Select(p => p.Split('=')))
            Assert.Equal("A" + Text(pair[1]) + "1",
                HmacReplacement.Normalize("a" + Text(pair[0]) + "-1", FilterType.PassportNumber, false));

        Assert.Equal("SSÉ12", HmacReplacement.Normalize("ßé 12", FilterType.DriversLicenseNumber, false));
    }

    // A PhEye strategy has the type PhEye whatever the model found, so the label decides the rule.
    [Theory]
    [InlineData("PERSON", "john smith")]
    [InlineData("name", "john smith")]
    [InlineData("Name", "john smith")]
    [InlineData("organization", "JOHN  Smith")]
    public void APhEyeValueIsNormalizedByItsLabel(string label, string normalized)
    {
        var strategy = new PhEyeFilterStrategy
        {
            Strategy = AbstractFilterStrategy.HmacSha256Replace, HmacLength = 16, Hmac = new Hmac("test-key")
        };
        var configuration = new FilterConfiguration.Builder().WithStrategies([strategy]).WithHmac(new Hmac("test-key")).Build();
        var response = $$"""[{"start": 0, "end": 11, "label": "{{label}}", "text": "JOHN  Smith", "score": 0.99}]""";
        var filter = new PhEyeFilter(configuration,
            new PhEyeConfiguration { Endpoint = "http://localhost:8080", Labels = [label] }, false,
            new Dictionary<string, double>(), new HttpClient(new FixedResponse(response)));

        var span = Assert.Single(filter.Filter(new PhileasPolicy(), "context", 0, "JOHN  Smith").Spans);
        Assert.Equal(Token(normalized), span.Replacement);
    }

    [Fact]
    public void ACustomIdentifiersClassificationDoesNotMakeItAName()
    {
        var identifiers = "\"identifiers\": [{ \"classification\": \"name\", \"pattern\": \"AB-[0-9]{6}\", "
                          + $"\"caseSensitive\": true, \"identifierFilterStrategies\": {Strategy} }}]";

        Assert.Equal($"Case {Token("AB-123456")}", Filter(identifiers, "Case AB-123456"));
    }

    // string.Normalize() throws on U+FFFE, which would stop the whole document from being redacted.
    [Fact]
    public void ANoncharacterDoesNotStopTheFilter()
    {
        Assert.Equal("file\uFFFE12\uFFFE", HmacReplacement.Normalize("\uFB01le\uFFFE１２\uFFFE", FilterType.Url, false));

        var identifiers = "\"identifiers\": [{ \"classification\": \"code\", \"pattern\": \"ID-\\\\S+\", "
                          + $"\"caseSensitive\": true, \"identifierFilterStrategies\": {Strategy} }}]";
        Assert.Equal($"Case {Token("ID-12\uFFFE34")}", Filter(identifiers, "Case ID-12\uFFFE34"));
    }

    private sealed class FixedResponse(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
    }
}
