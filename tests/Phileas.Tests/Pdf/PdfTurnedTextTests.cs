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

using System.Globalization;
using System.IO.Compression;
using System.Text;
using Phileas.Model;
using Phileas.Policy.Filters;
using Phileas.Services.Pdf;
using SkiaSharp;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using Xunit;
using PdfConfig = Phileas.Policy.Pdf;
using PhileasPolicy = Phileas.Policy.Policy;
using PolicyConfig = Phileas.Policy.Config;
using PolicyIdentifiers = Phileas.Policy.Identifiers;

namespace Phileas.Tests.Pdfs;

/// <summary>
///     Text that is not upright on the displayed page, such as ordinary text on a page with <c>/Rotate 90</c> or a
///     label turned to run up the side of a form, is detected, and covered where it is drawn. Each page holds one
///     sentence that starts at the middle of the page, so it stays on the page whichever way it runs, with the page's
///     <c>/Rotate</c> and crop box varied. Modeled on Java's <c>PdfTurnedTextTest</c>. See
///     philterd/phileas-dotnet#247.
/// </summary>
[Collection("Pdf")]
public class PdfTurnedTextTests
{
    private const string Value = "123-45-6789";
    private const double FontSize = 12;
    private const int Dpi = 144;
    private const double OriginX = 306;
    private const double OriginY = 396;

    private static readonly int[] QuarterTurns = [0, 90, 180, 270];

    // Each crop box as its left, bottom, right, and top: the whole Letter page, and one that starts away from the
    // page's origin.
    private static readonly double[] WholePage = [0, 0, 612, 792];
    private static readonly double[] OffsetCrop = [100, 100, 512, 692];

    public static TheoryData<int, int, bool> Turns()
    {
        var data = new TheoryData<int, int, bool>();
        foreach (var offsetCrop in new[] { false, true })
            foreach (var pageRotation in QuarterTurns)
                foreach (var turn in QuarterTurns)
                    data.Add(pageRotation, turn, offsetCrop);
        return data;
    }

    [Theory]
    [MemberData(nameof(Turns))]
    public void AValueInTheMiddleOfALineIsCovered(int pageRotation, int turn, bool offsetCrop)
    {
        AssertRedactedWhereDrawn(pageRotation, turn, offsetCrop, $"SSN {Value} kept", Value, "SSN", "kept");
    }

    [Theory]
    [MemberData(nameof(Turns))]
    public void AValueAtTheEndOfALineIsCovered(int pageRotation, int turn, bool offsetCrop)
    {
        AssertRedactedWhereDrawn(pageRotation, turn, offsetCrop, $"Kept SSN {Value}", Value, "Kept", "SSN");
    }

    [Theory]
    [MemberData(nameof(Turns))]
    public void WordsPlacedByGapsInsteadOfSpacesAreCovered(int pageRotation, int turn, bool offsetCrop)
    {
        // Each gap is as wide as a space, so the words are drawn where the space characters would put them.
        AssertRedactedWhereDrawn(pageRotation, turn, offsetCrop, "SSN 123 45 6789 kept", "123 45 6789",
            ["SSN", "kept"], placeWords: true);
    }

    [Theory]
    [MemberData(nameof(Turns))]
    public void TheReplacementRunsAlongTheText(int pageRotation, int turn, bool offsetCrop)
    {
        var sentence = $"SSN {Value} kept";
        var crop = offsetCrop ? OffsetCrop : WholePage;
        var result = Filter(TurnedTextPdf(crop, pageRotation, turn, sentence), showReplacement: true);
        Assert.Equal(turn, (Assert.Single(result.Spans).TextDirection + pageRotation) % 360);

        using var page = OnlyPage(result);

        // The light pixels of the replacement's glyphs on the box spread along the text, not across it.
        var start = Width(sentence[..sentence.IndexOf(Value, StringComparison.Ordinal)]) + 1;
        var end = start + Width(Value) - 2;
        double minAlong = double.MaxValue, maxAlong = double.MinValue, minUp = double.MaxValue, maxUp = double.MinValue;
        for (var along = start; along <= end; along += 0.5)
            for (var up = -2.0; up <= 9; up += 0.5)
                if (Luminance(page, crop, pageRotation, turn, along, up) > 175)
                {
                    minAlong = Math.Min(minAlong, along);
                    maxAlong = Math.Max(maxAlong, along);
                    minUp = Math.Min(minUp, up);
                    maxUp = Math.Max(maxUp, up);
                }

        Assert.True(maxAlong > minAlong, "no replacement is drawn on the box");
        Assert.True(maxAlong - minAlong > 3 * (maxUp - minUp), "the replacement does not run along the text");
    }

