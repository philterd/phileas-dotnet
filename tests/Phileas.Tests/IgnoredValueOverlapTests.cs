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

using Phileas.Model;
using Phileas.Policy;
using Phileas.Services;
using Xunit;

namespace Phileas.Tests;

// #324: a value on the policy's ignore list hid a value another filter found in it. Every value is invented.
public class IgnoredValueOverlapTests
{
    private const string Account = @"{""classification"":""account"",""pattern"":""ACCT \\d{3}-\\d{2}-\\d{4}""}";
    private const string Term = @"""ignored"":[{""terms"":[""ACCT 123-45-6789""]}]";
    private const string Pattern = @"""ignoredPatterns"":[{""pattern"":""ACCT \\d{3}-\\d{2}-\\d{4}""}]";
    private const string Intranet = @"""ignoredPatterns"":[{""pattern"":""https://intranet\\.example\\.com/.*""}]";
    private const string AccountText = "Account ACCT 123-45-6789 is closed.";

    private static TextFilterResult Filter(string identifiers, string lists, string input, string config = "") =>
        new FilterService().Filter(PolicySerializer.DeserializeFromJson(
            "{" + config + "\"identifiers\":{" + identifiers + "}" + (lists == "" ? "" : "," + lists) + "}"), "ctx", 0, input);

    [Theory]
    [InlineData(Term)]
    [InlineData(Pattern)]
    public void AValueInAnIgnoredValueIsReplaced(string lists)
    {
        var result = Filter($"\"ssn\":{{}},\"identifiers\":[{Account}]", lists, AccountText);

        Assert.Equal("Account ACCT {{{REDACTED-ssn}}} is closed.", result.FilteredText);
        Assert.Equal(FilterType.Ssn, Assert.Single(result.Spans).FilterType);
    }

    [Theory]
    [InlineData(@"""ignored"":[{""terms"":[""https://intranet.example.com/?ssn=123-45-6789""]}]")]
    [InlineData(Intranet)]
    public void AValueInAnIgnoredUrlIsReplaced(string lists) => Assert.Equal(
        "See https://intranet.example.com/?ssn={{{REDACTED-ssn}}} today",
        Filter("\"ssn\":{},\"url\":{}", lists, "See https://intranet.example.com/?ssn=123-45-6789 today").FilteredText);

    [Theory]
    [InlineData(Term)]
    [InlineData(Pattern)]
    public void AnIgnoredValueIsStillNotReplaced(string lists)
    {
        var result = Filter($"\"identifiers\":[{Account}]", lists, AccountText);

        Assert.Equal(AccountText, result.FilteredText);
        Assert.Empty(result.Spans);
    }

    // The amount found is "0187 USD". It was cut to "USD", the part outside the ignored phone number.
    [Fact]
    public void AValueThatPartlyOverlapsAnIgnoredValueIsReplacedWhole() => Assert.Equal(
        "Call 555-{{{REDACTED-currency}}} today.",
        Filter("\"phoneNumber\":{},\"currency\":{}", @"""ignored"":[{""terms"":[""555-0187""]}]",
            "Call 555-0187 USD today.").FilteredText);

    [Theory]
    [InlineData(@"""ignored"":[{""terms"":[""New York City""]}]")]
    [InlineData(@"""ignoredPatterns"":[{""pattern"":""New York City""}]")]
    public void AnIgnoredValueHidesAShorterValueOfItsOwnFilter(string lists) => Assert.Equal(
        "From New York City to {{{REDACTED-custom-dictionary}}}.",
        Filter(@"""dictionaries"":[{""classification"":""place"",""terms"":[""New York"",""New York City""]}]", lists,
            "From New York City to New York.").FilteredText);

    [Fact]
    public void TwoCustomIdentifiersAreTwoFilters() => Assert.Equal(
        "Account ACCT {{{REDACTED-id}}} is closed.",
        Filter($@"""identifiers"":[{Account},{{""pattern"":""\\d{{3}}-\\d{{2}}-\\d{{4}}""}}]", Term, AccountText).FilteredText);

    // The dictionary finds "New York" in the end of one piece and "New York City" in the next.
    [Fact]
    public void AnIgnoredValueHidesPartOfItFoundInAnotherPiece()
    {
        const string dictionary = @"""dictionaries"":[{""classification"":""place"",""terms"":[""New York"",""New York City""]}]";
        var text = string.Join(' ', Enumerable.Range(0, 12).Select(i => $"word{i} New York City"));
        const string split = @"""config"":{""splitting"":{""enabled"":true,""threshold"":40,""method"":""width"",""overlap"":25}},";

        // Without the ignore list something is found, so the text is being searched.
        Assert.NotEmpty(Filter(dictionary, "", text, split).Spans);
        Assert.Equal(text, Filter(dictionary, @"""ignored"":[{""terms"":[""New York City""]}]", text, split).FilteredText);
    }

    [Fact]
    public void AnIgnoredValueInALongerValueDoesNotStopItsReplacement() => Assert.Equal(
        "Account {{{REDACTED-id}}} is closed.",
        Filter($"\"ssn\":{{}},\"identifiers\":[{Account}]", @"""ignored"":[{""terms"":[""123-45-6789""]}]",
            AccountText).FilteredText);
}
