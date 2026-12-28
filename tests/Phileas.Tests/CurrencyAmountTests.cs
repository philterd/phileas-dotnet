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
using Xunit;
using PhileasPolicy = Phileas.Policy.Policy;

namespace Phileas.Tests;

/// <summary>
///     The forms of an amount the currency filter detects, with Phileas for Java's cases. See
///     philterd/phileas-dotnet#192 and philterd/phileas-dotnet#275.
/// </summary>
public class CurrencyAmountTests
{
    private static Phileas.Model.TextFilterResult Filter(string input)
    {
        return new FilterService().Filter(
            new PhileasPolicy { Name = "t", Identifiers = new Identifiers { Currency = new Currency() } },
            "ctx", 0, input);
    }

    private static List<string> Find(string input)
    {
        return Filter(input).Spans.Select(span => span.Text).ToList();
    }

    [Theory]
    [InlineData("Paid 5,000 euros today.", "5,000 euros")]
    [InlineData("The fee is 100 dollars.", "100 dollars")]
    [InlineData("He owed 20 British pounds.", "20 British pounds")]
    [InlineData("He owed 20 pounds sterling.", "20 pounds sterling")]
    [InlineData("He paid 235,000 Swedish crowns.", "235,000 Swedish crowns")]
    [InlineData("He paid 235,000 kronor.", "235,000 kronor")]
    [InlineData("Fined 50,000 Austrian schillings.", "50,000 Austrian schillings")]
    [InlineData("Damages of 10,000 French francs.", "10,000 French francs")]
    [InlineData("Settled for 20,000 Polish złotys.", "20,000 Polish złotys")]
    [InlineData("Awarded 50,000 Russian rubles.", "50,000 Russian rubles")]
    [InlineData("Deal valued at USD 1.5M total.", "USD 1.5M")]
    [InlineData("Deal valued at 1.5M USD total.", "1.5M USD")]
    [InlineData("Deal valued at $1.5M total.", "$1.5M")]
    [InlineData("Grant of EUR 250k approved.", "EUR 250k")]
    [InlineData("Fund reached GBP 2bn last year.", "GBP 2bn")]
    [InlineData("Adjustment of .50 USD applied.", ".50 USD")]
    [InlineData("Adjustment of TRY .50 applied.", "TRY .50")]
    [InlineData("Invoice for USD .50 balance.", "USD .50")]
    [InlineData("Paid USD.1,000 today.", "USD.1,000")]
    [InlineData("Paid EUR.2,500.00 today.", "EUR.2,500.00")]
    [InlineData("Paid USD 1,,000 today.", "USD 1,,000")]
    [InlineData("Paid 1,,000 USD today.", "1,,000 USD")]
    [InlineData("Paid TRY.3,000 today.", "TRY.3,000")]
    [InlineData("Paid RUB,3,000.50 today.", "RUB,3,000.50")]
    [InlineData("Paid CHF 1,,000 today.", "CHF 1,,000")]
    [InlineData("Paid 1,,000 CHF today.", "1,,000 CHF")]
    [InlineData("Paid .3,000 CHF today.", ".3,000 CHF")]
    [InlineData("Paid PLN 3,000 today.", "PLN 3,000")]
    [InlineData("Paid DKK 5,000.50 today.", "DKK 5,000.50")]
    [InlineData("Paid 500 DKK today.", "500 DKK")]
    [InlineData("Paid CHF 1.5M today.", "CHF 1.5M")]
    [InlineData("Paid 3,000 TRY today.", "3,000 TRY")]
    [InlineData("Paid 3,000 CHF I think.", "3,000 CHF")]
    [InlineData("Paid CHF 3,000 I think.", "CHF 3,000")]
    [InlineData("He paid 100 Euros for it.", "100 Euros")]
    [InlineData("Prize of 5,000 Dollars awarded.", "5,000 Dollars")]
    [InlineData("It cost 300 Rupees.", "300 Rupees")]
    [InlineData("Paid 20 Pounds Sterling.", "20 Pounds Sterling")]
    [InlineData("Left 50 Cents today.", "50 Cents")]
    [InlineData("Left 50 cents today.", "50 cents")]
    [InlineData("Paid $100 dollars today.", "$100 dollars")]
    [InlineData("Paid .50 dollars today.", ".50 dollars")]
    [InlineData("Paid 100 DOLLARS TODAY.", "100 DOLLARS")]
    [InlineData("PAID 235,000 SWEDISH CROWNS.", "235,000 SWEDISH CROWNS")]
    [InlineData("He owed 20 British Pounds.", "20 British Pounds")]
    [InlineData("Paid 10,000 Deutsche marks.", "10,000 Deutsche marks")]
    [InlineData("the drug cost is $.50.", "$.50")]
    [InlineData("the cost is €1,450.00.", "€1,450.00")]
    [InlineData("the cost is 1.450,00 €.", "1.450,00 €")]
    [InlineData("the fee is £250.00.", "£250.00")]
    [InlineData("the price is ¥5,000.", "¥5,000")]
    [InlineData("fee is 250 GBP.", "250 GBP")]
    [InlineData("paid EUR 500.00.", "EUR 500.00")]
    [InlineData("Total due is 250.00\nUSD upon receipt.", "250.00\nUSD")]
    [InlineData("Payment received: 500 eur on file.", "500 eur")]
    [InlineData("Itemized as \"$3,450.75 USD\" in bill.", "$3,450.75 USD")]
    public void AnAmountIsDetectedWhole(string input, string expected)
    {
        Assert.Equal(new[] { expected }, Find(input));
    }

