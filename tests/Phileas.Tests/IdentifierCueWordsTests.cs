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

using Phileas.Filters.Rules.Regex;
using Phileas.Filters.Rules.Regex.RegexFilters;
using RuntimeIdentifierFilterStrategy = Phileas.Filters.Strategies.Rules.IdentifierFilterStrategy;
using Phileas.Model;
using Phileas.Policy;
using Phileas.Policy.Filters;
using Phileas.Policy.Filters.Strategies;
using Phileas.Services;
using Phileas.Services.Validators;
using Xunit;
using static Phileas.Tests.IdentifierSectionTestSupport;
using PhileasPolicy = Phileas.Policy.Policy;

namespace Phileas.Tests;

// A custom identifier with cueWords finds only the values after one of them, as in Phileas for Java
// (philterd/phileas#695). See #325.
public class IdentifierCueWordsTests
{
    private const string SixDigits = @"\b[0-9]{6}\b";

    private static Identifier Identifier(string classification, string pattern, List<string?>? cueWords,
        int windowSize = 5) => new()
    {
        Classification = classification,
        Pattern = pattern,
        CueWords = cueWords,
        WindowSize = windowSize,
        Strategies = new List<IdentifierFilterStrategy>
        {
            new() { Strategy = "STATIC_REPLACE", StaticReplacement = "<" + classification + ">" }
        }
    };

    private static PhileasPolicy Policy(params Identifier[] identifiers) => new()
    {
        Identifiers = new Identifiers { CustomIdentifiers = identifiers.ToList() }
    };

    private static string Filter(PhileasPolicy policy, string text) =>
        new FilterService().Filter(policy, "context", 0, text).FilteredText;

    private static string Filter(string text, List<string?>? cueWords, int windowSize = 5) =>
        Filter(Policy(Identifier("control", SixDigits, cueWords, windowSize)), text);

    [Fact]
    public void OnlyAValueAfterACueWordIsFound()
    {
        Assert.Equal("order 654321, control number: <control>",
            Filter("order 654321, control number: 123456", ["Control number"]));
        // The cue word comes after the value.
        Assert.Equal("123456 is the control number", Filter("123456 is the control number", ["Control number"]));
        // Whole words only.
        Assert.Equal("control numbers 123456", Filter("control numbers 123456", ["Control number"]));
        // The cue word itself is not redacted.
        Assert.Equal("Control number <control>", Filter("Control number 123456", ["Control number"]));
    }

    [Fact]
    public void WithoutCueWordsEveryMatchIsFound()
    {
        Assert.Equal("order <control>, control number: <control>",
            Filter("order 654321, control number: 123456", null));
    }

    [Fact]
    public void TheWindowCountsTokensAndPunctuation()
    {
        // Two words of the cue word, two others, and a dot are five tokens.
        const string text = "Control number is here . 123456";

        Assert.Equal("Control number is here . <control>", Filter(text, ["Control number"], 5));
        Assert.Equal(text, Filter(text, ["Control number"], 4));
    }

    [Fact]
    public void TheWindowEndsAtTheGroup()
    {
        // The match starts before the cue word, and the group after it.
        var identifier = Identifier("control", "Box d Control number ([0-9]{6})", ["Control number"]);
        identifier.GroupNumber = 1;

        Assert.Equal("Box d Control number <control>", Filter(Policy(identifier), "Box d Control number 123456"));
    }

    [Fact]
    public void AValueInAListIsFoundWhateverItsFormat()
    {
        // No list rule: every value after the cue word within the window is found, in whatever format
        // the pattern matches it.
        var policy = Policy(Identifier("amount", @"\b[0-9][0-9,]*\.[0-9]{2}\b", ["wages"]));

        Assert.Equal("Wages <amount> <amount> and <amount>",
            Filter(policy, "Wages 950.00 1,250.00 and 1,024,000.00"));
        Assert.Equal("Control <control> <control> <control>",
            Filter("Control 111111 222222 333333", ["Control"]));
        // A value past the window is not found because of the same cue word.
        Assert.Equal("Control <control> 222222", Filter("Control 111111 222222", ["Control"], 1));
    }

    [Fact]
    public void TheIdentifierWithTheNearerCueWordIsKept()
    {
        var control = Identifier("control", SixDigits, ["Control"]);
        var order = Identifier("order", SixDigits, ["Order"]);

        foreach (var policy in new[] { Policy(control, order), Policy(order, control) })
        {
            Assert.Equal("Control or Order <order>", Filter(policy, "Control or Order 123456"));
            Assert.Equal("Order or Control <control>", Filter(policy, "Order or Control 123456"));
        }
    }

