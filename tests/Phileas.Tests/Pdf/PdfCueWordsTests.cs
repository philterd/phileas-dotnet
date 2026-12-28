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
using Phileas.Policy.Filters;
using Phileas.Policy.Filters.Strategies;
using Phileas.Services;
using Phileas.Services.Pdf;
using Xunit;
using PolicyIdentifiers = Phileas.Policy.Identifiers;
using PhileasPolicy = Phileas.Policy.Policy;

namespace Phileas.Tests.Pdfs;

// In a PDF, a value found only after a cue word is found when the cue word is on a line before it on its
// page: a page is filtered as one text, so the window crosses line breaks but not pages. See #325.
[Collection("Pdf")]
public class PdfCueWordsTests
{
    private sealed class StubTextExtractor : ITextExtractor
    {
        private readonly IReadOnlyList<PdfLine> _lines;
        public StubTextExtractor(IReadOnlyList<PdfLine> lines) => _lines = lines;
        public IReadOnlyList<PdfLine> GetLines(byte[] document) => _lines;
    }

    // One 10x12 pt box per character, laid left-to-right at y [100,112]: char i -> [i*10, i*10+10].
    private static List<CharBox?> BoxesFor(string text)
    {
        var boxes = new List<CharBox?>(text.Length);
        for (var i = 0; i < text.Length; i++)
            boxes.Add(new CharBox(i * 10, 100, i * 10 + 10, 112));
        return boxes;
    }

    private static Identifier Identifier(string classification, string cueWord, int windowSize = 5) => new()
    {
        Classification = classification,
        Pattern = @"\b[0-9]{6}\b",
        CueWords = [cueWord],
        WindowSize = windowSize,
        Strategies = new List<IdentifierFilterStrategy>
        {
            new() { Strategy = "STATIC_REPLACE", StaticReplacement = "<" + classification + ">" }
        }
    };

    private static IList<Span> Filter(PhileasPolicy policy, params (int Page, string Text)[] lines)
    {
        var extractor = new StubTextExtractor(
            lines.Select(line => new PdfLine(line.Page, line.Text, BoxesFor(line.Text))).ToList());
        var sample = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Resources", "sample.pdf"));

        return new PdfFilterService(new FilterService(), extractor)
            .Filter(policy, "ctx", sample, MimeType.ApplicationPdf).Spans;
    }

    private static IList<Span> Filter(params (int Page, string Text)[] lines) =>
        Filter(new PhileasPolicy
        {
            Identifiers = new PolicyIdentifiers
            {
                CustomIdentifiers = new List<Identifier> { Identifier("control", "Control number") }
            }
        }, lines);

    private static List<string> Found(params (int Page, string Text)[] lines) =>
        Filter(lines).Select(span => span.Text).ToList();

    [Fact]
    public void ALabelOnTheLineAboveCounts()
    {
        Assert.Equal(["123456"], Found((1, "Control number"), (1, "123456")));
    }

    [Fact]
    public void ACueWordAcrossALineBreakCounts()
    {
        Assert.Equal(["123456"], Found((1, "Control"), (1, "number 123456")));
    }

    [Fact]
    public void ALabelOnTheLineBelowDoesNotCount()
    {
        Assert.Empty(Found((1, "123456"), (1, "Control number")));
    }

    [Fact]
    public void TheWindowCountsTokensAcrossLines()
    {
        // The cue word's two words, and three on the line between.
        Assert.Equal(["123456"], Found((1, "Control number"), (1, "of this form"), (1, "123456")));

        var policy = new PhileasPolicy
        {
            Identifiers = new PolicyIdentifiers
            {
                CustomIdentifiers = new List<Identifier> { Identifier("control", "Control number", 4) }
            }
        };
        Assert.Empty(Filter(policy, (1, "Control number"), (1, "of this form"), (1, "123456")));
    }

    [Fact]
    public void ALabelOnThePageBeforeDoesNotCount()
    {
        Assert.Empty(Found((1, "Control number"), (2, "123456")));
    }

    [Fact]
    public void TheNearerCueWordOnAnotherLineWins()
    {
        var policy = new PhileasPolicy
        {
            Identifiers = new PolicyIdentifiers
            {
                CustomIdentifiers = new List<Identifier>
                {
                    Identifier("control", "Control"),
                    Identifier("order", "Order")
                }
            }
        };

        Assert.Equal(["order"],
            Filter(policy, (1, "Control"), (1, "Order"), (1, "123456")).Select(span => span.Classification));
        Assert.Equal(["control"],
            Filter(policy, (1, "Order"), (1, "Control"), (1, "123456")).Select(span => span.Classification));
    }

    // The filters with cue words of their own (#216, #217) find them across lines too, and not across pages.
    [Theory]
    [InlineData("MRN:", "00482913", "medical-record-number")]
    [InlineData("Member ID", "XYZ123456789", "health-plan-member-id")]
    [InlineData("Serial No.", "4X2-0091", "device-identifier")]
    public void AFilterWithItsOwnCueWordsFindsOneOnTheLineBefore(string label, string value, string type)
    {
        var policy = new PhileasPolicy
        {
            Identifiers = new PolicyIdentifiers
            {
                MedicalRecordNumber = new(), HealthPlanMemberId = new(), DeviceIdentifier = new()
            }
        };

        var span = Assert.Single(Filter(policy, (1, label), (1, value)));

        Assert.Equal(value, span.Text);
        Assert.Equal(type, span.FilterType.GetFilterTypeName());
        Assert.Empty(Filter(policy, (1, label), (2, value)));
    }
}
