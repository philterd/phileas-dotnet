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
using Phileas.Services.Pdf;
using SkiaSharp;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using Xunit;
using PdfConfig = Phileas.Policy.Pdf;
using PhileasPolicy = Phileas.Policy.Policy;
using PolicyIdentifiers = Phileas.Policy.Identifiers;

namespace Phileas.Tests.Pdfs;

/// <summary>
///     An SSN written one digit to a box, as in the comb fields on Form 1040, is redacted. Each digit is
///     extracted as a word of its own, so the line reads <c>5 1 2 4 8 7 3 2 9</c>.
/// </summary>
[Collection("Pdf")]
public class PdfCombFieldTests
{
    private const double FirstBox = 400;
    private const double BoxWidth = 14.4;

    /// <summary>A page with Form 1040's SSN label and an SSN drawn one digit to a 14.4 pt box below it.</summary>
    private static byte[] CombFieldPdf(string digits)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(612, 792);
        page.AddText("Your social security number", 8, new PdfPoint(FirstBox, 712), font);
        for (var i = 0; i < digits.Length; i++)
            page.AddText(digits[i].ToString(), 10, new PdfPoint(FirstBox + 4 + i * BoxWidth, 700), font);
        return builder.Build();
    }

    private static PhileasPolicy Policy() => new()
    {
        Name = "1040",
        Identifiers = new PolicyIdentifiers { Ssn = new Ssn(), Itin = new Itin() }
    };

    [Theory]
    [InlineData("512487329", FilterType.Ssn)]
    [InlineData("912701234", FilterType.Itin)]
    public void AnIdentifierOneDigitToABoxIsRedactedAcrossItsBoxes(string digits, FilterType type)
    {
        var pdf = CombFieldPdf(digits);
        var spaced = string.Join(' ', digits.ToCharArray());
        Assert.Contains(new PdfTextExtractor().GetLines(pdf), line => line.Text == spaced);

        var result = new PdfFilterService().Filter(Policy(), "default", pdf, MimeType.ApplicationPdf);

        var span = Assert.Single(result.Spans);
        Assert.Equal(type, span.FilterType);
        Assert.Equal(spaced, span.Text);
        Assert.InRange(span.LowerLeftX, FirstBox, FirstBox + BoxWidth);
        Assert.InRange(span.UpperRightX, FirstBox + 8 * BoxWidth, FirstBox + 9 * BoxWidth);
        Assert.True(span.UpperRightY > span.LowerLeftY);
    }

    // Draws each piece at its position, checks the text and the spans, and checks that nothing is left visible: only
    // the values are on the page, so any pixel that is neither white nor the red of the boxes is part of one.
    private static void AssertEachValueIsCovered(IEnumerable<(string Text, double X, double Y, double Size)> pieces,
        params (string Text, FilterType Type)[] expected)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(612, 792);
        foreach (var (text, x, y, size) in pieces)
            page.AddText(text, size, new PdfPoint(x, y), font);
        var pdf = builder.Build();

        Assert.Equal(string.Join(' ', expected.Select(value => value.Text)),
            Assert.Single(new PdfTextExtractor().GetLines(pdf)).Text);

        var result = new PdfFilterService().Filter(Policy(), "default", pdf, MimeType.ApplicationPdf);
        Assert.Equal(expected, result.Spans.OrderBy(span => span.CharacterStart).Select(span => (span.Text, span.FilterType)));

        using var redacted = PdfRedactor.RenderPage(pdf, 1, (612, 792), result.Spans, [],
            new PdfConfig { RedactionColor = "red" });
        for (var y = 0; y < redacted.Height; y++)
            for (var x = 0; x < redacted.Width; x++)
            {
                var pixel = redacted.GetPixel(x, y);
                Assert.True(pixel == SKColors.Red || pixel == SKColors.White, $"part of a value is visible at {x}, {y}");
            }
    }

    // Issue #314. As on Form 1040's dependents table: 11.85 pt between boxes and 13.6 pt between fields.
    [Fact]
    public void IdentifiersSideBySideAreEachRedacted()
    {
        (string Text, FilterType Type)[] values =
        [
            ("5 1 2 4 8 7 3 2 9", FilterType.Ssn), ("2 1 7 4 5 6 8 0 3", FilterType.Ssn),
            ("9 1 2 7 0 1 2 3 4", FilterType.Itin), ("4 0 3 6 1 7 7 7 2", FilterType.Ssn)
        ];

        AssertEachValueIsCovered(values.SelectMany((value, field) => value.Text.Split(' ').Select((digit, box) =>
            (digit, 100 + field * (8 * 11.85 + 13.6) + box * 11.85, 700.0, 8.0))), values);
    }

    // Issue #321. The positions are those of line 6f on Form W-7, which prints the en dashes in 7 pt and slightly higher.
    [Fact]
    public void AnItinWithPrintedEnDashesBetweenItsBoxesIsRedacted()
    {
        const string itin = "9 1 2 \u2013 7 0 \u2013 1 2 3 4";
        double[] positions = [251.8, 265.4, 279.0, 291.1, 302.0, 315.2, 327.1, 338.3, 352.1, 365.9, 379.7];

        AssertEachValueIsCovered(itin.Split(' ').Zip(positions, (text, x) =>
            text == "\u2013" ? (text, x, 700.8, 7.0) : (text, x, 700.0, 8.0)), (itin, FilterType.Itin));
    }
}
