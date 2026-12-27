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
    [InlineData("n\u0303-\u0303abc", "{{{REDACTED-identifier}}}")] // four letters; marks are not counted
    [InlineData("\U0001D7CF\U0001D7CF\U0001D7CF\U0001D7CF\U0001D7CF",
        "\U0001D7CF\U0001D7CF\U0001D7CF\U0001D7CF")] // digits of two chars each
    [InlineData("x1234", "1234")] // a label matched as part of the value is counted
    [InlineData("Acct: 12-34", "1234")]
    public void Last4_CountsWholeLettersAndDigits(string token, string expected)
    {
        var strategy = new IdentifierFilterStrategy { Strategy = "LAST_4" };

        Assert.Equal(expected, strategy.GetReplacement("ctx", token, [], 0.9, null, null, null, null).Value);
    }
}