    [Fact]
    public void IdentifiersWithOneClassificationAreStillCompared()
    {
        // The longer value has the farther cue word, and would be kept if the two were taken for one filter.
        var longer = Identifier("number", "[0-9]{6}-[0-9]{2}", ["Control"]);
        var shorter = Identifier("number", SixDigits, ["Order"]);

        Assert.Equal("Control or Order <number>-78", Filter(Policy(longer, shorter), "Control or Order 123456-78"));
    }

    [Fact]
    public void AnIdentifierDoesNotGiveWayToAnSsn()
    {
        var identifier = Identifier("control", "[0-9]{3}-[0-9]{2}-[0-9]{4}", ["Control"]);
        identifier.Priority = 10;
        var policy = Policy(identifier);
        policy.Identifiers.Ssn = new Ssn();

        Assert.Equal("Control <control>", Filter(policy, "Control 123-45-6789"));
        // With no cue word, only the SSN filter finds it.
        Assert.Equal("Order {{{REDACTED-ssn}}}", Filter(policy, "Order 123-45-6789"));
    }

    [Theory]
    [InlineData('\u00a0')]
    [InlineData('\u2007')]
    [InlineData('\u202f')]
    [InlineData('\u0085')]
    public void WordsJoinedByANonBreakingSpaceAreOneToken(char space)
    {
        // As in Java, these characters do not end a token, so the text between is one token, not five.
        var text = $"Control number a{space}b{space}c{space}d{space}e ";

        Assert.Equal(text + "<control>", Filter(text + "123456", ["Control number"], 3));
        Assert.Equal(text + "123456", Filter(text + "123456", ["Control number"], 2));
    }

    [Fact]
    public void ACueWordInAnEarlierPieceOfASplitDocumentNeedsAnOverlap()
    {
        const string text = "Control number\n123456\nControl number 654321";

        PhileasPolicy Split(int overlap)
        {
            var policy = Policy(Identifier("control", SixDigits, ["Control number"]));
            policy.Config = new Config
            {
                Splitting = new Splitting { Enabled = true, Threshold = 10, Method = "newline", Overlap = overlap }
            };
            return policy;
        }

        Assert.Equal("Control number\n123456\nControl number <control>", Filter(Split(0), text));
        Assert.Equal("Control number\n<control>\nControl number <control>", Filter(Split(20), text));
    }

