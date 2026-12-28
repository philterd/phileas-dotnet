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

using Phileas.Filters.Strategies.Rules;
using Phileas.Policy;
using Phileas.Services;
using Xunit;

namespace Phileas.Tests;

/// <summary>
///     <c>LAST_4</c> keeps the last four letters or digits of a value; separators are not
///     counted. Every value below is invented or a published example. See
///     philterd/phileas-dotnet#308.
/// </summary>
public class Last4StrategyTests
{
    private static string Filtered(string identifiers, string input)
    {
        var policy = PolicySerializer.DeserializeFromJson("{\"identifiers\":{" + identifiers + "}}");
        return new FilterService().Filter(policy, "ctx", 0, input).FilteredText;
    }

    private static string Last4(string identifier, string strategiesKey, string input)
    {
        return Filtered(
            "\"" + identifier + "\":{\"" + strategiesKey + "\":[{\"strategy\":\"LAST_4\"}]}", input);
    }

    [Theory]
    [InlineData("IBAN GB82 WEST 1234 5698 7654 32", "IBAN 5432")]
    [InlineData("IBAN DE89 3704 0044 0532 0130 00", "IBAN 3000")]
    // The same values with no separators give the same last four.
    [InlineData("IBAN GB82WEST12345698765432", "IBAN 5432")]
    [InlineData("IBAN DE89370400440532013000", "IBAN 3000")]
    public void Last4_DoesNotCountSeparators(string input, string expected)
    {
        Assert.Equal(expected, Last4("ibanCode", "ibanCodeFilterStrategies", input));
    }

    [Theory]
    // Existing results are unchanged: the last group of each of these already has four digits.
    [InlineData("ssn", "ssnFilterStrategies", "SSN 078-05-1120", "SSN 1120")]
    [InlineData("ein", "einFilterStrategies", "EIN 82-1234567", "EIN 4567")]
    [InlineData("itin", "itinFilterStrategies", "ITIN 912-70-1234", "ITIN 1234")]
    [InlineData("creditCard", "creditCardFilterStrategies", "Card 4111-1111-1111-1111", "Card 1111")]
    [InlineData("creditCard", "creditCardFilterStrategies", "Card 4111 1111 1111 1111", "Card 1111")]
    public void Last4_ExistingResultsAreUnchanged(string identifier, string strategiesKey, string input,
        string expected)
    {
        Assert.Equal(expected, Last4(identifier, strategiesKey, input));
    }

    [Theory]
    [InlineData("AB12")] // four letters or digits: keeping the last four would keep all of it
    [InlineData("A-1")] // fewer than four
    public void Last4_AValueWithFourOrFewerLettersOrDigitsIsRedactedWhole(string term)
    {
        var filtered = Filtered(
            "\"dictionaries\":[{\"terms\":[\"" + term
            + "\"],\"customFilterStrategies\":[{\"strategy\":\"LAST_4\"}]}]",
            "Code " + term + " here");

        Assert.DoesNotContain(term, filtered);
        Assert.Contains("REDACTED", filtered);
    }

    [Theory]
    [InlineData("Mu\u00F1oz", "u\u00F1oz")] // one character for the n and its tilde
    [InlineData("Mun\u0303oz", "un\u0303oz")] // the tilde as a combining mark
    [InlineData("n\u0303-\u0303abc", "{{{REDACTED-id}}}")] // four letters; marks are not counted
    [InlineData("\U0001D7CF\U0001D7CF\U0001D7CF\U0001D7CF\U0001D7CF",
        "\U0001D7CF\U0001D7CF\U0001D7CF\U0001D7CF")] // digits of two chars each
    [InlineData("x1234", "{{{REDACTED-id}}}")] // letters are not counted when there are digits
    [InlineData("Acct: 12-34", "{{{REDACTED-id}}}")]
    public void Last4_CountsWholeLettersAndDigits(string token, string expected)
    {
        var strategy = new IdentifierFilterStrategy { Strategy = "LAST_4" };

        Assert.Equal(expected, strategy.GetReplacement("ctx", token, [], 0.9, null, null, null, null).Value);
    }

