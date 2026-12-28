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

public class SsnFilterTests
{
    private static SsnFilter CreateFilter()
    {
        var config = new FilterConfiguration.Builder()
            .WithStrategies(new List<AbstractFilterStrategy> { new SsnFilterStrategy() })
            .WithIgnored(new HashSet<string>())
            .WithIgnoredPatterns(new List<IgnoredPattern>())
            .Build();
        return new SsnFilter(config);
    }

    private static PhileasPolicy CreatePolicy()
    {
        return new PhileasPolicy
        {
            Name = "test",
            Identifiers = new Identifiers { Ssn = new Ssn() }
        };
    }

    [Theory]
    [InlineData("SSN: 123-45-6789")]
    [InlineData("My SSN is 123 45 6789")]
    [InlineData("Social security: 123456789")]
    public void Filter_DetectsSsn(string input)
    {
        var filter = CreateFilter();
        var policy = CreatePolicy();
        var result = filter.Filter(policy, "test", 0, input);
        Assert.NotEmpty(result.Spans);
    }

    [Fact]
    public void Filter_ReturnsCorrectFilterType()
    {
        var filter = CreateFilter();
        var policy = CreatePolicy();
        var result = filter.Filter(policy, "test", 0, "SSN: 123-45-6789");
        Assert.Equal(FilterType.Ssn, result.Spans[0].FilterType);
    }

    [Theory]
    [InlineData("SSN: 000-45-6789")] // Area 000 is invalid
    [InlineData("SSN: 666-45-6789")] // Area 666 is invalid
    [InlineData("SSN: 900-45-6789")] // Area 9xx is invalid
    public void Filter_DoesNotDetectInvalidSsnPrefix(string input)
    {
        var filter = CreateFilter();
        var policy = CreatePolicy();
        var result = filter.Filter(policy, "test", 0, input);
        Assert.Empty(result.Spans);
    }

    [Theory]
    [InlineData("SSN: 123-00-6789")] // Group 00 is invalid
    [InlineData("SSN: 123-45-0000")] // Serial 0000 is invalid
    public void Filter_DoesNotDetectInvalidSsnGroupOrSerial(string input)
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
    public void Filter_NoSsnInText_ReturnsNoSpans()
    {
        var filter = CreateFilter();
        var policy = CreatePolicy();
        var result = filter.Filter(policy, "test", 0, "No sensitive data here.");
        Assert.Empty(result.Spans);
    }

    [Fact]
    public void Filter_ReturnsCorrectSpanPositions()
    {
        var filter = CreateFilter();
        var policy = CreatePolicy();
        const string input = "SSN: 123-45-6789 end";
        var result = filter.Filter(policy, "test", 0, input);
        Assert.Single(result.Spans);
        Assert.Equal("123-45-6789", result.Spans[0].Text);
        Assert.Equal(5, result.Spans[0].CharacterStart);
        Assert.Equal(16, result.Spans[0].CharacterEnd);
    }

    // -------------------------------------------------------------------------
    // Separators: hyphen substitutes, horizontal whitespace, and wrapped identifiers.
    // Every value below is synthetic. See philterd/phileas-dotnet#93.
    // -------------------------------------------------------------------------

    /// <summary>Asserts the identifier is a single span at the expected offsets, and is redacted.</summary>
    private static void AssertRedacted(string input, string identifier)
    {
        var start = input.IndexOf(identifier, StringComparison.Ordinal);
        Assert.True(start >= 0, "the identifier is not present in the input");

        var result = CreateFilter().Filter(CreatePolicy(), "test", 0, input);

        Assert.Single(result.Spans);
        Assert.Equal(identifier, result.Spans[0].Text);
        Assert.Equal(start, result.Spans[0].CharacterStart);
        Assert.Equal(start + identifier.Length, result.Spans[0].CharacterEnd);

        var filtered = new FilterService().Filter(CreatePolicy(), "test", 0, input).FilteredText;
        Assert.Equal(input.Replace(identifier, "{{{REDACTED-ssn}}}"), filtered);
    }

    private static void AssertNotDetected(string input)
    {
        Assert.Empty(CreateFilter().Filter(CreatePolicy(), "test", 0, input).Spans);
    }

