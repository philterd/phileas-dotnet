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

using System.Diagnostics;
using System.Text.Json;
using Phileas.Policy;
using Phileas.Services;
using Xunit;

namespace Phileas.Tests.Dictionary;

// #356: a term is found when punctuation joins it to other text with no space between.
public class JoinedTermTests
{
    private static readonly object[] Redact = [new { strategy = "STATIC_REPLACE", staticReplacement = "*" }];

    private static Phileas.Model.TextFilterResult Run(object identifiers, string text, bool validate = true) =>
        new FilterService().Filter(PolicySerializer.DeserializeFromJson(
            JsonSerializer.Serialize(new { identifiers }), validate), "context", 0, text);

    private static string Custom(string text, params string[] terms) =>
        Run(new { dictionaries = new[] { new { terms, customFilterStrategies = Redact } } }, text).FilteredText;

    private static string Bundled(string text) => Run(new
    {
        firstName = new { firstNameFilterStrategies = Redact },
        surname = new { surnameFilterStrategies = Redact },
        city = new { cityFilterStrategies = Redact },
        county = new { countyFilterStrategies = Redact },
        state = new { stateFilterStrategies = Redact },
        hospital = new { hospitalFilterStrategies = Redact }
    }, text).FilteredText;

    [Theory]
    [InlineData("Paziente:PIANA", "Paziente:*")]
    [InlineData("PIANA:x", "*:x")]
    [InlineData("PIANA/ROSSI", "*/ROSSI")]
    [InlineData("PIANA-ROSSI", "*-ROSSI")]
    [InlineData("PIANA,ROSSI", "*,ROSSI")]
    [InlineData("sig.PIANA", "sig.*")]
    [InlineData("dell'PIANA", "dell'*")]
    [InlineData("PIANA's and piana\u2019s", "*'s and *\u2019s")]
    [InlineData("Paziente:(\"PIANA\").", "Paziente:(\"*\").")]
    [InlineData("a/PIANA/PIANA/b", "a/*/*/b")]
    [InlineData("https://example.com/piana", "https://example.com/*")]
    public void ACustomTermIsFoundBesideAnyPunctuation(string text, string expected) =>
        Assert.Equal(expected, Custom(text, "Piana"));

    [Theory]
    [InlineData("Name:John Smith", "Name:*")]
    [InlineData("John Smith/Ann", "*/Ann")]
    [InlineData("Name:John \r\n Smith,Ann", "Name:*,Ann")]
    [InlineData("Name:xJohn Smith", "Name:xJohn Smith")]
    [InlineData("Name:John Smithson", "Name:John Smithson")]
    public void ATermOfSeveralWordsIsFound(string text, string expected) =>
        Assert.Equal(expected, Custom(text, "John Smith"));

    [Theory]
    [InlineData("O'Brien called", "* called")]
    [InlineData("Name:O'Brien", "Name:*")]
    [InlineData("Smith-Jones called", "* called")]
    [InlineData("Name:Smith-Jones", "Name:*")]
    [InlineData("at St. Mary's today", "at * today")]
    [InlineData("at:St. Mary's/x", "at:*/x")]
    [InlineData("at:Acme Inc., now", "at:*., now")] // config.postFilters leaves out the period
    public void ATermWithPunctuationMatchesWhole(string text, string expected) =>
        Assert.Equal(expected, Custom(text, "O'Brien", "Brien", "Smith-Jones", "Smith", "Jones", "Acme Inc.", "St. Mary's", "Mary"));

    [Theory]
    [InlineData("Tomlinson")]
    [InlineData("Name:Tomlinson")]
    [InlineData("a/xTom")]
    [InlineData("a/Tom_x")]
    [InlineData("a/x_Tom")]
    [InlineData("a/Tom1")]
    [InlineData("a/Tom\u0301")]
    [InlineData("Tom'd")]
    [InlineData("a/Tom\u2019ll")]
    [InlineData("a/Tom'sx")]
    public void ATermInsideALongerWordIsNotFound(string text) => Assert.Equal(text, Custom(text, "Tom"));

    [Fact]
    public void TheSpanCoversOnlyTheTerm()
    {
        var span = Assert.Single(Run(new { dictionaries = new[] { new { terms = new[] { "piana" } } } }, "Paziente:PIANA/x").Spans);
        Assert.Equal(("PIANA", 9, 14), (span.Text, span.CharacterStart, span.CharacterEnd));
    }

