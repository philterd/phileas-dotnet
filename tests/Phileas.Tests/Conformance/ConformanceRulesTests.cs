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
using Phileas.Model;
using Xunit;

namespace Phileas.Tests.Conformance;

/// <summary>Tests the loader's own rules with made-up cases, so they run without the corpus.</summary>
public class ConformanceRulesTests
{
    private const string Known = """{"id": "a/known", "reason": "not-implemented", "issue": "https://example.com/1"}""";

    private static ConformanceBaseline Baseline(string entries) =>
        ConformanceBaseline.Parse($$"""{"schema": 1, "corpus_version": "0.2.0", "known_failures": [{{entries}}]}""");

    private static IReadOnlyList<string> Compare(string[] seen, params string[] failed) =>
        Baseline(Known).Compare(seen.ToHashSet(),
            failed.ToDictionary(id => id, _ => (IReadOnlyList<string>)new[] { "spans differ" }));

    [Fact]
    public void AFailureThatIsNotInTheBaselineFailsTheBuild()
    {
        var problem = Assert.Single(Compare(new[] { "a/known", "a/new" }, "a/known", "a/new"));
        Assert.StartsWith("FAILS, not in the baseline: a/new", problem);
        Assert.Contains("spans differ", problem);
    }

    [Fact]
    public void AFailureInTheBaselineDoesNotFailTheBuild() =>
        Assert.Empty(Compare(new[] { "a/known", "a/passes" }, "a/known"));

    [Fact]
    public void APassThatIsInTheBaselineFailsTheBuild() =>
        Assert.StartsWith("PASSES but is in the baseline", Assert.Single(Compare(new[] { "a/known" })));

    [Fact]
    public void ABaselineEntryThatIsNotInTheCorpusFailsTheBuild() =>
        Assert.StartsWith("In the baseline but not in the corpus", Assert.Single(Compare(new[] { "a/other" })));

    [Theory]
    [InlineData("""{"id": "a/b", "reason": "later", "issue": "https://example.com/1"}""", "unknown baseline reason")]
    [InlineData("""{"id": "a/b"}""", "unknown baseline reason")]
    [InlineData("""{"id": "a/b", "reason": "not-implemented"}""", "needs an issue")]
    [InlineData("""{"id": "a/b", "reason": "divergent-behavior", "issue": ""}""", "needs an issue")]
    [InlineData(Known + "," + Known, "listed twice")]
    public void AnInvalidBaselineEntryIsRefused(string entries, string message) =>
        Assert.Contains(message, Assert.Throws<InvalidDataException>(() => Baseline(entries)).Message);

    [Fact]
    public void AnEntryThatWillNotBeFixedNeedsNoIssue() =>
        Assert.Equal("wontfix", Baseline("""{"id": "a/b", "reason": "wontfix"}""").KnownFailures["a/b"]);

    [Fact]
    public void AnotherCorpusVersionIsRefused()
    {
        Baseline(Known).CheckVersion("0.2.0");
        Assert.Throws<InvalidDataException>(() => Baseline(Known).CheckVersion("0.3.0"));
    }

    [Fact]
    public void TheBaselineFileIsValid() => Assert.NotNull(ConformanceBaseline.Read());

    [Fact]
    public void AFolderThatDoesNotHoldACorpusIsAnError() =>
        Assert.Throws<InvalidDataException>(() => ConformanceCorpus.FromDirectory("docs"));

    private static IReadOnlyList<string> Check(string expect, params Span[] spans)
    {
        using var document = JsonDocument.Parse(expect);
        return ConformanceCase.Compare(document.RootElement, new TextFilterResult("the output 12", spans));
    }

    private static Span Ssn(int start, string text, string replacement, double confidence = 0.9) => new()
    {
        CharacterStart = start, CharacterEnd = start + text.Length, FilterType = FilterType.Ssn, Text = text,
        Replacement = replacement, Confidence = confidence
    };

    [Fact]
    public void SpansAreSortedAndComparedExhaustively()
    {
        const string both = """
            {"spans": [{"start": 0, "end": 2, "type": "ssn", "text": "11"}, {"start": 5, "end": 7, "type": "ssn", "text": "22"}]}
            """;
        Assert.Empty(Check(both, Ssn(5, "22", "x"), Ssn(0, "11", "x")));
        Assert.NotEmpty(Check(both, Ssn(0, "11", "x")));
        Assert.NotEmpty(Check(both, Ssn(0, "11", "x"), Ssn(5, "22", "x"), Ssn(9, "33", "x")));
        Assert.NotEmpty(Check(both, Ssn(0, "11", "x"), Ssn(6, "22", "x")));
    }

    [Fact]
    public void ConfidenceAndFilteredTextAreComparedWhenTheCaseHasThem()
    {
        const string confidence = """{"spans": [{"start": 0, "end": 2, "type": "ssn", "text": "11", "confidence": 0.9}]}""";
        Assert.Empty(Check(confidence, Ssn(0, "11", "x", 0.904)));
        Assert.NotEmpty(Check(confidence, Ssn(0, "11", "x", 0.95)));
        Assert.Empty(Check("""{"spans": [], "filtered_text": "the output 12"}"""));
        Assert.NotEmpty(Check("""{"spans": [], "filtered_text": "other"}"""));
    }

    [Theory]
    [InlineData("original-absent", "11", "22", "12", "23")]
    [InlineData("replacement-differs", "11", "22", "11", "23")]
    [InlineData("format-preserved", "1a-", "2b-", "1a-", "22-")]
    [InlineData("consistent-within-document", "11", "22", "11", "33")]
    [InlineData("distinct-values-differ", "11", "22", "33", "22")]
    public void AReplacementPropertyIsChecked(string property, string text, string replacement, string badText, string badReplacement)
    {
        IReadOnlyList<string> Run(params Span[] spans) => Check(
            $$"""{"spans": [{{string.Join(",", spans.Select(s => $$"""{"start": {{s.CharacterStart}}, "end": {{s.CharacterEnd}}, "type": "ssn", "text": "{{s.Text}}"}"""))}}], "properties": ["{{property}}"]}""",
            spans);

        Assert.Empty(Run(Ssn(0, text, replacement)));
        Assert.NotEmpty(Run(Ssn(0, text, replacement), property == "replacement-differs"
            ? Ssn(5, badText, badText) : Ssn(5, badText, badReplacement)));
    }

    [Fact]
    public void AnUnknownPropertyFailsTheCase()
    {
        using var testCase = JsonDocument.Parse("""{"text": "x", "expect": {"spans": [], "properties": ["new"]}}""");
        Assert.Contains("unknown property new",
            Assert.Single(ConformanceCase.Run("", """{"identifiers": {}}""", testCase.RootElement)));
    }

    [Fact]
    public void ARefusedCasePassesOnlyWhenThePolicyIsRefused()
    {
        using var testCase = JsonDocument.Parse("""{"text": "x", "expect": {"refused": true}}""");
        Assert.Empty(ConformanceCase.Run("", """{"unknown": 1}""", testCase.RootElement));
        Assert.NotEmpty(ConformanceCase.Run("", """{"identifiers": {}}""", testCase.RootElement));
    }
}