    // #319: a word matched with the value does not count toward its four digits.
    [Theory]
    [InlineData("age", "Seen at age 39 today", "Seen at {{{REDACTED-age}}} today")]
    [InlineData("age", "Seen at ages 39-41 today", "Seen at {{{REDACTED-age}}} today")]
    [InlineData("phoneNumberExtension", "dial x1234 now", "dial {{{REDACTED-phone-number-extension}}} now")]
    [InlineData("phoneNumberExtension", "dial ext. 1234 now", "dial {{{REDACTED-phone-number-extension}}} now")]
    [InlineData("phoneNumberExtension", "dial extension 1234 now", "dial {{{REDACTED-phone-number-extension}}} now")]
    [InlineData("phoneNumberExtension", "dial x12345 now", "dial 2345 now")]
    [InlineData("currency", "paid $1,234.56 today", "paid 3456 today")]
    [InlineData("emailAddress", "to jane.doe@example.com today", "to ecom today")]
    [InlineData("emailAddress", "to jane12@example.com today", "to {{{REDACTED-email-address}}} today")]
    public void Last4_AWordMatchedWithTheValueIsNotCounted(string identifier, string input, string expected)
    {
        Assert.Equal(expected, Last4(identifier, identifier + "FilterStrategies", input));
    }

    [Theory]
    [InlineData("ABCDEF12", true)]
    [InlineData("AB-12-C-3", true)]
    [InlineData("abcd", true)]
    [InlineData("--", true)]
    [InlineData("AB-123-C-45", false, "3C45")]
    [InlineData("12345", false, "2345")]
    [InlineData("abcde", false, "bcde")]
    public void Last4_AValueThatCouldBeLeftReadableIsRedactedInTheRedactionFormat(string token, bool redacted,
        string expected = "[id]")
    {
        var strategy = new IdentifierFilterStrategy { Strategy = "LAST_4", RedactionFormat = "[%t]" };

        var value = strategy.GetReplacement("ctx", token, [], 0.9, null, null, null, null).Value;

        Assert.Equal(redacted ? "[id]" : expected, value);
    }

    // Java's ZIP code, date, and PhEye filters do not accept LAST_4, and redact.
    [Theory]
    [InlineData("zipCode", "zip 90210 ok", "zip [zip-code] ok")]
    [InlineData("zipCode", "zip 90210-1234 ok", "zip [zip-code] ok")]
    [InlineData("date", "on 05/12/2024 ok", "on [date] ok")]
    [InlineData("date", "on March 5, 2024 ok", "on [date] ok")]
    [InlineData("date", "on 2024-05-12 ok", "on [date] ok")]
    public void Last4_AZipCodeOrDateIsRedacted(string identifier, string input, string expected)
    {
        foreach (var name in new[] { "LAST_4", "last_4" })
            Assert.Equal(expected, Filtered("\"" + identifier + "\":{\"" + identifier + "FilterStrategies\":[{"
                                            + "\"strategy\":\"" + name + "\",\"redactionFormat\":\"[%t]\"}]}", input));
    }

    [Fact]
    public void Last4_AsAFallbackRedactsAZipCodeOrDate()
    {
        var zipCode = new ZipCodeFilterStrategy { Strategy = "MAP_REPLACE", FallbackStrategy = "LAST_4" };
        var date = new DateFilterStrategy { Strategy = "MAP_REPLACE", FallbackStrategy = "LAST_4" };

        Assert.Equal("{{{REDACTED-zip-code}}}",
            zipCode.GetReplacement("ctx", "90210", [], 0.9, null, null, null, null).Value);
        Assert.Equal("{{{REDACTED-date}}}",
            date.GetReplacement("ctx", "05/12/2024", [], 0.9, null, null, null, null).Value);
    }

    [Theory]
    [InlineData("LAST_4", "Smith")]
    [InlineData("last_4", "John Smith")]
    [InlineData("MAP_REPLACE", "John Smith")] // LAST_4 as the fallback
    public void Last4_APhEyeValueIsRedacted(string strategy, string token)
    {
        PhEyeFilterStrategy With(string name) => new() { Strategy = name, FallbackStrategy = "LAST_4" };

        Assert.Equal(With("REDACT").GetReplacement("ctx", token, [], 0.9, "PERSON", null, null, null).Value,
            With(strategy).GetReplacement("ctx", token, [], 0.9, "PERSON", null, null, null).Value);
    }
}