    [Theory]
    [InlineData("Name:John", "Name:*")]
    [InlineData("Surname:Jones", "Surname:*")]
    [InlineData("City:Boston", "City:*")]
    [InlineData("County:Cochise", "County:*")]
    [InlineData("State:Texas", "State:*")]
    [InlineData("Site:Cedars-Sinai Medical Center,x", "Site:*,x")]
    [InlineData("John/Jones", "*/*")]
    [InlineData("Jones,Boston;x", "*,*;x")]
    [InlineData("Name:\"John\"", "Name:\"*\"")]
    [InlineData("John,Smith,01/02/1980,john@example.com", "*,*,01/02/1980,john@example.com")]
    [InlineData("{\"name\":\"John\",\"city\":\"Boston\",\"url\":\"a/b.c\"}", "{\"name\":\"*\",\"city\":\"*\",\"url\":\"a/b.c\"}")]
    [InlineData("Name:John/M.Smith", "Name:*/M.Smith")]
    [InlineData("Dr.Smith/John", "Dr.Smith/*")]
    [InlineData("(John)/Jones", "(*)/*")]
    [InlineData("\"John\"/Jones", "\"*\"/*")]
    [InlineData("John/01/02/1980", "*/01/02/1980")]
    [InlineData("Grant,John", "*,*")]
    [InlineData("LONG,SMITH", "*,*")]
    [InlineData("SMITH,LONG", "*,*")]
    [InlineData("Name:May", "Name:*")]
    [InlineData("Name:John's", "Name:*'s")]
    [InlineData("Name: John's", "Name: *'s")]
    [InlineData("Name:John\u2019s car", "Name:*\u2019s car")]
    [InlineData("Name:JOHN'S.", "Name:*'S.")]
    [InlineData("John's/Mary's", "*'s/*'s")]
    [InlineData("City:Boston's,x", "City:*'s,x")]
    [InlineData("in Cochise's courts", "in *'s courts")]
    [InlineData("in Texas's courts", "in *'s courts")]
    [InlineData("Site:Cedars-Sinai Medical Center's", "Site:*'s")]
    [InlineData("We met Grant's wife.", "We met *'s wife.")]
    public void ABundledEntryIsFoundBesideASeparator(string text, string expected) =>
        Assert.Equal(expected, Bundled(text));

    [Theory]
    [InlineData("Smith-Jones")]
    [InlineData("Mary-John's")]
    [InlineData("John's-Mary")]
    [InlineData("Name:John'd")]
    [InlineData("Name:John'sx")]
    [InlineData("example.com/john's")]
    [InlineData("/home/john's")]
    [InlineData("a will's/may's clause")]
    [InlineData("12/May's")]
    [InlineData("She read the bill's terms.")]
    [InlineData("and/or")]
    [InlineData("a will/may clause")]
    [InlineData("Boston.pdf")]
    [InlineData("https://example.com/boston")]
    [InlineData("example.com/boston/john")]
    [InlineData("/home/boston/john")]
    [InlineData("C:\\Users\\John")]
    [InlineData("D:\\Boston")]
    [InlineData("boston@example.com")]
    [InlineData("Name:Johnx")]
    [InlineData("12/May/2026")]
    [InlineData("[12/Jan/2026:13:55")]
    [InlineData("due June/July")]
    [InlineData("path:/home/john")]
    [InlineData("a,/home/john")]
    [InlineData("{\"path\":\"/home/john\"}")]
    [InlineData("site:https://example.com:80/john")]
    [InlineData("docs/john.pdf")]
    public void BundledListsLeaveOtherJoinedTextAlone(string text) => Assert.Equal(text, Bundled(text));

    [Fact]
    public void APolicysOwnTermsOnANameFilterAreTreatedAsACustomDictionary() =>
        Assert.Equal("*-Smith", Run(new
        {
            surname = new { terms = new[] { "Quorlan" }, surnameFilterStrategies = Redact }
        }, "Quorlan-Smith", validate: false).FilteredText);

    [Theory]
    [InlineData("{\"terms\":[\"Smith\"],\"ignored\":[\"smith\"]}")]
    [InlineData("{\"terms\":[\"Smith\"],\"ignoredPatterns\":[{\"name\":\"smi\",\"pattern\":\"Smi.*\"}]}")]
    public void IgnoredTermsAndPatternsAreComparedWithTheTermAlone(string dictionary)
    {
        var policy = PolicySerializer.DeserializeFromJson("{\"identifiers\":{\"dictionaries\":[" + dictionary + "]}}");
        Assert.Equal("Name:Smith/x", new FilterService().Filter(policy, "context", 0, "Name:Smith/x").FilteredText);
    }

    // An exact match with fuzzy on already ended at punctuation. A near match does not.
    [Theory]
    [InlineData("Name:Washington", "Name:*")]
    [InlineData("Washington's/x", "*'s/x")]
    [InlineData("Name:Washingtom", "Name:Washingtom")]
    public void FuzzyMatchingIsUnchanged(string text, string expected) => Assert.Equal(expected, Run(new
    {
        dictionaries = new[]
        {
            new { terms = new[] { "Washington" }, fuzzy = true, sensitivity = "medium", customFilterStrategies = Redact }
        }
    }, text).FilteredText);

    [Theory]
    [InlineData(".")]
    [InlineData("a/")]
    public void LongRunsOfPunctuationAreFast(string unit)
    {
        var text = string.Concat(Enumerable.Repeat(unit, 200_000 / unit.Length));
        var watch = Stopwatch.StartNew();
        Assert.Equal(text, Custom(text, Enumerable.Range(1, 40).Select(n => new string('z', n)).ToArray()));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), watch.Elapsed.ToString());
    }
}
