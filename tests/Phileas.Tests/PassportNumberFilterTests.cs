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

using Phileas.Filters;
using Phileas.Filters.Rules.Regex.RegexFilters;
using Phileas.Filters.Strategies.Rules;
using Phileas.Model;
using Phileas.Policy;
using Phileas.Policy.Filters;
using Phileas.Services;
using Xunit;
using PhileasPolicy = Phileas.Policy.Policy;

namespace Phileas.Tests;

public class PassportNumberFilterTests
{
    private static PassportNumberFilter CreateFilter()
    {
        var config = new FilterConfiguration.Builder()
            .WithStrategies(new List<AbstractFilterStrategy> { new PassportNumberFilterStrategy() })
            .WithIgnored(new HashSet<string>())
            .WithIgnoredPatterns(new List<IgnoredPattern>())
            .Build();
        return new PassportNumberFilter(config);
    }

    private static PhileasPolicy CreatePolicy()
    {
        return new PhileasPolicy
        {
            Name = "test",
            Identifiers = new Identifiers { PassportNumber = new PassportNumber() }
        };
    }

    [Theory]
    [InlineData("Passport: A12345678")] // 1 letter + 8 digits
    [InlineData("Passport No: AB123456")] // 2 letters + 6 digits
    [InlineData("US passport 123456789 on file")] // all-numeric 9-digit US passport book number
    public void Filter_DetectsPassportNumber(string input)
    {
        var filter = CreateFilter();
        var policy = CreatePolicy();
        var result = filter.Filter(policy, "test", 0, input);
        Assert.NotEmpty(result.Spans);
        Assert.Equal(FilterType.PassportNumber, result.Spans[0].FilterType);
    }

    [Fact]
    public void FilterService_BareNineDigits_PreferPassportOverDriversLicense()
    {
        // The bare 9-digit US passport number was already redacted (coincidentally as a driver's license
        // at 0.50); it is now correctly attributed to the passport filter (0.55) when both are enabled.
        var policy = new PhileasPolicy
        {
            Name = "test",
            Identifiers = new Identifiers
            {
                PassportNumber = new PassportNumber(),
                DriversLicense = new DriversLicense()
            }
        };
        var result = new FilterService().Filter(policy, "test", 0, "Number 123456789 on file.");
        Assert.Single(result.Spans);
        Assert.Equal(FilterType.PassportNumber, result.Spans[0].FilterType);
    }

    [Theory]
    [InlineData("No passport here.")]
    [InlineData("Name: John Smith")]
    [InlineData("Travel doc: B98765432")] // no passport cue word (#223)
    public void Filter_DoesNotDetectNonPassportNumber(string input)
    {
        var filter = CreateFilter();
        var policy = CreatePolicy();
        var result = filter.Filter(policy, "test", 0, input);
        Assert.Empty(result.Spans);
    }

    [Fact]
    public void Filter_EmptyInput_ReturnsNoSpans()
    {
        var filter = CreateFilter();
        var policy = CreatePolicy();
        var result = filter.Filter(policy, "test", 0, string.Empty);
        Assert.Empty(result.Spans);
    }

    [Fact]
    public void FilterService_RedactsPassportNumber()
    {
        var policy = new PhileasPolicy
        {
            Name = "test",
            Identifiers = new Identifiers { PassportNumber = new PassportNumber() }
        };
        var result = new FilterService().Filter(policy, "test", 0, "Passport: A12345678 expires next year.");
        Assert.Contains("REDACTED", result.FilteredText);
        Assert.DoesNotContain("A12345678", result.FilteredText);
    }

    private static IList<Span> Spans(string input, string settings = "") => new FilterService().Filter(
        PolicySerializer.DeserializeFromJson("{\"identifiers\":{\"passportNumber\":{" + settings + "}}}"),
        "test", 0, input).Spans;

