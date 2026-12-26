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
    // Enough to tell a replacement's glyphs from the same glyphs upside down.
    private const int ReplacementDpi = 288;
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

    [Theory]
    [MemberData(nameof(Turns))]
    public void TheReplacementIsTheRightWayUpAndInsideTheBox(int pageRotation, int turn, bool offsetCrop)
    {
        var (withText, boxOnly) = RenderWithAndWithoutReplacement(pageRotation, turn, offsetCrop);
        var (upright, _) = RenderWithAndWithoutReplacement(0, 0, offsetCrop);
        using var _1 = withText;
        using var _2 = boxOnly;
        using var _3 = upright;

        var (text, box) = (withText.Pixels, boxOnly.Pixels);
        Assert.NotEqual(box, text);
        Assert.Equal(0, text.Where((pixel, i) => pixel != box[i] && box[i] != SKColors.Black).Count());

        // Seen along the text, the replacement looks as it does on upright text, and not as that does upside down.
        var crop = offsetCrop ? OffsetCrop : WholePage;
        var start = Width("SSN ");
        var length = Width(Value);
        // The box's middle, across the text, is about half the height of a digit above the baseline.
        const double middle = FontSize * 0.35;

        double Difference(bool upsideDown, double shiftAlong, double shiftUp)
        {
            var total = 0.0;
            for (var along = 0.0; along <= length; along += 0.5)
                for (var up = -5.0; up <= 5; up += 0.5)
                {
                    var (a, u) = upsideDown ? (length - along, -up) : (along, up);
                    total += Math.Abs(
                        Luminance(withText, crop, pageRotation, turn, start + along, middle + up, ReplacementDpi) -
                        Luminance(upright, crop, 0, 0, start + a + shiftAlong, middle + u + shiftUp, ReplacementDpi));
                }

            return total;
        }

        // A box's edges are rounded to whole pixels, which can move its middle, so the best fit nearby is used.
        double BestFit(bool upsideDown)
        {
            var shifts = new[] { -0.5, -0.25, 0, 0.25, 0.5 };
            return shifts.SelectMany(a => shifts.Select(u => Difference(upsideDown, a, u))).Min();
        }

        var (same, turnedOver) = (BestFit(false), BestFit(true));
        Assert.True(same < turnedOver / 2, $"difference from upright {same}, from upside down {turnedOver}");
    }

    /// <summary>The page redacted with a replacement and with only the box, before any JPEG compression.</summary>
    private static (SKBitmap WithText, SKBitmap BoxOnly) RenderWithAndWithoutReplacement(int pageRotation, int turn,
        bool offsetCrop)
    {
        var crop = offsetCrop ? OffsetCrop : WholePage;
        var pdf = TurnedTextPdf(crop, pageRotation, turn, $"SSN {Value} kept");
        var spans = Filter(pdf).Spans;
        Assert.Single(spans);
        var (width, height) = (crop[2] - crop[0], crop[3] - crop[1]);
        var size = pageRotation is 90 or 270 ? (height, width) : (width, height);

        // Yellow, so that a replacement running off the box would show on the white page.
        SKBitmap Render(bool showReplacement) => PdfRedactor.RenderPage(pdf, 1, size, spans, [],
            new PdfConfig { Dpi = ReplacementDpi, ShowReplacement = showReplacement, ReplacementFontColor = "yellow" });
        return (Render(true), Render(false));
    }

    public static TheoryData<int, double> NearQuarterTurns()
    {
        // The first is the rounding error of a single-precision quarter turn.
        var data = new TheoryData<int, double>();
        foreach (var turn in QuarterTurns)
            foreach (var skew in new[] { 0.000000044, -0.000000044, 0.00001, -0.00001, 0.0001, -0.0001 })
                data.Add(turn, skew);
        return data;
    }

    [Theory]
    [MemberData(nameof(NearQuarterTurns))]
    public void AValueSlightlyOffAQuarterTurnIsCovered(int turn, double skew)
    {
        var (cos, sin) = CosSin(turn);
        string N(double value) => value.ToString("0.#########", CultureInfo.InvariantCulture);
        var a = cos - skew * sin;
        var b = sin + skew * cos;
        var sentence = $"SSN {Value} kept";
        var pdf = PdfWithContent(WholePage, 0,
            $"BT /F1 {FontSize} Tf {N(a)} {N(b)} {N(-b)} {N(a)} {OriginX} {OriginY} Tm ({sentence}) Tj ET");

        var line = Assert.Single(new PdfTextExtractor().GetLines(pdf));
        Assert.Equal((turn, sentence), (line.TextDirection, line.Text));

        var result = Filter(pdf);
        Assert.Equal(Value, Assert.Single(result.Spans).Text);
        using var page = OnlyPage(result);
        Assert.Equal(1.0, DarkFraction(page, WholePage, 0, turn, sentence, Value));
        foreach (var word in new[] { "SSN", "kept" })
            Assert.InRange(DarkFraction(page, WholePage, 0, turn, sentence, word), 0.01, 0.5);
    }

    [Theory]
    [InlineData("1 0 0 1", 0.1)]
    [InlineData("1 0 0 1", 0.005)]
    [InlineData("1 0.00001 -0.00001 1", 0.1)]
    [InlineData("1 0.00001 -0.00001 1", 0.005)]
    public void TextDrawnTwiceIsNotInterleaved(string matrix, double offset)
    {
        // As simulated bold and shadows are drawn, with the copies' baselines as little as a rounding apart.
        var second = (700 - offset).ToString(CultureInfo.InvariantCulture);
        var content = $"BT /F1 {FontSize} Tf {matrix} 72 700 Tm ({Value}) Tj {matrix} 72.2 {second} Tm ({Value}) Tj ET";

        var line = Assert.Single(new PdfTextExtractor().GetLines(PdfWithContent(WholePage, 0, content)));

        Assert.Equal($"{Value} {Value}", line.Text);
    }

    [Fact]
    public void ALetterWithNoWidthStaysInALineSlightlyOffAQuarterTurn()
    {
        var content = $"BT /F1 {FontSize} Tf -0.00001 1 -1 -0.00001 {OriginX} {OriginY} Tm (12) Tj 0 Tz (3) Tj 100 Tz (45) Tj ET";

        var line = Assert.Single(new PdfTextExtractor().GetLines(PdfWithContent(WholePage, 0, content)));

        Assert.Equal((90, "12345"), (line.TextDirection, line.Text));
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
    private static double Luminance(SKBitmap page, double[] crop, int pageRotation, int turn, double along, double up,
        int dpi = Dpi)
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

        var pixel = page.GetPixel((int)Math.Round(shownX * dpi / 72), (int)Math.Round(shownY * dpi / 72));
        return 0.299 * pixel.Red + 0.587 * pixel.Green + 0.114 * pixel.Blue;
    }
}
