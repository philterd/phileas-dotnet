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

using System.Text.Json;
using Phileas.Policy;
using Phileas.Policy.Filters;
using Phileas.Services;
using Xunit;

namespace Phileas.Tests.Dictionary;

// Sensitivity auto allows more edits for longer words, as in Phileas for Java. See #169.
public class AutoSensitivityTests
{
    // Each span as "start-end text confidence".
    private static List<string> Filter(string text, object identifiers) =>
        new FilterService().Filter(
                PolicySerializer.DeserializeFromJson(JsonSerializer.Serialize(new { identifiers })), "context", 0, text)
            .Spans.OrderBy(span => span.CharacterStart)
            .Select(span => FormattableString.Invariant($"{span.CharacterStart}-{span.CharacterEnd} {span.Text} {span.Confidence}"))
            .ToList();

    private static List<string> FilterWithTerm(string text, string term, bool capitalized = false) => Filter(text, new
    {
        dictionaries = new[] { new { terms = new[] { term }, fuzzy = true, sensitivity = "auto", capitalized } }
    });

    [Theory]
    [InlineData("Quorl", "Quor", null)] // 4 characters: no edits
    [InlineData("Quor", "Quor", "4-8 Quor 1")]
    [InlineData("Quorl", "Quorx", "4-9 Quorx 0.7")] // 5: one
    [InlineData("Quorl", "Quoxx", null)]
    [InlineData("Vexlingha", "Vexlingh", "4-12 Vexlingh 0.7")] // 8: one
    [InlineData("Vexlingha", "Vexlangh", null)]
    [InlineData("Vexlingha", "Vexlanghe", "4-13 Vexlanghe 0.5")] // 9: two
    [InlineData("Vexlingha", "Vexlengxe", null)]
    public void TheEditsAllowedDependOnTheLengthOfTheWord(string term, string word, string? expected)
    {
        Assert.Equal(expected == null ? [] : [expected], FilterWithTerm($"saw {word} today", term));
    }

    [Theory]
    [InlineData("surname", "Smiht", "4-9 Smiht 0.7")]
    [InlineData("city", "Springfeld", "4-14 Springfeld 0.7")]
    [InlineData("state", "Oregn", "4-9 Oregn 0.7")]
    [InlineData("hospital", "Mayo Clinc", "4-14 Mayo Clinc 0.7")]
    [InlineData("hospital", "Mayo\nClinc", "4-14 Mayo\nClinc 0.7")]
    public void TheBundledListsUseAutoByDefault(string filter, string word, string expected)
    {
        foreach (var options in new object[] { new { fuzzy = true }, new { fuzzy = true, sensitivity = "auto" } })
            Assert.Equal([expected], Filter($"saw {word}, today", new Dictionary<string, object> { [filter] = options }));
    }

    [Fact]
    public void ANearMatchMustBeginWithACapitalLetter()
    {
        Assert.Equal(["11-18 Quorlen 0.7", "19-26 quorlan 1"], FilterWithTerm("quorlen or Quorlen quorlan", "Quorlan"));
        Assert.Equal(["11-18 Quorlen 0.7"], FilterWithTerm("quorlen or Quorlen quorlan", "Quorlan", capitalized: true));
    }

    [Fact]
    public void PunctuationAroundAWordIsNotComparedOrReported()
    {
        Assert.Equal(["5-12 Quorlen 0.7"], FilterWithTerm("saw (Quorlen), today", "Quorlan"));

        // The exact scan needs a word character at the end of a term, so this is found as a match with no edits.
        Assert.Equal(["4-16 Quorlan (UK) 0.9"], FilterWithTerm("saw Quorlan (UK) today", "Quorlan (UK)"));
    }

    [Fact]
    public void AnExactOccurrenceIsReportedOnceAlongsideANearMatch()
    {
        Assert.Equal(["0-7 Quorlan 1", "9-16 Quorlen 0.7"], FilterWithTerm("Quorlan, Quorlen", "Quorlan"));
    }

    [Theory]
    [InlineData("city")]
    [InlineData("county")]
    [InlineData("firstName")]
    public void OrdinaryWordsAreNotReportedUnlessTheyAreInTheList(string filter)
    {
        const string text = "She went to the store and then she left for home.";

        Assert.Equal(Filter(text, new Dictionary<string, object> { [filter] = new { } }),
            Filter(text, new Dictionary<string, object> { [filter] = new { fuzzy = true } }));
    }

    [Theory]
    [InlineData("city", "Please call.")]
    [InlineData("city", "PLEASE CALL.")]
    [InlineData("firstName", "Sincerely, the clinic")]
    [InlineData("county", "State law applies.")]
    [InlineData("county", "The State's law applies.")]
    [InlineData("county", "The State\u2019s law applies.")]
    [InlineData("state", "Texts were sent.")]
    public void ACommonWordIsNotAMisspellingOfABundledEntry(string filter, string text)
    {
        // The words an exact lookup finds, such as the city "Call", are still found.
        Assert.Equal(Filter(text, new Dictionary<string, object> { [filter] = new { } }),
            Filter(text, new Dictionary<string, object> { [filter] = new { fuzzy = true } }));
    }

    [Fact]
    public void ACommonWordIsStillComparedWithAPolicysTermsAndAtMedium()
    {
        const string text = "Please wait";

        // Built in code: the schema in Philterd.PhiSql 1.7.0 does not define terms here yet (#348).
        var policy = new Phileas.Policy.Policy
        {
            Identifiers = new Identifiers { City = new City { Fuzzy = true, Terms = ["Pease"] } }
        };
        Assert.Equal("Please", Assert.Single(new FilterService().Filter(policy, "context", 0, text).Spans).Text);

        Assert.Equal(["0-6 Please 0.7"], FilterWithTerm(text, "Pease"));
        Assert.Contains("0-6 Please 0.7", Filter(text, new { city = new { fuzzy = true, sensitivity = "medium" } }));
    }

    [Fact]
    public void TheDefaults()
    {
        Assert.All(new[]
        {
            new City().Sensitivity, new County().Sensitivity, new State().Sensitivity, new Hospital().Sensitivity,
            new FirstName().Sensitivity, new Surname().Sensitivity
        }, sensitivity => Assert.Equal("auto", sensitivity));
        Assert.Equal("off", new CustomDictionary().Sensitivity);
    }
}
