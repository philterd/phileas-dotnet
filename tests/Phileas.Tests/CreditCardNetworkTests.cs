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
using Phileas.Services;
using Phileas.Services.Validators;
using Xunit;
using PhileasPolicy = Phileas.Policy.Policy;

namespace Phileas.Tests;

/// <summary>
///     The card networks and lengths the credit card filter knows. The cases are Phileas for Java's, and the
///     numbers are invented. See philterd/phileas-dotnet#250 and philterd/phileas-dotnet#251.
/// </summary>
public class CreditCardNetworkTests
{
    private static List<string> Find(string input, CreditCard? creditCard = null)
    {
        return new FilterService().Filter(
            new PhileasPolicy
            {
                Name = "t", Identifiers = new Identifiers { CreditCard = creditCard ?? new CreditCard() }
            }, "ctx", 0, input).Spans.Select(span => span.Text).ToList();
    }

    [Theory]
    // Discover
    [InlineData("6440000000000005")]
    [InlineData("6499999999999996")]
    [InlineData("6500000000000000003")]
    [InlineData("60110000000000001")]
    // Mir
    [InlineData("2200000000000004")]
    [InlineData("2204999999999991")]
    [InlineData("2200000000000000004")]
    // Maestro
    [InlineData("675900000000")]
    [InlineData("501800000009")]
    [InlineData("5020000000003")]
    [InlineData("50380000000005")]
    [InlineData("589300000000003")]
    [InlineData("6304000000000000")]
    [InlineData("63900000000000009")]
    [InlineData("670000000000000000")]
    [InlineData("6799990100000000019")]
    // RuPay
    [InlineData("6080000000000000")]
    [InlineData("5080000000000002")]
    [InlineData("8100000000000002")]
    [InlineData("8200000000000001")]
    // Diners Club
    [InlineData("39000000000005")]
    [InlineData("30950000000000")]
    [InlineData("3600000000000000004")]
    // UnionPay
    [InlineData("6200000000000005")]
    [InlineData("6211111111111111116")]
    // Visa and JCB
    [InlineData("4111111111111111110")]
    [InlineData("4111111111119")]
    [InlineData("3530111333300000")]
    [InlineData("3530000000000000003")]
    public void ACardOfEachNetworkIsDetected(string card)
    {
        Assert.True(LuhnValidator.IsValid(card));
        Assert.Equal(new[] { card }, Find("Card number " + card + " on file."));
    }

    [Theory]
    // Fails the Luhn check.
    [InlineData("6440000000000001")]
    [InlineData("6440000000000006")]
    [InlineData("2200000000000001")]
    [InlineData("2200000000000005")]
    [InlineData("675900000001")]
    [InlineData("6080000000000001")]
    [InlineData("39000000000001")]
    [InlineData("39000000000006")]
    [InlineData("6200000000000001")]
    [InlineData("4111111111111111111")]
    // Passes the Luhn check, but is outside the network's ranges or lengths.
    [InlineData("6430000000000007")]
    [InlineData("2205000000000009")]
    [InlineData("41111111111111113")]
    [InlineData("62000000000005")]
    [InlineData("50800000000000007")]
    // 11 and 20 digits.
    [InlineData("67590000005")]
    [InlineData("41111111111111111107")]
    [InlineData("41111111111111111113")]
    public void ANumberThatIsNotACardIsNotDetected(string number)
    {
        Assert.Empty(Find("Card number " + number + " on file."));
    }

    [Theory]
    [InlineData("4111 1111 1111 1111 110")]
    [InlineData("4111-1111-1111-1111-110")]
    [InlineData("6211 1111 1111 1111 116")]
    [InlineData("621111 1111111111116")]
    [InlineData("6 2 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 1 6")]
    [InlineData("6759 0000 0000")]
    [InlineData("6763-0000-00007")]
    [InlineData("6200 0000 0000 0005")]
    [InlineData("3600-000000-0008")]
    [InlineData("4111 1111 1111 1111")]
    public void ACardWithSeparatorsIsDetectedWhole(string card)
    {
        Assert.Equal(new[] { card }, Find("Paid with " + card + " today."));
    }

    // The digits next to a card are not taken as part of it, so they do not keep it from being detected.
    [Theory]
    [InlineData("4111 1111 1111 1111", "123")]
    [InlineData("4111 1111 1111 1111", "1227")]
    [InlineData("4111 1111 1111 1111", "12/27 123")]
    [InlineData("4111111111111111", "12/27")]
    [InlineData("4111-1111-1111-1111", "123")]
    [InlineData("3782 822463 10005", "1234")]
    [InlineData("36000000000008", "12/27")]
    [InlineData("6200 0000 0000 0005", "12/27")]
    [InlineData("6211111111111111116", "12/27")]
    [InlineData("6211 1111 1111 1111 116", "12/27")]
    [InlineData("675900000000", "12/27")]
    [InlineData("60110000000000001", "12/27")]
    public void ACardBeforeAnExpirationDateOrSecurityCodeIsDetected(string card, string after)
    {
        Assert.Equal(new[] { card }, Find("Paid with " + card + " " + after + " today."));
    }

    [Fact]
    public void TwoCardsSideBySideAreTwoSpans()
    {
        Assert.Equal(new[] { "4111 1111 1111 1111", "6200 0000 0000 0005" },
            Find("4111 1111 1111 1111 6200 0000 0000 0005"));
    }

    // The first 16 digits pass the checks for Visa, but end in the middle of the second phone number.
    [Fact]
    public void PhoneNumbersSideBySideAreNotACard()
    {
        Assert.Empty(Find("Call 404-555-0105 404-555-0199 today."));
    }

    [Theory]
    [InlineData("123456789012")]
    [InlineData("1234 5678 9012")]
    [InlineData("1234567890123456789")]
    [InlineData("1234-5678-9012-3456-789")]
    public void WithValidationOff_ANumberOf12Or19DigitsIsDetected(string number)
    {
        Assert.Empty(Find("the payment method is " + number + "."));
        Assert.Equal(new[] { number }, Find("the payment method is " + number + ".",
            new CreditCard { OnlyValidCreditCardNumbers = false }));
    }

    [Theory]
    [InlineData("1730000000000")]
    [InlineData("1730000000000 200")]
    [InlineData("1730000000000 200 15")]
    public void ATimestampBeforeOtherNumbersIsIgnored(string log)
    {
        Assert.Empty(Find("at " + log + " ms",
            new CreditCard { OnlyValidCreditCardNumbers = false, IgnoreWhenInUnixTimestamp = true }));
    }

    // A timestamp is not written with separators, so this is some other number.
    [Fact]
    public void ANumberWithSeparatorsIsNotATimestamp()
    {
        Assert.Equal(new[] { "1800-6799-5812-6" }, Find("at 1800-6799-5812-6 ms",
            new CreditCard { OnlyValidCreditCardNumbers = false, IgnoreWhenInUnixTimestamp = true }));
    }

    [Fact]
    public void WithoutWordBoundaries_ALongCardIsDetectedWhole()
    {
        Assert.Equal(new[] { "4111111111111111110" }, Find("card 4111111111111111110.",
            new CreditCard { OnlyWordBoundaries = false }));
    }
}