    [Theory]
    [InlineData("paid €1,234.56 today", "€1,234.56")]
    [InlineData("paid £50 today", "£50")]
    [InlineData("paid ¥5,000 today", "¥5,000")]
    [InlineData("paid ₹1,00,000 today", "₹1,00,000")]
    [InlineData("paid 1.234,56 € today", "1.234,56 €")]
    [InlineData("paid 1.234,56\u00A0€ today", "1.234,56\u00A0€")]
    [InlineData("paid $.99 today", "$.99")]
    [InlineData("paid $1.5M today", "$1.5M")]
    [InlineData("paid $2B today", "$2B")]
    [InlineData("paid $1,234.56 today", "$1,234.56")]
    [InlineData("paid 100 USD today", "100 USD")]
    [InlineData("paid ($1,234.56) today", "$1,234.56")]
    [InlineData("Awarded 3,000 SEK.", "3,000 SEK")]
    [InlineData("On March 5 dollars were paid.", "5 dollars")]
    [InlineData("paid 500USD today", "500USD")]
    [InlineData("paid 3,000CHF today", "3,000CHF")]
    [InlineData("paid $500USD today", "$500USD")]
    [InlineData("paid $1,,000 dollars today", "$1,,000 dollars")]
    public void SymbolsAndNumberFormatsAreDetectedWhole(string input, string expected)
    {
        Assert.Equal(new[] { expected }, Find(input));
    }

    [Theory]
    [InlineData("paid $5 million today", "$5 million")]
    [InlineData("paid €1.5 billion today", "€1.5 billion")]
    [InlineData("paid $5 million USD today", "$5 million USD")]
    [InlineData("5 million euros awarded.", "5 million euros")]
    [InlineData("2.5 million Swedish crowns.", "2.5 million Swedish crowns")]
    [InlineData("3 billion dollars.", "3 billion dollars")]
    [InlineData("paid USD 5 million today", "USD 5 million")]
    [InlineData("paid CHF 5 million today", "CHF 5 million")]
    [InlineData("paid 5 million CHF today", "5 million CHF")]
    [InlineData("paid 5 million € today", "5 million €")]
    public void AScaleWordIsPartOfTheAmount(string input, string expected)
    {
        Assert.Equal(new[] { expected }, Find(input));
    }

    [Theory]
    [InlineData("CHF")]
    [InlineData("SEK")]
    [InlineData("NOK")]
    [InlineData("DKK")]
    [InlineData("PLN")]
    [InlineData("CZK")]
    [InlineData("HUF")]
    [InlineData("RUB")]
    [InlineData("TRY")]
    [InlineData("RON")]
    public void MoreIsoCodesAreDetectedBeforeAndAfterTheAmount(string code)
    {
        Assert.Equal(new[] { code + " 3,000" }, Find("Awarded " + code + " 3,000."));
        Assert.Equal(new[] { "3,000 " + code }, Find("Awarded 3,000 " + code + "."));
    }