    [Fact]
    public void TheSpanKeepsItsTypeAndClassification()
    {
        var result = new FilterService().Filter(
            Policy(Identifier("control", SixDigits, ["Control"])), "context", 0, "Control 123456");

        var span = Assert.Single(result.Spans);
        Assert.Equal(FilterType.Identifier, span.FilterType);
        Assert.Equal("control", span.Classification);
        Assert.Equal("123456", span.Text);
        Assert.Equal(new Cue(0, 7), span.Cue);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t")]
    [InlineData("\u00a0")]
    [InlineData("\u0085")]
    public void ABlankCueWordIsRefused(string cueWord)
    {
        // Refused before any text is filtered, so even with no text.
        var e = Assert.Throws<ArgumentException>(() => Filter("", [cueWord]));
        Assert.Contains("control", e.Message);
    }

    [Fact]
    public void AnEmptyListOrANullCueWordIsRefused()
    {
        Assert.Contains("control", Assert.Throws<ArgumentException>(() => Filter("", [])).Message);
        Assert.Contains("control", Assert.Throws<ArgumentException>(() => Filter("", [null])).Message);
        Assert.Contains("control", Assert.Throws<ArgumentException>(() => Filter("", ["Control", " "])).Message);
    }

    [Fact]
    public void ACueWordOfPunctuationCounts()
    {
        Assert.Equal("654321 # <control>", Filter("654321 # 123456", ["#"]));
    }

    [Theory]
    // Any case, a phrase, and punctuation after the cue word.
    [InlineData("CONTROL NUMBER: 123456", "Control number")]
    [InlineData("control number# 123456", "Control number")]
    [InlineData("(Control number) 123456", "Control number")]
    // '#' starts a new token, so "Member#:" matches "member #".
    [InlineData("Member#: 123456", "member #")]
    // Punctuation ending the cue word is optional in the text.
    [InlineData("Serial No: 123456", "serial no.")]
    [InlineData("Serial No 123456", "serial no.")]
    [InlineData("SN: 123456", "SN")]
    public void CueWordFormsMatch(string text, string cueWord)
    {
        Assert.Equal(text.Replace("123456", "<control>"), Filter(text, [cueWord]));
    }

    [Theory]
    [InlineData("SNOW 123456", "SN")]
    [InlineData("controls 123456", "Control")]
    [InlineData("number control 123456", "Control number")]
    public void CueWordFormsThatDoNotMatch(string text, string cueWord)
    {
        Assert.Equal(text, Filter(text, [cueWord]));
    }

    [Fact]
    public void ACueWordAndAValidatorBothApply()
    {
        var filter = new IdentifierFilter(Config(new RuntimeIdentifierFilterStrategy()), "control", SixDigits, true, 0,
            new EndsWithValidator(), ["Control"]);

        var spans = filter.Filter(GetPolicy(), "context", Piece, "Control 123456 Control 123457 654321").Spans;

        Assert.Equal("123457", Assert.Single(spans).Text);
    }

    private sealed class EndsWithValidator : ISpanValidator
    {
        public bool Validate(Span span) => span.Text.EndsWith('7');
    }

    [Fact]
    public void CueWordsLoadFromJsonWithoutSchemaValidation()
    {
        const string json = """{"identifiers":{"identifiers":[{"classification":"control","pattern":"\\b[0-9]{6}\\b","cueWords":["Control number"],"windowSize":5,"identifierFilterStrategies":[{"strategy":"STATIC_REPLACE","staticReplacement":"<control>"}]}]}}""";

        var policy = PolicySerializer.DeserializeFromJson(json, validate: false);

        Assert.Equal("order 654321, control number: <control>",
            Filter(policy, "order 654321, control number: 123456"));
        Assert.Contains("\"cueWords\":[\"Control number\"]", PolicySerializer.SerializeToJson(policy));
    }

    [Fact]
    public void TheBundledSchemaDoesNotDefineIdentifierCueWordsYet()
    {
        // Philterd.PhiSql 1.7.0 bundles redaction policy schema 1.4.0, whose filterIdentifier has no
        // cueWords, so a validated load refuses the policy above. When the package is raised to a
        // version whose schema defines it, this test should be replaced by a validated load of the
        // same policy. See #325.
        const string json = """{"identifiers":{"identifiers":[{"classification":"control","pattern":"\\b[0-9]{6}\\b","cueWords":["Control number"]}]}}""";

        var e = Assert.Throws<PolicyValidationException>(() => PolicySerializer.DeserializeFromJson(json));
        Assert.Contains("cueWords", e.Message);
    }

    [Fact]
    public void LongRepetitiveTextIsFiltered()
    {
        var text = string.Concat(Enumerable.Repeat("control number ", 10000)) + "123456 and 654321";

        Assert.EndsWith("<control> and <control>", Filter(text, ["Control number"]));
        Assert.EndsWith("123456 and 654321", Filter(text, ["Order number"]));
    }

    // The shared cue-word matching, as the built-in cue-word filters will use it too.
    public class Matching
    {
        private static readonly CueWords CueWords = new(["member ID", "ID", "serial number"], null, true);

        private static string? Nearest(string text, string value)
        {
            var cue = CueWords.Nearest(text, text.IndexOf(value, StringComparison.Ordinal), 5);
            return cue == null ? null : text[cue.Value.Start..cue.Value.End];
        }

        [Fact]
        public void TheNearestCueWordIsFound()
        {
            Assert.Equal("ID:", Nearest("Serial Number 1234 ID: 5678", "5678"));
            Assert.Equal("Serial Number", Nearest("Serial Number 1234", "1234"));
        }

        [Fact]
        public void OfCueWordsEndingTogetherTheLongerIsNearer()
        {
            Assert.Equal("Member ID:", Nearest("Member ID: 5678", "5678"));
            Assert.True(new Cue(0, 10).IsNearerThan(new Cue(7, 10)));
            Assert.False(new Cue(7, 10).IsNearerThan(new Cue(0, 10)));
        }

        [Fact]
        public void ACueWordEndingLaterIsNearer()
        {
            Assert.True(new Cue(20, 23).IsNearerThan(new Cue(0, 13)));
            Assert.False(new Cue(0, 13).IsNearerThan(new Cue(20, 23)));
            Assert.False(new Cue(0, 13).IsNearerThan(new Cue(0, 13)));
        }

        [Fact]
        public void OffsetsHoldWhenLowerCasingChangesTheTextsLength()
        {
            // "İ" lower-cases to two characters.
            Assert.Equal("ID:", Nearest("İİİ ID: 5678", "5678"));
        }

        [Fact]
        public void NoCueWordIsNull()
        {
            Assert.Null(Nearest("Account 5678", "5678"));
            Assert.Null(Nearest("one two three four five six ID seven eight nine ten eleven 5678", "5678"));
        }

        [Fact]
        public void DefaultsAndAdditionalCueWordsCombine()
        {
            const string text = "Control 123456";
            var position = text.IndexOf("123456", StringComparison.Ordinal);

            Assert.NotNull(new CueWords(["Control"], ["Order"], true).Nearest(text, position, 5));
            Assert.NotNull(new CueWords(["Order"], ["Control"], true).Nearest(text, position, 5));
            Assert.Null(new CueWords(["Control"], ["Order"], false).Nearest(text, position, 5));
        }
    }
}
