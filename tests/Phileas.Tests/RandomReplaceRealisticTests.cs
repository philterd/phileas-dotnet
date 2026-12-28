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

using System.Text.RegularExpressions;
using Phileas.Data.Generators;
using Phileas.Model;
using Phileas.Policy;
using Phileas.Services;
using Phileas.Services.Anonymization;
using Phileas.Services.Validators;
using Xunit;

namespace Phileas.Tests;

/// <summary>
///     RANDOM_REPLACE with the default realistic method, through a policy for each filter: the replacement
///     differs from the detected value and has the shape of a value of its type. The cases are Phileas for
///     Java's, and the values are invented or published examples.
/// </summary>
public class RandomReplaceRealisticTests
{
    private const int Runs = 20;

    private static string Replacement(string filter, string before, string value, string after, string? key = null)
    {
        var policy = PolicySerializer.DeserializeFromJson(
            "{\"identifiers\":{\"" + filter + "\":{\"" + (key ?? filter + "FilterStrategies")
            + "\":[{\"strategy\":\"RANDOM_REPLACE\"}]}}}");
        var text = new FilterService().Filter(policy, "context", 0, before + value + after).FilteredText;

        Assert.StartsWith(before, text);
        Assert.EndsWith(after, text);
        return text[before.Length..^after.Length];
    }

    [Theory]
    [InlineData("age", "she is ", "47", " years old.", @"\d{2}")]
    [InlineData("bankRoutingNumber", "routing ", "021000021", " ok.", @"\d{9}")]
    [InlineData("canadaSin", "sin ", "046-454-286", ".", @"\d{3}-\d{3}-\d{3}")]
    [InlineData("city", "he lived in ", "Boston", " last year.", "[A-Z][A-Za-z .'/-]*")]
    [InlineData("county", "in ", "Fairfax County", " today.", "[A-Z][A-Za-z .'-]*")]
    [InlineData("currency", "paid ", "$100.00", " today.", @"\$\d{3}\.\d{2}")]
    [InlineData("date", "born ", "May 22, 1999", " here.", @"[A-Z][a-z]+ \d{1,2}, \d{4}")]
    [InlineData("driversLicense", "license ", "123456789", " ok.", @"\d{9}")]
    [InlineData("ein", "ein ", "12-3456789", ".", @"\d{2}-\d{7}")]
    [InlineData("emailAddress", "mail ", "john@example.com", " now.", @"[A-Za-z0-9]+@[a-z]+\.com")]
    [InlineData("firstName", "hello ", "John", " there.", "[A-Z][a-z'-]*")]
    [InlineData("hospital", "at ", "Mayo Clinic", " today.", "[A-Z][A-Za-z .,'&/-]*")]
    [InlineData("ibanCode", "iban ", "GB82WEST12345698765432", " ok.", @"GB\d{2}[A-Z]{4}\d{14}")]
    [InlineData("ipAddress", "ip ", "192.168.1.1", " ok.", @"\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3}")]
    [InlineData("ipAddress", "ip ", "2001:db8:0:0:0:0:0:1", " ok.", "[0-9a-f]{4}(:[0-9a-f]{4}){7}")]
    [InlineData("itin", "itin ", "912-70-1234", ".", @"9\d{2}-\d{2}-\d{4}")]
    [InlineData("macAddress", "mac ", "00:1A:2B:3C:4D:5E", " ok.", "[0-9a-f]{2}(:[0-9a-f]{2}){5}")]
    [InlineData("passportNumber", "passport ", "123456789", " ok.", @"\d{9}")]
    [InlineData("passportNumber", "passport ", "03X4567", " ok.", @"\d{2}[A-Z]\d{4}")]
    [InlineData("phoneNumber", "call ", "(202) 555-0143", " now.", @"\(\d{3}\) \d{3}-\d{4}")]
    [InlineData("phoneNumberExtension", "call ", "x1234", " now.", @"[a-z]\d{4}")]
    [InlineData("ssn", "ssn ", "123-45-6789", ".", @"\d{3}-\d{2}-\d{4}")]
    [InlineData("state", "lives in ", "Virginia", " now.", "[A-Z][A-Za-z ]*")]
    [InlineData("streetAddress", "at ", "123 Main Street", " today.", @"\d+ [A-Za-z'-]+ [A-Za-z]+")]
    [InlineData("surname", "hello Mr ", "Smith", " there.", "[A-Z][a-z'-]*")]
    [InlineData("trackingNumber", "tracking ", "1Z999AA10123456784", " ok.", @"\d[A-Z]\d{3}[A-Z]{2}\d{11}")]
    [InlineData("url", "see ", "https://example.com/page", " now.", @"https?://[A-Za-z0-9.-]+\.[a-z]+(/\S*)?")]
    [InlineData("vin", "vin ", "1HGCM82633A004352", " ok.", "[A-HJ-NPR-Z0-9]{17}")]
    [InlineData("zipCode", "zip ", "90210", " ok.", @"\d{5}")]
    public void TheReplacementHasTheShapeOfItsType(string filter, string before, string value, string after,
        string shape)
    {
        for (var run = 0; run < Runs; run++)
        {
            var replacement = Replacement(filter, before, value, after);

            Assert.NotEqual(value, replacement, StringComparer.OrdinalIgnoreCase);
            Assert.Matches("^(?:" + shape + ")$", replacement);
        }
    }

