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
using Phileas.Filters;
using Phileas.Filters.Strategies;
using Phileas.Model;
using Phileas.Policy;
using Phileas.Policy.Filters;
using Phileas.Services;
using Xunit;
using PhileasPolicy = Phileas.Policy.Policy;
using PolicySsnStrategy = Phileas.Policy.Filters.Strategies.SsnFilterStrategy;

namespace Phileas.Tests;

public class HmacSha256ReplaceTests
{
    // The policy schema's test vector ($defs/hmac).
    private const string SsnToken = "e14a1195aad4a72f97667b742568d0ee633965278be016a958608e486e3dc662";
    private const string SsnToken16 = "e14a1195aad4a72f";

    private static string Hash(string value)
        => Convert.ToHexString(HMACSHA256.HashData("test-key"u8, Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private static string PolicyJson(string identifiers, string hmac = "\"hmac\": { \"key\": \"test-key\" },")
        => "{" + hmac + "\"identifiers\": {" + identifiers + "}}";

    private static string Ssn(string settings = "", string strategy = "HMAC_SHA256_REPLACE")
        => $"\"ssn\": {{ \"ssnFilterStrategies\": [{{ \"strategy\": \"{strategy}\"{settings} }}] }}";

    private static string Filter(string json, string text, string context = "context", bool validate = true)
        => new FilterService().Filter(PolicySerializer.DeserializeFromJson(json, validate), context, 0, text).FilteredText;

    private static string LoadError(string json, bool validate = true)
        => Assert.Throws<PolicyValidationException>(() => PolicySerializer.DeserializeFromJson(json, validate)).Message;

    [Theory]
    [InlineData("123-45-6789", SsnToken)]
    [InlineData("123456789", SsnToken)]
    [InlineData("234-56-7890", "9fa2a63f39129006175d3eff246f2297260701ac15fe21e066c6e3921021f17a")]
    public void AnSsnIsReplacedWithTheSchemasToken(string ssn, string token)
    {
        Assert.Equal($"SSN {token}.", Filter(PolicyJson(Ssn()), $"SSN {ssn}."));
    }

    [Fact]
    public void HmacLengthKeepsThatManyCharacters()
    {
        Assert.Equal($"SSN {SsnToken16}.", Filter(PolicyJson(Ssn(", \"hmacLength\": 16")), "SSN 123-45-6789."));
    }

    [Fact]
    public void TheStrategyNameIsMatchedInAnyCase()
    {
        Assert.Equal($"SSN {SsnToken}.", Filter(PolicyJson(Ssn(strategy: "hmac_sha256_replace")), "SSN 123-45-6789."));
    }

    [Fact]
    public void TheTokenIsTheSameInEveryDocumentAndContextAndIgnoresSalt()
    {
        var json = PolicyJson(Ssn(", \"salt\": true"));

        Assert.Equal($"SSN {SsnToken}.", Filter(json, "SSN 123-45-6789.", "one"));
        Assert.Equal($"Again {SsnToken}", Filter(json, "Again 123-45-6789", "two"));
    }

    [Fact]
    public void ADifferentKeyGivesADifferentToken()
    {
        Assert.DoesNotContain(SsnToken16,
            Filter(PolicyJson(Ssn(), "\"hmac\": { \"key\": \"other-key\" },"), "SSN 123-45-6789."));
    }

    [Fact]
    public void TheKeyCanBeReadFromTheEnvironment()
    {
        const string name = "PHILEAS_TEST_HMAC_KEY";
        Environment.SetEnvironmentVariable(name, "test-key");
        try
        {
            Assert.Equal($"SSN {SsnToken}.",
                Filter(PolicyJson(Ssn(), $"\"hmac\": {{ \"key\": \"env:{name}\" }},"), "SSN 123-45-6789."));
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void APolicyWithoutTheKeyIsRefusedWhenItLoads(bool validate)
    {
        var message = LoadError(PolicyJson(Ssn(), ""), validate);

        Assert.Contains("/identifiers/ssn/ssnFilterStrategies/0: HMAC_SHA256_REPLACE needs the policy's hmac key", message);
    }

    [Fact]
    public void ADisabledFilterNeedsNoKeyUntilItIsEnabled()
    {
        var policy = PolicySerializer.DeserializeFromJson(
            PolicyJson(Ssn().Replace("\"ssn\": {", "\"ssn\": { \"enabled\": false,"), ""));

        Assert.Equal("SSN 123-45-6789.", new FilterService().Filter(policy, "c", 0, "SSN 123-45-6789.").FilteredText);

        policy.Identifiers.Ssn!.Enabled = true;
        Assert.Throws<InvalidOperationException>(() => new FilterService().Filter(policy, "c", 0, "SSN 123-45-6789."));
    }

    [Fact]
    public void AKeyNamingAnUnsetVariableIsRefusedWhenThePolicyLoads()
    {
        Assert.Contains("PHILEAS_TEST_HMAC_UNSET, which is not set or is empty",
            LoadError(PolicyJson(Ssn(), "\"hmac\": { \"key\": \"env:PHILEAS_TEST_HMAC_UNSET\" },")));
    }

    [Theory]
    [InlineData(", \"hmacLength\": 15", "hmacLength")]
    [InlineData(", \"hmacLength\": 65", "hmacLength")]
    [InlineData(", \"hmacFormat\": \"[%t]\"", "hmacFormat")]
    [InlineData(", \"hmacFormat\": \"%h-%v\"", "hmacFormat")]
    public void AnInvalidLengthOrFormatIsRefusedWhenThePolicyLoads(string settings, string property)
    {
        LoadError(PolicyJson(Ssn(settings)));

        var message = LoadError(PolicyJson(Ssn(settings)), validate: false);
        Assert.Contains(property, message);
        Assert.DoesNotContain("test-key", message);
    }

    [Fact]
    public void APolicyBuiltInCodeWithoutTheKeyIsRefusedWhenUsed()
    {
        var policy = new PhileasPolicy
        {
            Identifiers = new Identifiers
            {
                Ssn = new Ssn { Strategies = [new PolicySsnStrategy { Strategy = "HMAC_SHA256_REPLACE" }] }
            }
        };

        Assert.Throws<InvalidOperationException>(() => new FilterService().Filter(policy, "c", 0, "SSN 123-45-6789."));

        policy.Hmac = new Hmac("test-key");
        Assert.Equal($"SSN {SsnToken}.", new FilterService().Filter(policy, "c", 0, "SSN 123-45-6789.").FilteredText);
    }

    [Theory]
    [InlineData("%h", SsnToken16)]
    [InlineData("[%t-%h]", "[ssn-" + SsnToken16 + "]")]
    [InlineData("[%l-%h]", "[-" + SsnToken16 + "]")]
    [InlineData("%x%%h%%T%", "%x%" + SsnToken16 + "%%T%")]
    [InlineData("%h/%h", SsnToken16 + "/" + SsnToken16)]
    public void HmacFormatReplacesItsPlaceholders(string format, string expected)
    {
        Assert.Equal($"SSN {expected}.",
            Filter(PolicyJson(Ssn($", \"hmacLength\": 16, \"hmacFormat\": \"{format}\"")), "SSN 123-45-6789."));
    }

    private static string CustomIdentifier(string classification, bool caseSensitive, string settings = "",
        string pattern = "AB-[0-9]{6}")
        => $"{{ \"classification\": \"{classification}\", \"pattern\": \"{pattern}\", "
           + $"\"caseSensitive\": {(caseSensitive ? "true" : "false")}, "
           + $"\"identifierFilterStrategies\": [{{ \"strategy\": \"HMAC_SHA256_REPLACE\"{settings} }}] }}";

    [Fact]
    public void ALabelContainingPercentHIsNotScannedAgain()
    {
        var json = PolicyJson("\"identifiers\": ["
                              + CustomIdentifier("%h%t", true, ", \"hmacFormat\": \"%l:%h\"") + "]");

        Assert.Equal($"Case %h%t:{Hash("AB-123456")}", Filter(json, "Case AB-123456"));
    }

    [Fact]
    public void ACaseInsensitiveCustomIdentifierIsLowercased()
    {
        var json = PolicyJson("\"identifiers\": [" + CustomIdentifier("case", false) + "]");

        Assert.Equal($"{Hash("ab-123456")} {Hash("ab-123456")}", Filter(json, "AB-123456 ab-123456"));
    }

    [Fact]
    public void AClassificationWithACaseSensitiveIdentifierIsNotLowercased()
    {
        var json = PolicyJson("\"identifiers\": [" + CustomIdentifier("case", false) + ","
                              + CustomIdentifier("case", true, pattern: "CD-[0-9]{6}") + "]");

        Assert.Equal(Hash("AB-123456"), Filter(json, "AB-123456"));
    }

    [Fact]
    public void MapReplaceFallsBackToTheToken()
    {
        const string settings = ", \"mappings\": { \"234-56-7890\": \"mapped\" }, \"hmacLength\": 16, "
                                + "\"hmacFormat\": \"[%t-%h]\", \"fallbackStrategy\": \"HMAC_SHA256_REPLACE\"";

        Assert.Equal($"mapped and [ssn-{SsnToken16}]",
            Filter(PolicyJson(Ssn(settings, "MAP_REPLACE")), "234-56-7890 and 123-45-6789"));
        Assert.Contains("needs the policy's hmac key", LoadError(PolicyJson(Ssn(settings, "MAP_REPLACE"), "")));
    }

    [Fact]
    public void ZipCodesDatesAndDictionaryTermsAreHashedWithTheirTypes()
    {
        const string strategy = "[{ \"strategy\": \"HMAC_SHA256_REPLACE\", \"hmacFormat\": \"<%t %h>\" }]";
        var json = PolicyJson($"\"zipCode\": {{ \"zipCodeFilterStrategy\": {strategy} }}, "
                              + $"\"date\": {{ \"dateFilterStrategies\": {strategy} }}, "
                              + $"\"dictionaries\": [{{ \"classification\": \"project\", \"terms\": [\"bluebird\"], "
                              + $"\"customFilterStrategies\": {strategy} }}]");

        Assert.Equal($"<zip-code {Hash("902100110")}> on <date {Hash("01/15/1990")}> for "
                     + $"<{FilterType.CustomDictionary.GetFilterTypeName()} {Hash("bluebird")}>",
            Filter(json, "90210-0110 on 01/15/1990 for bluebird"));
    }

    [Theory]
    [InlineData(FilterType.Ssn, false, "１２３-45 6789", "123456789")]
    [InlineData(FilterType.Itin, false, "912-70-1234", "912701234")]
    [InlineData(FilterType.CanadaSin, false, "271 835 464", "271835464")]
    [InlineData(FilterType.DriversLicenseNumber, false, "d123-4567 890", "D1234567890")]
    [InlineData(FilterType.PassportNumber, false, "x 1234567", "X1234567")]
    [InlineData(FilterType.EmailAddress, false, " User@example.com\n", "user@example.com")]
    [InlineData(FilterType.Identifier, true, " Case-1 ", "case-1")]
    [InlineData(FilterType.Identifier, true, "\u0130D-1", "i\u0307d-1")]
    [InlineData(FilterType.Surname, false, "José", "josé")]
    // The schema's whitespace: U+001F is, and U+0085 is not.
    [InlineData(FilterType.Url, false, "\u001Fa\u0085", "a\u0085")]
    public void ValuesAreNormalizedAsTheSchemaDefines(FilterType filterType, bool caseInsensitive, string value,
        string expected)
    {
        Assert.Equal(expected, HmacReplacement.Normalize(value, filterType, caseInsensitive));
    }

    [Fact]
    public void HalfASurrogatePairDoesNotStopTheFilter()
    {
        Assert.Equal("a?b\U0001F600", HmacReplacement.Normalize("a\uD800b\U0001F600", FilterType.Surname, false));
    }

    [Fact]
    public void TheKeyIsNotSerializedWithTheStrategyItIsGivenTo()
    {
        var strategy = new Phileas.Filters.Strategies.Rules.SsnFilterStrategy { Hmac = new Hmac("test-key") };

        Assert.DoesNotContain("test-key", System.Text.Json.JsonSerializer.Serialize(strategy));
    }

    [Fact]
    public void APolicyRoundTripsItsHmacSettings()
    {
        var json = PolicyJson(Ssn(", \"hmacLength\": 16, \"hmacFormat\": \"[%t-%h]\""));
        var saved = PolicySerializer.SerializeToJson(PolicySerializer.DeserializeFromJson(json));

        Assert.Equal($"SSN [ssn-{SsnToken16}].", Filter(saved, "SSN 123-45-6789."));
    }

    [Fact]
    public void PhiSqlCompilesToTheStrategy()
    {
        Environment.SetEnvironmentVariable("PHILEAS_TEST_PHISQL_HMAC_KEY", "test-key");
        try
        {
            var policy = PhileasPolicy.FromPhiSQL("""
                POLICY tokens;
                CONFIGURE HMAC KEY FROM ENV 'PHILEAS_TEST_PHISQL_HMAC_KEY';
                REDACT SSN WITH HMAC_SHA256(length=16, format='[%t-%h]');
                """);

            Assert.Equal($"SSN [ssn-{SsnToken16}].",
                new FilterService().Filter(policy, "c", 0, "SSN 123-45-6789.").FilteredText);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PHILEAS_TEST_PHISQL_HMAC_KEY", null);
        }
    }
}