    [Theory]
    [InlineData("-")] // hyphen-minus, the ASCII control
    [InlineData("\u00AD")] // soft hyphen
    [InlineData("\u2010")] // hyphen
    [InlineData("\u2011")] // non-breaking hyphen
    [InlineData("\u2012")] // figure dash
    [InlineData("\u2013")] // en dash
    [InlineData("\u2014")] // em dash
    [InlineData("\u2015")] // horizontal bar
    [InlineData("\u2212")] // minus sign
    [InlineData("\uFE58")] // small em dash
    [InlineData("\uFE63")] // small hyphen-minus
    [InlineData("\uFF0D")] // fullwidth hyphen-minus
    public void Filter_AcceptsEveryHyphenSubstitute(string hyphen)
    {
        var identifier = "078" + hyphen + "05" + hyphen + "1120";
        AssertRedacted("The SSN is " + identifier + ".", identifier);
    }

    [Theory]
    [InlineData(" ")] // space
    [InlineData("\t")] // tab
    [InlineData("\u00A0")] // non-breaking space
    public void Filter_AcceptsHorizontalWhitespaceSeparators(string space)
    {
        var identifier = "078" + space + "05" + space + "1120";
        AssertRedacted("The SSN is " + identifier + ".", identifier);
    }

    [Fact]
    public void Filter_AcceptsWhitespaceFollowingAHyphen()
    {
        AssertRedacted("The SSN is 078-  05-  1120.", "078-  05-  1120");
    }

    [Theory]
    [InlineData("078-05-\n1120")] // wrapped after the second hyphen
    [InlineData("078-\n05-1120")] // wrapped after the first hyphen
    [InlineData("078-05-\r\n1120")] // CRLF break
    [InlineData("078-05-\n    1120")] // indented continuation line
    [InlineData("078-05- \n\t1120")] // horizontal space on either side of the break
    [InlineData("078\u201105\u2011\n1120")] // a hyphen substitute preceding the break
    public void Filter_DetectsIdentifierWrappedAcrossALineBreak(string identifier)
    {
        AssertRedacted("The SSN is " + identifier + ".", identifier);
    }

    [Theory]
    [InlineData("123\n45\n6789")] // three numbers on three lines: the former false positive
    [InlineData("123\r\n45\r\n6789")]
    [InlineData("123 45\n6789")] // a bare break is no separator even next to a valid one
    [InlineData("078-05-11\n20")] // the break falls inside a digit group
    [InlineData("078-\n\n05-1120")] // more than one line break
    [InlineData("078  05  1120")] // more than one horizontal space, and no hyphen
    [InlineData("078 - 05 - 1120")] // whitespace before the hyphen
    [InlineData("\uFF10\uFF17\uFF18\uFF0D\uFF10\uFF15\uFF0D\uFF11\uFF11\uFF12\uFF10")] // fullwidth digits
    [InlineData("\u0660\u0667\u0668-\u0660\u0665-\u0661\u0661\u0662\u0660")] // Arabic-Indic digits
    public void Filter_DoesNotDetectExcludedForms(string input)
    {
        AssertNotDetected("The SSN is " + input + ".");
    }

    [Fact]
    public void Filter_DetectsRepeatedIdentifiersInOneDocument()
    {
        const string input = "Primary 078-05-1120 on file; the wrapped copy reads 219\u201109-\n9999 instead.";

        var result = CreateFilter().Filter(CreatePolicy(), "test", 0, input);

        Assert.Equal(2, result.Spans.Count);
        Assert.Contains(result.Spans, s => s.Text == "078-05-1120");
        Assert.Contains(result.Spans, s => s.Text == "219\u201109-\n9999");

        var filtered = new FilterService().Filter(CreatePolicy(), "test", 0, input).FilteredText;
        Assert.Equal(
            "Primary {{{REDACTED-ssn}}} on file; the wrapped copy reads {{{REDACTED-ssn}}} instead.",
            filtered);
    }

    [Fact]
    public void Filter_DetectsIdentifierSurroundedByNonAsciiText()
    {
        AssertRedacted("\u60A3\u8005\u306ESSN\u306F078\u201105\u20111120\u3067\u3059\u3002",
            "078\u201105\u20111120");
    }

