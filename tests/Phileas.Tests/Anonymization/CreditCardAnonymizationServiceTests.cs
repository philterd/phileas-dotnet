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

using Phileas.Policy;
using Phileas.Policy.Filters;
using Phileas.Policy.Filters.Strategies;
using Phileas.Services;
using Phileas.Services.Anonymization;
using Phileas.Services.Validators;
using Xunit;
using PhileasPolicy = Phileas.Policy.Policy;

namespace Phileas.Tests.Anonymization;

public class CreditCardAnonymizationServiceTests
{
    private const string Token = "4111-1111-1111-1111";

    [Fact]
    public void RealisticReplacement()
    {
        var service = new CreditCardAnonymizationService(new InMemoryContextService(), new Random(), AnonymizationMethod.Realistic);
        const string token = Token;
        var replacement = service.Anonymize(token);
        Assert.NotNull(replacement);
        Assert.NotEmpty(replacement);
        Assert.NotEqual(token, replacement);
        Assert.Matches("^[0-9-]*$", replacement);
    }

    // A card of each network. The cases are Phileas for Java's.
    [Theory]
    [InlineData("4111111111111111", "4")]
    [InlineData("4111 1111 1111 1111", "4")]
    [InlineData("4111-1111-1111-1111", "4")]
    [InlineData("4222222222222", "4")]
    [InlineData("4111111111111111110", "4")]
    [InlineData("5555555555554444", "55")]
    [InlineData("2223000048400011", "2223")]
    [InlineData("378282246310005", "37")]
    [InlineData("3782 822463 10005", "37")]
    [InlineData("30569309025904", "305")]
    [InlineData("39000000000005", "39")]
    [InlineData("30950000000000", "3095")]
    [InlineData("6011111111111117", "6011")]
    [InlineData("6440000000000005", "644")]
    [InlineData("3530111333300000", "35")]
    [InlineData("2200000000000004", "2200")]
    [InlineData("675900000000", "67")]
    [InlineData("5018 0000 0009", "5018")]
    [InlineData("6390 0000 0000 0000 9", "6390")]
    [InlineData("6080000000000000", "608")]
    [InlineData("5080000000000002", "508")]
    [InlineData("8100000000000002", "81")]
    [InlineData("6200-0000-0000-0005", "62")]
    [InlineData("6211 1111 1111 1111 116", "62")]
    public void ARealisticReplacementIsAValidCardOfTheSameNetworkAndLayout(string card, string prefix)
    {
        var replace = CardPolicy(new CreditCardFilterStrategy { Strategy = "RANDOM_REPLACE" });
        var redact = CardPolicy(new CreditCardFilterStrategy { Strategy = "REDACT" });
        var service = new FilterService();

        Assert.Equal(prefix.Length, CreditCardAnonymizationService.NetworkPrefixLength(
            card.Replace(" ", "").Replace("-", "")));

        for (var run = 0; run < 20; run++)
        {
            var text = service.Filter(replace, "context", 0, "card " + card + " ok.").FilteredText;
            var replacement = text["card ".Length..^" ok.".Length];

            Assert.NotEqual(card, replacement);
            Assert.StartsWith(prefix, replacement);
            Assert.Equal(Layout(card), Layout(replacement));
            // Detected with onlyValidCreditCardNumbers, so it is a valid number of a known network.
            Assert.Equal("card {{{REDACTED-credit-card}}} ok.",
                service.Filter(redact, "context", 0, text).FilteredText);
        }
    }

    [Fact]
    public void ANumberOfNoKnownNetworkKeepsItsFirstDigitAndLayout()
    {
        var service = new CreditCardAnonymizationService(new InMemoryContextService());

        var replacement = service.Anonymize("9999 9999 9999 9995");

        Assert.StartsWith("9", replacement);
        Assert.Equal("0000 0000 0000 0000", Layout(replacement));
        Assert.True(LuhnValidator.IsValid(replacement));
    }

    [Theory]
    [InlineData("4111")]
    [InlineData("")]
    public void ATokenTooShortToBeACardIsReplacedWithAGeneratedOne(string token)
    {
        var replacement = new CreditCardAnonymizationService(new InMemoryContextService()).Anonymize(token);

        Assert.Equal("0000-0000-0000-0000", Layout(replacement));
        Assert.True(LuhnValidator.IsValid(replacement));
    }

    // This used to look for a different candidate forever.
    [Fact]
    public void WhenEveryCandidateIsTheTokenAUuidIsUsed()
    {
        var service = new CreditCardAnonymizationService(new InMemoryContextService(), new Random(),
            new List<string> { Token, Token });

        Assert.True(Guid.TryParse(service.Anonymize(Token), out _));
    }

    [Fact]
    public void ACandidateThatIsTheTokenIsNotChosen()
    {
        var service = new CreditCardAnonymizationService(new InMemoryContextService(), new Random(),
            new List<string> { Token, "AAA" });

        for (var run = 0; run < 50; run++)
            Assert.Equal("AAA", service.Anonymize(Token));
    }

    private static string Layout(string card)
    {
        return string.Concat(card.Select(c => char.IsAsciiDigit(c) ? '0' : c));
    }

    private static PhileasPolicy CardPolicy(CreditCardFilterStrategy strategy)
    {
        return new PhileasPolicy
        {
            Name = "test",
            Identifiers = new Identifiers
            {
                CreditCard = new CreditCard { Strategies = new List<CreditCardFilterStrategy> { strategy } }
            }
        };
    }

    [Fact]
    public void UuidReplacement()
    {
        var service = new CreditCardAnonymizationService(new InMemoryContextService(), new Random(), AnonymizationMethod.Uuid);
        var replacement = service.Anonymize(Token);
        Assert.NotEqual(Token, replacement);
        Assert.True(replacement.Length >= 32);
    }

    [Fact]
    public void FromListReplacement()
    {
        var candidates = new List<string> { "AAA", "BBB", "CCC" };
        var service = new CreditCardAnonymizationService(new InMemoryContextService(), new Random(), candidates);
        Assert.Contains(service.Anonymize(Token), candidates);
    }

    [Fact]
    public void ExposesContextService()
    {
        var service = new CreditCardAnonymizationService(new InMemoryContextService());
        Assert.NotNull(service.GetContextService());
    }
}