    [Theory]
    [InlineData("GB82WEST12345698765432")]
    [InlineData("DE89370400440532013000")]
    [InlineData("GB82 WEST 1234 5698 7654 32")]
    public void AnIbanReplacementIsValidWithTheSameCountryAndSpaces(string iban)
    {
        for (var run = 0; run < Runs; run++)
        {
            var replacement = Replacement("ibanCode", "iban ", iban, " ok.");

            Assert.StartsWith(iban[..2], replacement);
            Assert.True(Mod97Validator.IsValidIban(replacement), replacement);
            Assert.Equal(Regex.Replace(iban, "[0-9]", "0"),
                Regex.Replace(Regex.Replace(replacement, "[0-9]", "0"), "(?<=^GB00 ?)[A-Z]{4}", "WEST"));
        }
    }

    [Fact]
    public void IpAddressReplacementsAreInRangeAndNotAllTheSame()
    {
        var replacements = Enumerable.Range(0, 50)
            .Select(_ => Replacement("ipAddress", "ip ", "192.168.1.1", " ok.")).ToList();

        Assert.True(replacements.Distinct().Count() > 40);
        Assert.All(replacements, r => Assert.All(r.Split('.'), octet => Assert.InRange(int.Parse(octet), 0, 255)));
    }

    [Fact]
    public void AVinReplacementHasAValidCheckDigit()
    {
        for (var run = 0; run < Runs; run++)
        {
            var vin = Replacement("vin", "vin ", "1HGCM82633A004352", " ok.");
            int[] values = { 1, 2, 3, 4, 5, 6, 7, 8, 0, 1, 2, 3, 4, 5, 0, 7, 0, 9, 2, 3, 4, 5, 6, 7, 8, 9 };
            int[] weights = { 8, 7, 6, 5, 4, 3, 2, 10, 0, 9, 8, 7, 6, 5, 4, 3, 2 };
            var sum = vin.Select((c, i) => (char.IsDigit(c) ? c - '0' : values[c - 'A']) * weights[i]).Sum();

            Assert.Equal("0123456789X"[sum % 11], vin[8]);
        }
    }

    [Theory]
    [InlineData("127NVqnjf8gB9BFAW2dnQeM6wqmy1gbGtv", "^1[1-9A-HJ-NP-Za-km-z]{25,33}$")]
    [InlineData("3J98t1WpEZ73CNmQviecrnyiWrnqRhWNLy", "^3[1-9A-HJ-NP-Za-km-z]{25,34}$")]
    [InlineData("bc1qw508d6qejxtdg4y5r3zarvary0c5xw7kv8f3t4", "^bc1q[02-9ac-hj-np-z]{38}$")]
    [InlineData("bc1qrp33g0q5c5txsp9arysrx4k6zdkfs4nce4xj0gdcccefvpysxf3qccfmv3", "^bc1q[02-9ac-hj-np-z]{58}$")]
    [InlineData("bc1p0xlxvlhemja6c4dqv22uapctqupfhlxm9h8z3k2e72q4k9hcz7vqzk5jj0", "^bc1p[02-9ac-hj-np-z]{58}$")]
    public void ABitcoinReplacementIsAnAddressOfTheSameForm(string address, string shape)
    {
        for (var run = 0; run < Runs; run++)
        {
            var replacement = Replacement("bitcoinAddress", "send to ", address, " now.", "bitcoinFilterStrategies");

            Assert.NotEqual(address, replacement);
            Assert.Matches(shape, replacement);
        }
    }