    [Fact]
    public void EachLineIsReadAlongItsOwnDirection()
    {
        // The text running up the page starts below the upright lines and passes to the left of them, as a label
        // running up the side of a form does.
        var content = string.Join(' ', new[]
        {
            (Matrix: "1 0 0 1 72 700", Text: "Upright first"),
            (Matrix: "1 0 0 1 72 686", Text: "Upright second"),
            (Matrix: "0 1 -1 0 40 660", Text: "Running up first"),
            (Matrix: "0 1 -1 0 54 660", Text: "Running up second"),
            (Matrix: "-1 0 0 -1 306 396", Text: "Upside down first"),
            (Matrix: "-1 0 0 -1 306 410", Text: "Upside down second"),
            (Matrix: "0 -1 1 0 554 720", Text: "Running down first"),
            (Matrix: "0 -1 1 0 540 720", Text: "Running down second")
        }.Select(line => $"BT /F1 {FontSize} Tf {line.Matrix} Tm ({line.Text}) Tj ET"));

        var lines = new PdfTextExtractor().GetLines(PdfWithContent(WholePage, 0, content));

        Assert.Equal(
            [
                (0, "Upright first"), (0, "Upright second"),
                (90, "Running up first"), (90, "Running up second"),
                (180, "Upside down first"), (180, "Upside down second"),
                (270, "Running down first"), (270, "Running down second")
            ],
            lines.Select(line => (line.TextDirection, line.Text)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public void ALetterWithNoWidthStaysInItsLine(int turn)
    {
        // 0 Tz scales the letter to no width, so it has no direction of its own.
        var (cos, sin) = CosSin(turn);
        var content = $"BT /F1 {FontSize} Tf {cos} {sin} {-sin} {cos} {OriginX} {OriginY} Tm (12) Tj 0 Tz (3) Tj 100 Tz (45) Tj ET";

        var line = Assert.Single(new PdfTextExtractor().GetLines(PdfWithContent(WholePage, 0, content)));

        Assert.Equal((turn, "12345"), (line.TextDirection, line.Text));
    }

    private static void AssertRedactedWhereDrawn(int pageRotation, int turn, bool offsetCrop, string sentence,
        string value, params string[] kept)
    {
        AssertRedactedWhereDrawn(pageRotation, turn, offsetCrop, sentence, value, kept, placeWords: false);
    }

    private static void AssertRedactedWhereDrawn(int pageRotation, int turn, bool offsetCrop, string sentence,
        string value, string[] kept, bool placeWords)
    {
        var crop = offsetCrop ? OffsetCrop : WholePage;
        var result = Filter(TurnedTextPdf(crop, pageRotation, turn, sentence, placeWords));

        Assert.Equal(value, Assert.Single(result.Spans).Text);

        using var page = OnlyPage(result);
        Assert.Equal(1.0, DarkFraction(page, crop, pageRotation, turn, sentence, value));
        foreach (var word in kept)
            Assert.InRange(DarkFraction(page, crop, pageRotation, turn, sentence, word), 0.01, 0.5);
    }

    private static BinaryDocumentFilterResult Filter(byte[] pdf, bool showReplacement = false)
    {
        var policy = new PhileasPolicy
        {
            Name = "ssn",
            Identifiers = new PolicyIdentifiers { Ssn = new Ssn() },
            Config = new PolicyConfig { Pdf = new PdfConfig { Dpi = Dpi, ShowReplacement = showReplacement } }
        };
        return new PdfFilterService().Filter(policy, "default", pdf, MimeType.ImageJpeg);
    }

    private static SKBitmap OnlyPage(BinaryDocumentFilterResult result)
    {
        using var archive = new ZipArchive(new MemoryStream(result.Document), ZipArchiveMode.Read);
        using var entry = Assert.Single(archive.Entries).Open();
        using var image = new MemoryStream();
        entry.CopyTo(image);
        return SKBitmap.Decode(image.ToArray());
    }

    /// <summary>A Letter page holding <paramref name="sentence" /> turned counterclockwise by its text matrix.</summary>
    private static byte[] TurnedTextPdf(double[] crop, int pageRotation, int turn, string sentence,
        bool placeWords = false)
    {
        var (cos, sin) = CosSin(turn);
        var gap = (-Width(" ") / FontSize * 1000).ToString(CultureInfo.InvariantCulture);
        var show = placeWords ? $"[({sentence.Replace(" ", $") {gap} (")})] TJ" : $"({sentence}) Tj";
        return PdfWithContent(crop, pageRotation,
            $"BT /F1 {FontSize} Tf {cos} {sin} {-sin} {cos} {OriginX} {OriginY} Tm {show} ET");
    }

    /// <summary>
    ///     A Letter page with the given crop box and rotation. PdfPig's writer can't set either, or turn text, so the
    ///     PDF is written by hand.
    /// </summary>
    private static byte[] PdfWithContent(double[] crop, int pageRotation, string content)
    {
        var objects = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /CropBox [{string.Join(' ', crop)}] " +
            $"/Rotate {pageRotation} /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"
        };

        using var stream = new MemoryStream();
        void W(string s) => stream.Write(Encoding.ASCII.GetBytes(s));
        W("%PDF-1.7\n");
        var offsets = new long[objects.Length];
        for (var i = 0; i < objects.Length; i++)
        {
            offsets[i] = stream.Position;
            W($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }

        var xref = stream.Position;
        W($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
            W($"{offset:D10} 00000 n \n");
        W($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF");
        return stream.ToArray();
    }

    private static (int Cos, int Sin) CosSin(int turn) => turn switch
    {
        90 => (0, 1),
        180 => (-1, 0),
        270 => (0, -1),
        _ => (1, 0)
    };

    private static double Width(string text)
    {
        var metrics = Standard14.GetAdobeFontMetrics(Standard14Font.Helvetica).CharacterMetrics;
        string Name(char c) => c switch
        {
            ' ' => "space",
            '-' => "hyphen",
            >= '0' and <= '9' => new[] { "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine" }[c - '0'],
            _ => c.ToString()
        };
        return text.Sum(c => metrics[Name(c)].Width.X) / 1000 * FontSize;
    }

    /// <summary>
    ///     The share of points sampled over <paramref name="part" /> of the sentence that are dark on the rendered page.
    ///     They run along its baseline from 1 pt after its start to 1 pt before its end, and from a fifth of the font
    ///     size above the baseline to three fifths, where its glyphs are.
    /// </summary>
    private static double DarkFraction(SKBitmap page, double[] crop, int pageRotation, int turn, string sentence,
        string part)
    {
        var start = Width(sentence[..sentence.IndexOf(part, StringComparison.Ordinal)]) + 1;
        var end = start + Width(part) - 2;

        int dark = 0, sampled = 0;
        for (var along = start; along <= end; along += 0.5)
            for (var up = FontSize / 5; up <= FontSize * 3 / 5; up += 0.5)
            {
                sampled++;
                if (Luminance(page, crop, pageRotation, turn, along, up) < 80)
                    dark++;
            }

        return (double)dark / sampled;
    }

    /// <summary>The luminance, on the rendered page, of a point along the sentence's baseline and up from it.</summary>
    private static double Luminance(SKBitmap page, double[] crop, int pageRotation, int turn, double along, double up)
    {
        var (cos, sin) = CosSin(turn);
        // From the crop box's lower left, in the page's user space.
        var x = OriginX + along * cos - up * sin - crop[0];
        var y = OriginY + along * sin + up * cos - crop[1];
        var width = crop[2] - crop[0];
        var height = crop[3] - crop[1];
        // From the top left of the page as it is displayed.
        var (shownX, shownY) = pageRotation switch
        {
            90 => (y, x),
            180 => (width - x, y),
            270 => (height - y, width - x),
            _ => (x, height - y)
        };

        var pixel = page.GetPixel((int)Math.Round(shownX * Dpi / 72), (int)Math.Round(shownY * Dpi / 72));
        return 0.299 * pixel.Red + 0.587 * pixel.Green + 0.114 * pixel.Blue;
    }
}