    [Theory]
    [InlineData("In 2026 patient in room 500 took 2 tablets.")]
    [InlineData("Patient weighs 180 pounds.")]
    [InlineData("Dentist placed 2 crowns on the molars.")]
    [InlineData("PATIENT TO TRY 2 TABLETS DAILY.")]
    [InlineData("PATIENT TO TRY 2.5 MG DAILY.")]
    [InlineData("PATIENT TO TRY 2.55MG DAILY.")]
    [InlineData("PATIENT TO TRY 2.5 G DAILY.")]
    [InlineData("PATIENT TO TRY 1.5 L FLUIDS DAILY.")]
    [InlineData("APPLY AND RUB 0.5 ML TWICE DAILY.")]
    [InlineData("235,000 Swedish citizens voted in 2024.")]
    [InlineData("The student scored 80 marks on the test.")]
    [InlineData("Please try 2 tablets and rub 5 ml onto the skin.")]
    [InlineData("Please try 3,000 steps daily.")]
    [InlineData("PATIENT TO TRY 2ND DOSE.")]
    [InlineData("History of CHF 3 years ago.")]
    [InlineData("2 CHF admissions this year.")]
    [InlineData("Dyspnea 2/2 CHF exacerbation.")]
    [InlineData("Age 72\nCHF stable.")]
    [InlineData("Failed 2 chf clinics.")]
    [InlineData("TAKE 2 TRY AGAIN TOMORROW.")]
    [InlineData("APPLY 2 RUB GENTLY.")]
    [InlineData("SEEN 3 RON SMITH MD.")]
    [InlineData("TRY 2,000 STEPS DAILY.")]
    [InlineData("TRY 2,000 A DAY.")]
    [InlineData("RUB 2.50 X 3 DAILY.")]
    [InlineData("TRY 1.5 HOURS OF REST.")]
    [InlineData("TRY 2.5 CM INCISION.")]
    [InlineData("RUB 0.5 TSP TWICE DAILY.")]
    [InlineData("History of CHF 2.5 years.")]
    [InlineData("History of CHF 2.5 and COPD.")]
    [InlineData("Known CHF 1.5 times baseline.")]
    [InlineData("TRY 1.5 more times.")]
    [InlineData("Grade 2.5 CHF noted.")]
    [InlineData("BNP 1,200 CHF exacerbation.")]
    [InlineData("BNP 1,200 CHF EXACERBATION.")]
    [InlineData("Patient to TRY 2,000 steps daily.")]
    [InlineData("PLN 2 weeks follow up.")]
    [InlineData("Plan: pln 2 tabs daily.")]
    [InlineData("CNY 2026 sale.")]
    [InlineData("DKK 1 expression elevated.")]
    [InlineData("Weighs 200 US pounds.")]
    [InlineData("2 polish crowns placed.")]
    [InlineData("Listen to 50 Cent today.")]
    [InlineData("Saw 3 Rand family members.")]
    [InlineData("Paid 500 sek today.")]
    [InlineData("Paid sek 500 today.")]
    [InlineData("Paid 3,000 nzd today.")]
    [InlineData("Paid hkd 3,000 today.")]
    [InlineData("version 1.234,56 shipped")]
    [InlineData("5 million people were there.")]
    [InlineData("id 7f3e500cad-1b2c")]
    [InlineData("ref a1b2-9cad-44")]
    [InlineData("part x500USD")]
    [InlineData("TAKE 2 TRY AGAIN")]
    [InlineData("In year 2026 patient was in room 500.")]
    [InlineData("Model CAD100 or USD500 without space.")]
    public void TextThatIsNotAnAmountIsNotDetected(string input)
    {
        Assert.Empty(Find(input));
    }

    [Fact]
    public void AScaleLetterCountsOnlyWhenItEndsTheWord()
    {
        Assert.Equal(new[] { "$1.5" }, Find("speed $1.5Mbps"));
    }

    [Fact]
    public void AmountsNextToEachOtherAreSeparateSpans()
    {
        Assert.Equal(new[] { "€50", "£100", "$150" }, Find("€50 £100 $150"));
        Assert.Equal(new[] { "235,000 Swedish crowns", "5,000 euros" },
            Find("He paid 235,000 Swedish crowns and 5,000 euros."));
    }

    [Theory]
    [InlineData("DOB 1/2/20 CHF stable.", "DOB {{{REDACTED-date}}} CHF stable.")]
    [InlineData("DOB 1/2/20 TRY again.", "DOB {{{REDACTED-date}}} TRY again.")]
    [InlineData("Call 555-0187 CHF stable.", "Call {{{REDACTED-phone-number}}} CHF stable.")]
    public void AnAmbiguousCodeDoesNotTakePartOfADateOrPhoneNumber(string input, string expected)
    {
        var policy = PolicySerializer.DeserializeFromJson(
            """{"identifiers":{"date":{},"phoneNumber":{},"currency":{}}}""");

        Assert.Equal(expected, new FilterService().Filter(policy, "ctx", 0, input).FilteredText);
    }

    // Each of these took time that grew with the square of the length in Java (philterd/phileas#571).
    [Theory]
    [InlineData("1.11,")]
    [InlineData("1,1")]
    [InlineData("1,111.")]
    [InlineData("1")]
    [InlineData("1 ")]
    public void ALongRunOfNumbersDoesNotTimeOut(string unit)
    {
        var result = Filter("Amounts: " + string.Concat(Enumerable.Repeat(unit, 50_000 / unit.Length)) + " end");

        Assert.Empty(result.RegexTimeouts);
    }
}