    [Fact]
    public void AnUpperCaseSegwitAddressStaysUpperCase()
    {
        var service = new BitcoinAddressAnonymizationService(new InMemoryContextService());

        Assert.Matches("^BC1Q[02-9AC-HJ-NP-Z]{38}$",
            service.Anonymize("BC1QW508D6QEJXTDG4Y5R3ZARVARY0C5XW7KV8F3T4"));
    }

    // Published examples: the first block's address, and BIP 173 and BIP 350's.
    [Fact]
    public void BitcoinAddressesAreEncodedWithTheirChecksums()
    {
        Assert.Equal("1A1zP1eP5QGefi2DMPTfTL5SLmv7DivfNa", BitcoinAddressGenerator.Base58Check(
            BitcoinAddressGenerator.P2PkhVersion, Convert.FromHexString("62e907b15cbf27d5425399ebf6f0fb50ebb88f18")));
        Assert.Equal("bc1qw508d6qejxtdg4y5r3zarvary0c5xw7kv8f3t4", BitcoinAddressGenerator.SegwitAddress(0,
            Convert.FromHexString("751e76e8199196d454941c45d1b3a323f1433bd6")));
        Assert.Equal("bc1qrp33g0q5c5txsp9arysrx4k6zdkfs4nce4xj0gdcccefvpysxf3qccfmv3",
            BitcoinAddressGenerator.SegwitAddress(0,
                Convert.FromHexString("1863143c14c5166804bd19203356da136c985678cd4d27a1b8c6329604903262")));
        Assert.Equal("bc1p0xlxvlhemja6c4dqv22uapctqupfhlxm9h8z3k2e72q4k9hcz7vqzk5jj0",
            BitcoinAddressGenerator.SegwitAddress(1,
                Convert.FromHexString("79be667ef9dcbbac55a06295ce870b07029bfcdb2dce28d959f2815b16f81798")));
    }

    [Theory]
    [InlineData(FilterType.FirstName, "JOHN", "^[A-Z'-]+$")]
    [InlineData(FilterType.FirstName, "john", "^[a-z'-]+$")]
    [InlineData(FilterType.Surname, "SMITH", "^[A-Z'-]+$")]
    [InlineData(FilterType.Surname, "smith", "^[a-z'-]+$")]
    public void ANameFollowsTheCaseOfTheText(FilterType filterType, string name, string shape)
    {
        var service = AnonymizationServiceFactory.Create(filterType, new InMemoryContextService(), new Random());

        for (var run = 0; run < Runs; run++)
            Assert.Matches(shape, service.Anonymize(name));
    }

    [Theory]
    [InlineData("€99.00", @"^€\d{2}\.\d{2}$")]
    [InlineData("USD 99.00", @"^USD \d{2}\.\d{2}$")]
    [InlineData("99.00 EUR", @"^\d{2}\.\d{2} EUR$")]
    [InlineData("99.00", @"^\$\d{2}\.\d{2}$")]
    public void ACurrencyAmountKeepsItsMarker(string amount, string shape)
    {
        Assert.Matches(shape, new CurrencyAnonymizationService(new InMemoryContextService()).Anonymize(amount));
    }

    [Fact]
    public void AValueOfAnyOtherTypeKeepsItsShape()
    {
        var service = new AlphanumericAnonymizationService(new InMemoryContextService());

        Assert.Matches(@"^[A-Z]{2}/[a-z]{3}#\d{4} \(\d\)$", service.Anonymize("AB/xyz#1234 (5)"));
    }

    // Nothing in the value can be replaced, so it could only ever produce itself.
    [Fact]
    public void AValueThatCanOnlyProduceItselfIsReplacedWithAUuid()
    {
        var service = new AgeAnonymizationService(new InMemoryContextService());

        Assert.True(Guid.TryParse(service.Anonymize("forty years old"), out _));
    }

    [Fact]
    public void ANumericReplacementIsNotAllZeros()
    {
        var service = new NumericAnonymizationService(new InMemoryContextService());

        Assert.Contains(Enumerable.Range(0, Runs).Select(_ => service.Anonymize("12345678")), r => r != "00000000");
    }
}