    // -------------------------------------------------------------------------
    // Both separators must be the same kind, so a ZIP+4 is not an SSN. See #177.
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData("123-45-6789")]
    [InlineData("123 45 6789")]
    [InlineData("123456789")]
    [InlineData("123\u201145\u20116789")] // two non-breaking hyphens
    [InlineData("123-45\u20116789")] // two different hyphen characters
    [InlineData("123-45-\n6789")] // wrapped after the second hyphen
    [InlineData("123-\n45-6789")] // wrapped after the first hyphen
    public void Filter_DetectsMatchingSeparators(string ssn)
    {
        AssertRedacted($"the ssn is {ssn}.", ssn);
    }

    [Theory]
    [InlineData("123-456789")]
    [InlineData("12345-6789")]
    [InlineData("123 456789")]
    [InlineData("12345 6789")]
    [InlineData("123-45 6789")]
    [InlineData("123 45-6789")]
    [InlineData("123-\n456789")] // a wrapped hyphen and nothing
    public void Filter_DoesNotDetectMismatchedSeparators(string value)
    {
        AssertNotDetected($"the value is {value}.");
    }

    [Theory]
    [InlineData("52168-1208")]
    [InlineData("02965-1837")]
    [InlineData("12345-6789")]
    public void Filter_DoesNotDetectZipPlus4(string zip)
    {
        AssertNotDetected($"ships to {zip} today.");
    }

    // -------------------------------------------------------------------------
    // SSNs written with nothing between them, as in Phileas for Java (philterd/phileas#343).
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData("123-45-6789123-45-6789")]
    [InlineData("123-45-6789123456789")] // each SSN's separators match; the two SSNs' need not
    [InlineData("123456789123456789")]
    [InlineData("123-45-6789123-45-6789123-45-6789123-45-6789123-45-6789123-45-6789123-45-6789123-45-6789")] // eight
    public void Filter_DetectsARunOfSsnsAsOneSpan(string run)
    {
        AssertRedacted($"the ssns are {run}.", run);
    }

    [Theory]
    [InlineData("123-45-6789 123-45-6789", 11, 12)]
    [InlineData("123-45-6789, 123-45-6789", 11, 13)]
    public void Filter_DetectsSeparatedSsnsAsTwoSpans(string input, int firstEnd, int secondStart)
    {
        var result = CreateFilter().Filter(CreatePolicy(), "test", 0, input);

        Assert.Equal(2, result.Spans.Count);
        Assert.Equal((0, firstEnd), (result.Spans[0].CharacterStart, result.Spans[0].CharacterEnd));
        Assert.Equal((secondStart, input.Length), (result.Spans[1].CharacterStart, result.Spans[1].CharacterEnd));
    }

    [Theory]
    [InlineData("the account is 1234567891.")]
    [InlineData("the account is 12345678901234567890.")]
    [InlineData("the account is 123456789012345678901234567890123456789012345678.")]
    [InlineData("the value is 123-45-6789123-45.")] // a run that does not end on a whole SSN
    public void Filter_DoesNotDetectPartOfALongerDigitRun(string input)
    {
        AssertNotDetected(input);
    }

    [Fact]
    public void Filter_DoesNotDetectARunOfMoreThanEightSsns()
    {
        // The repetition is bounded, as in Phileas for Java, so a ninth SSN leaves the whole run undetected.
        AssertNotDetected("the ssns are " + string.Concat(Enumerable.Repeat("123-45-6789", 9)) + ".");
    }

    // -------------------------------------------------------------------------
    // One digit to a box, as Form 1040's SSN fields come out of a PDF.
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData("Your social security number 5 1 2 4 8 7 3 2 9", "5 1 2 4 8 7 3 2 9")]
    [InlineData("Maria L Gonzalez 5 1 2 4 8 7 3 2 9", "5 1 2 4 8 7 3 2 9")]
    [InlineData("(3) SSN 7 3 1 0 4 5 5 2 8", "7 3 1 0 4 5 5 2 8")]
    [InlineData("5 1 2 4 8 7 3 2 9 is on file", "5 1 2 4 8 7 3 2 9")]
    public void Filter_DetectsOneDigitToABox(string input, string ssn)
    {
        AssertRedacted(input, ssn);
    }

    [Theory]
    [InlineData("SSN 0 0 0 4 5 6 7 8 9")] // Area 000 is invalid
    [InlineData("SSN 6 6 6 4 5 6 7 8 9")] // Area 666 is invalid
    [InlineData("SSN 9 1 2 7 0 1 2 3 4")] // Area 9xx is an ITIN, not an SSN
    [InlineData("SSN 1 2 3 0 0 6 7 8 9")] // Group 00 is invalid
    [InlineData("SSN 1 2 3 4 5 0 0 0 0")] // Serial 0000 is invalid
    [InlineData("SSN 1 2 3 4 5 6 7 8")] // Eight digits
    [InlineData("scores 1 2 3 4 5 6 7 8 9 4 in a row")] // Part of a longer run of spaced digits
    [InlineData("scores 4 1 2 3 4 5 6 7 8 9 in a row")]
    [InlineData("SSN 1  2 3 4 5 6 7 8 9")] // Two spaces between two of the digits
    [InlineData("SSN 1 2 3 4 5 6 7 8 9x")]
    public void Filter_DoesNotDetectOneDigitToABoxThatIsNotAnSsn(string input)
    {
        AssertNotDetected(input);
    }

    private static List<(string Text, double Confidence)> Detect(string input)
    {
        return CreateFilter().Filter(CreatePolicy(), "test", 0, input).Spans
            .OrderBy(span => span.CharacterStart)
            .Select(span =>
            {
                Assert.Equal(FilterType.Ssn, span.FilterType);
                Assert.Equal(input[span.CharacterStart..span.CharacterEnd], span.Text);
                return (span.Text, Math.Round(span.Confidence, 3));
            }).ToList();
    }

    // Issues #254 and #321, as in Phileas for Java (philterd/phileas#544 and philterd/phileas#687).
    [Theory]
    [InlineData("5 1 2  4 8  7 3 2 9")]
    [InlineData("5 1 2   4 8   7 3 2 9")]
    [InlineData("5 1 2 - 4 8 - 7 3 2 9")]
    [InlineData("5 1 2-4 8-7 3 2 9")]
    [InlineData("5 1 2\u20134 8\u20137 3 2 9")]
    [InlineData("5 1 2 \u2013 4 8 \u2013 7 3 2 9")] // The en dash Form W-7 prints
    [InlineData("5 1 2 \u00AD 4 8 \u00AD 7 3 2 9")]
    [InlineData("5 1 2 \u2010 4 8 \u2010 7 3 2 9")]
    [InlineData("5 1 2 \u2011 4 8 \u2011 7 3 2 9")]
    [InlineData("5 1 2 \u2012 4 8 \u2012 7 3 2 9")]
    [InlineData("5 1 2 \u2014 4 8 \u2014 7 3 2 9")]
    [InlineData("5 1 2 \u2015 4 8 \u2015 7 3 2 9")]
    [InlineData("5 1 2 \u2212 4 8 \u2212 7 3 2 9")]
    [InlineData("5 1 2 \uFE58 4 8 \uFE58 7 3 2 9")]
    [InlineData("5 1 2 \uFE63 4 8 \uFE63 7 3 2 9")]
    [InlineData("5 1 2 \uFF0D 4 8 \uFF0D 7 3 2 9")]
    public void Filter_DetectsGroupsOfBoxes(string ssn)
    {
        Assert.Equal([(ssn, 0.75)], Detect("Number " + ssn + " on the form."));
    }

    [Theory]
    [InlineData("5 1 2  4 8 - 7 3 2 9")] // The gaps differ
    [InlineData("5 1 2 \u2013 4 8 - 7 3 2 9")]
    [InlineData("5 1 2 \u2013 4 8 7 3 2 9")]
    [InlineData("5 1 2    4 8    7 3 2 9")] // Four spaces
    [InlineData("0 0 0  4 8  7 3 2 9")]
    [InlineData("6 6 6 \u2013 4 8 \u2013 7 3 2 9")]
    [InlineData("9 1 2 \u2013 7 0 \u2013 1 2 3 4")] // An ITIN
    [InlineData("5 1 2  0 0  7 3 2 9")]
    [InlineData("5 1 2  4 8  0 0 0 0")]
    [InlineData("5 1 2 \u2013 4 8 \u2013 7 3 2 9 1")]
    [InlineData("1 5 1 2 \u2013 4 8 \u2013 7 3 2 9")]
    [InlineData("x5 1 2  4 8  7 3 2 9")]
    [InlineData("5 1 2 \u2013\n4 8 \u2013\n7 3 2 9")]
    public void Filter_DoesNotDetectGroupsOfBoxesThatAreNotAnSsn(string input)
    {
        Assert.Empty(Detect("Number " + input + " on the form."));
    }

    // Issue #314, as in Phileas for Java (philterd/phileas#678): the dependents' SSNs on Form 1040 are side by side.
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Filter_DetectsEachSsnSideBySide(int count)
    {
        var ssns = new[] { "5 1 2 4 8 7 3 2 9", "2 1 7 4 5 6 8 0 3", "0 1 0 0 1 0 0 0 1", "6 6 5 9 9 0 0 1 0" }[..count];

        Assert.Equal(ssns.Select(ssn => (ssn, 0.70)), Detect("the values are " + string.Join(' ', ssns) + " here."));
    }

    [Fact]
    public void Filter_LeavesAnItinSideBySideWithSsnsToTheItinFilter()
    {
        Assert.Equal([("5 1 2 4 8 7 3 2 9", 0.70), ("2 1 7 4 5 6 8 0 3", 0.70)],
            Detect("5 1 2 4 8 7 3 2 9 9 1 2 7 0 1 2 3 4 2 1 7 4 5 6 8 0 3"));
        Assert.Empty(Detect("9 1 2 7 0 1 2 3 4 9 1 2 7 0 1 2 3 5"));
    }

    [Theory]
    [InlineData("5 1 2 4 8 7 3 2 9 1")] // 10 digits
    [InlineData("5 1 2 4 8 7 3 2 9 2 1 7 4 5 6 8 0")] // 17
    [InlineData("5 1 2 4 8 7 3 2 9 2 1 7 4 5 6 8 0 3 1")] // 19
    [InlineData("5 1 2 4 8 7 3 2 9 2 1 7 4 5 6 8 0 3 1 2")] // 20
    [InlineData("5 1 2 4 8 7 3 2 9 2 1 7 4 5 6 8 0 3 5 1 2 4 8 7 3 2 9 2 1 7 4 5 6 8 0 3 5 1 2 4 8 7 3 2 9")] // 45
    [InlineData("5 1 2 4 8 7 3 2 9 0 0 0 4 5 6 8 0 3")] // One value fails a check
    [InlineData("6 6 6 4 5 6 8 0 3 5 1 2 4 8 7 3 2 9")]
    [InlineData("5 1 2 4 8 7 3 2 9 2 1 7 0 0 6 8 0 3")]
    [InlineData("5 1 2 4 8 7 3 2 9 2 1 7 4 5 0 0 0 0")]
    [InlineData("x5 1 2 4 8 7 3 2 9 2 1 7 4 5 6 8 0 3")]
    [InlineData("5 1 2 4 8 7 3 2 9 2 1 7 4 5 6 8 0 3x")]
    [InlineData("5 1 2 4 8 7 3 2 9 2 1 7  4 5 6 8 0 3")]
    public void Filter_DoesNotDetectARunThatDoesNotDivideIntoSsns(string input)
    {
        Assert.Empty(Detect("the values are " + input + " here."));
    }

    // A long run of spaced digits, or of groups that nearly match, must not exhaust the match budget.
    [Theory]
    [InlineData("1 ")]
    [InlineData("5 1 2 4 8 7 3 2 9 ")]
    [InlineData("5 1 2 \u2013 4 8 \u2013 7 3 2 ")]
    public void Filter_LongRunsOfSpacedDigitsFinishWithinTheMatchBudget(string repeated)
    {
        var filter = CreateFilter();
        var result = filter.Filter(CreatePolicy(), "test", 0, string.Concat(Enumerable.Repeat(repeated, 20_000)) + "- 5 1 2 4 8 7 3 2 9");

        Assert.Empty(filter.DrainRegexTimeouts());
        Assert.Equal("5 1 2 4 8 7 3 2 9", result.Spans[^1].Text);
    }
}
