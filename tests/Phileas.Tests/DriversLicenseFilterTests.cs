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

public class DriversLicenseFilterTests
{
    private static DriversLicenseFilter CreateFilter()
    {
        var config = new FilterConfiguration.Builder()
            .WithStrategies(new List<AbstractFilterStrategy> { new DriversLicenseFilterStrategy() })
            .WithIgnored(new HashSet<string>())
            .WithIgnoredPatterns(new List<IgnoredPattern>())
            .Build();
        return new DriversLicenseFilter(config);
    }

    private static PhileasPolicy CreatePolicy()
    {
        return new PhileasPolicy
        {
            Name = "test",
            Identifiers = new Identifiers { DriversLicense = new DriversLicense() }
        };
    }

    [Theory]
    [InlineData("DL: A1234567")] // Letter + 7 digits
    [InlineData("License: B9876543")]
    public void Filter_DetectsLetterSevenDigitLicense(string input)
    {
        var filter = CreateFilter();
        var policy = CreatePolicy();
        var result = filter.Filter(policy, "test", 0, input);
        Assert.NotEmpty(result.Spans);
        Assert.Equal(FilterType.DriversLicenseNumber, result.Spans[0].FilterType);
    }

    [Theory]
    [InlineData("DL: AB123456")] // 2 letters + 6 digits
    [InlineData("License: XY654321")]
    public void Filter_DetectsTwoLetterSixDigitLicense(string input)
    {
        var filter = CreateFilter();
        var policy = CreatePolicy();
        var result = filter.Filter(policy, "test", 0, input);
        Assert.NotEmpty(result.Spans);
        Assert.Equal(FilterType.DriversLicenseNumber, result.Spans[0].FilterType);
    }

    [Theory]
    [InlineData("DL: A123456789012")] // 1 letter + 12 digits (Florida/Maryland/Michigan-style, 13-char)
    [InlineData("License S987654321098")]
    public void Filter_DetectsLetterTwelveDigitLicense(string input)
    {
        var filter = CreateFilter();
        var policy = CreatePolicy();
        var result = filter.Filter(policy, "test", 0, input);
        Assert.NotEmpty(result.Spans);
        Assert.Equal(FilterType.DriversLicenseNumber, result.Spans[0].FilterType);
    }

    [Theory]
    [InlineData("the number is 123456789.")]
    [InlineData("Address: 1234 Oak Street, Austin, TX 78701.")]
    [InlineData("The visit lasted 45 minutes and cost 2500 dollars.")]
    [InlineData("Account 12345678 was closed.")]
    [InlineData("Call 1234567890 for details.")]
    [InlineData("The reference is 12-3456789.")]
    [InlineData("Order 1234-56-7890 shipped.")]
    [InlineData("Hemoglobin 1350 mg per dL today.")]
    [InlineData("Volume 2500 dl recorded.")]
    public void Filter_NumbersWithoutContextAreNotLicenses(string input)
    {
        var filter = CreateFilter();
        var policy = CreatePolicy();
        var result = filter.Filter(policy, "test", 0, input);
        Assert.Empty(result.Spans);
    }

    [Theory]
    [InlineData("Driver's license 12345678 on file.", "12345678")]
    [InlineData("drivers license number: 12345678", "12345678")]
    [InlineData("DL# 12345678", "12345678")]
    [InlineData("DLN: 12345678", "12345678")]
    [InlineData("DLN 12345678", "12345678")]
    [InlineData("D.L. 12345678 issued in Texas.", "12345678")]
    [InlineData("Licence no. 12345678.", "12345678")]
    [InlineData("12345678 is the license on file.", "12345678")]
    [InlineData("the license number is 123456789.", "123456789")]
    [InlineData("License D1234567 on file.", "D1234567")]
    [InlineData("Here is D1234567 for you.", "D1234567")]
    public void Filter_NumbersWithContextAreLicenses(string input, string expected)
    {
        var result = CreateFilter().Filter(CreatePolicy(), "test", 0, input);

        var span = Assert.Single(result.Spans);
        Assert.Equal(expected, span.Text);
        Assert.Equal(expected, input.Substring(span.CharacterStart, span.CharacterEnd - span.CharacterStart));
        Assert.Equal(FilterType.DriversLicenseNumber, span.FilterType);
    }

    // The window's words keep the punctuation around them; any of it, not only some, is ignored.
    [Theory]
    [InlineData("Her license, 12345678, expired.")]
    [InlineData("(DL 12345678) on file.")]
    [InlineData("Her driver\u2019s 12345678 expired.")]
    [InlineData("Lic.: 12345678")]
    [InlineData("\"License\" 12345678")]
    [InlineData("license; 12345678")]
    public void Filter_PunctuationAroundAContextualTermIsIgnored(string input)
    {
        var span = Assert.Single(CreateFilter().Filter(CreatePolicy(), "test", 0, input).Spans);
        Assert.Equal("12345678", span.Text);
    }

    // Matching does not depend on the culture: in Turkish, "LICENSE".ToLower() is "l\u0131cense", with a dotless i.
    [Theory]
    [InlineData("tr-TR")]
    [InlineData("az-Latn-AZ")]
    [InlineData("en-US")]
    public void Filter_ContextualTermsMatchInAnyCulture(string culture)
    {
        var original = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo(culture);
        try
        {
            var span = Assert.Single(CreateFilter().Filter(CreatePolicy(), "test", 0, "LICENSE 12345678").Spans);
            Assert.Equal("12345678", span.Text);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = original;
        }
    }

    // DL and DLN count only in capitals, with or without punctuation, so the deciliter unit does not.
    [Theory]
    [InlineData("Hemoglobin 1350 mg per dL. today")]
    [InlineData("Volume 2500 (dl) recorded.")]
    [InlineData("dln 12345678")]
    public void Filter_LowercaseDlIsNotAContextualTerm(string input)
    {
        Assert.Empty(CreateFilter().Filter(CreatePolicy(), "test", 0, input).Spans);
    }

    [Theory]
    [InlineData("The license was renewed and then on a later visit the patient paid 2500 dollars.")]
    public void Filter_ContextOutsideTheWindowIsNotEnough(string input)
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
    public void FilterService_RedactsDriversLicense()
    {
        var policy = new PhileasPolicy
        {
            Name = "test",
            Identifiers = new Identifiers { DriversLicense = new DriversLicense() }
        };
        var result = new FilterService().Filter(policy, "test", 0, "DL Number: A1234567");
        Assert.Contains("REDACTED", result.FilteredText);
        Assert.DoesNotContain("A1234567", result.FilteredText);
    }
}