    [Theory]
    [InlineData("A12345678", "US")]
    [InlineData("a12345678", "US")]
    [InlineData("C12345678", "US")]
    [InlineData("01A234567", "US")]
    [InlineData("17ABCD", "US")]
    [InlineData("30ABCD12", "US")]
    [InlineData("90abcd1234", "US")]
    [InlineData("123456789", "US")]
    [InlineData("AB123456", null)]
    [InlineData("J1234567", null)]
    [InlineData("J8369854", null)]
    [InlineData("C7F2K9X4T", null)]
    [InlineData("34AB56789", null)]
    [InlineData("PAB654321", null)]
    [InlineData("NW1234AB5", null)]
    [InlineData("P1234567A", null)]
    [InlineData("87654321", null)]
    [InlineData("A123456BC", null)]
    [InlineData("A123456789", null)]
    [InlineData("AB123456789", null)]
    public void ANumberAfterACueWordIsFound(string value, string? classification)
    {
        var span = Assert.Single(Spans($"passport number {value} issued"));

        Assert.Equal((value, classification), (span.Text, span.Classification));
    }

    [Theory]
    [InlineData("Order AB123456 shipped")]
    [InlineData("Ticket TK1234567 issued")]
    [InlineData("order C7F2K9X4T shipped")]
    [InlineData("ref NW1234AB5")]
    [InlineData("ref A12345678")]
    [InlineData("the order number is 01A234567.")]
    [InlineData("Reference 30ABCD12 shipped.")]
    [InlineData("AB123456 is on the passport")]
    [InlineData("passports-r-us AB123456")]
    [InlineData("passport one two three four five AB123456")]
    public void ANumberWithNoCueWordBeforeItIsNotFound(string input) => Assert.Empty(Spans(input));

    [Theory]
    [InlineData("{\"passport_number\": \"C7F2K9X4T\"}", "C7F2K9X4T")]
    [InlineData("passportNumber=NW1234AB5", "NW1234AB5")]
    [InlineData("{\"passport_number\": \"C12345678\"}", "C12345678")]
    [InlineData("passportNumber=C12345678", "C12345678")]
    [InlineData("passport-number: AB123456", "AB123456")]
    [InlineData("passport_no AB123456", "AB123456")]
    [InlineData("PassportNo:AB123456", "AB123456")]
    [InlineData("Passport No. 30ABCD12", "30ABCD12")]
    [InlineData("the passport number is 01A234567.", "01A234567")]
    [InlineData("Indian passport J8369854", "J8369854")]
    [InlineData("PASSPORTS (AB123456)", "AB123456")]
    public void EachFormOfTheCueWordCounts(string input, string expected) =>
        Assert.Equal(expected, Assert.Single(Spans(input)).Text);

    // A CSV field has no text around it to hold a cue word. Another country's number still needs one.
    [Theory]
    [InlineData("01A234567", 1)]
    [InlineData(" A12345678\n", 1)]
    [InlineData("123456789", 1)]
    [InlineData("AB123456", 0)]
    [InlineData("C7F2K9X4T", 0)]
    public void AUsNumberThatIsTheWholeInputIsFound(string input, int count) => Assert.Equal(count, Spans(input).Count);

    [Theory]
    [InlineData("passport office")]
    [InlineData("passport AB12345678901")]
    [InlineData("passport ABCDEFGH")]
    [InlineData("passport AB123")]
    [InlineData("passport 18ABCDEFGH12")]
    [InlineData("passport number c7f2k9x4t")]
    public void OtherTextAfterACueWordIsNotFound(string input) => Assert.Empty(Spans(input));

    // A country name near the number does not set the classification (#274).
    [Fact]
    public void ACountryNameDoesNotSetTheClassification() =>
        Assert.Null(Assert.Single(Spans("German passport C7F2K9X4T")).Classification);

    // The value reads as a date, but also as a US number with the prefix 20, so it is redacted, as in Java (#274).
    [Fact]
    public void ACompactDateAfterACueWordIsRedacted() =>
        Assert.Equal("US", Assert.Single(Spans("passport expires 20310415")).Classification);

    [Fact]
    public void TheWindowSizeLimitsTheCueWord()
    {
        Assert.Empty(Spans("passport held by AB123456", "\"windowSize\":2"));
        Assert.Single(Spans("passport held by AB123456", "\"windowSize\":3"));
    }

    // Each value of a long comma-separated list looked back through the whole list.
    [Fact]
    public void ALongListTakesLittleTime()
    {
        var input = "passport," + string.Concat(Enumerable.Repeat("A12345678,", 20_000));
        var watch = System.Diagnostics.Stopwatch.StartNew();

        Spans(input);

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15), watch.Elapsed.ToString());
    }
}
