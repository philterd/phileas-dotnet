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
using PDFtoImage;
using Phileas.Model;
using SkiaSharp;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Writer;
using BoundingBoxModel = Phileas.Policy.BoundingBox;
using PdfConfig = Phileas.Policy.Pdf;

namespace Phileas.Services.Pdf;

/// <summary>
///     Renders each PDF page to a raster image, burns redaction rectangles (and optional replacement
///     text) over the detected spans and graphical bounding boxes, and reassembles the pages into an
///     image-only PDF or a ZIP of per-page images. A rasterized page has no recoverable text layer. With
///     <c>preserveUnredactedPages</c>, a page with nothing to redact is copied into a PDF output unchanged
///     instead. Mirrors the Java <c>PdfRedactor</c>.
/// </summary>
public sealed class PdfRedactor
{
    /// <summary>
    ///     Redacts the document. Spans must already carry their page number and PDF-user-space coordinates.
    /// </summary>
    /// <param name="document">The source PDF bytes.</param>
    /// <param name="spans">The detected spans to redact.</param>
    /// <param name="pdf">The PDF redaction options.</param>
    /// <param name="boundingBoxes">Fixed graphical bounding boxes to redact.</param>
    /// <param name="outputMimeType">The desired output format.</param>
    /// <returns>The redacted document bytes (a PDF or a ZIP of images).</returns>
    public byte[] Process(byte[] document, IList<Span> spans, PdfConfig pdf,
        IList<BoundingBoxModel> boundingBoxes, MimeType outputMimeType)
    {
        return Process(document, spans, pdf, boundingBoxes, outputMimeType, pdf.PreserveUnredactedPages);
    }

    /// <summary>
    ///     Redacts the document, copying the pages that need no redaction unchanged when
    ///     <paramref name="preserveUnredactedPages" /> is set and the output is a PDF.
    ///     <para>
    ///         A page needs redaction when a span is on it, located or not (a span from an annotation or form
    ///         field has no box but its text is still on the page), or an enabled bounding box covers it. A span
    ///         whose page is not one of the document's pages leaves no page safe to copy, so every page is
    ///         rasterized. A page whose only redaction is a bounding box is rasterized too, since copying it would
    ///         leave the text under the box in the output's text layer; Phileas for Java does the same since
    ///         philterd/phileas#420. See philterd/phileas-dotnet#146.
    ///     </para>
    /// </summary>
    internal byte[] Process(byte[] document, IList<Span> spans, PdfConfig pdf,
        IList<BoundingBoxModel> boundingBoxes, MimeType outputMimeType, bool preserveUnredactedPages)
    {
        // Page dimensions (PDF user-space points) are needed to map coordinates and size output pages.
        var pageSizes = new List<(double Width, double Height)>();
        using (var pdfDocument = PdfDocument.Open(document))
        {
            foreach (var page in pdfDocument.GetPages())
                pageSizes.Add((page.Width, page.Height));
        }

        var pageNumbers = Enumerable.Range(1, pageSizes.Count).ToList();
        var toRasterize = preserveUnredactedPages && outputMimeType != MimeType.ImageJpeg
            ? PagesNeedingRedaction(spans, boundingBoxes, pageSizes.Count)
            : pageNumbers;

        var bitmaps = new List<SKBitmap>();
        try
        {
            foreach (var pageNumber in toRasterize)
                bitmaps.Add(RenderPage(document, pageNumber, pageSizes[pageNumber - 1], spans, boundingBoxes, pdf));

            if (outputMimeType == MimeType.ImageJpeg)
                return BuildImageArchive(bitmaps, pdf);

            if (toRasterize.Count == pageNumbers.Count)
                return BuildPdf(bitmaps, pageSizes, pdf);

            // With nothing to rasterize there is no rasterized document to copy from: Skia writes no
            // readable PDF for zero pages.
            var rasterized = toRasterize.Count == 0
                ? null
                : BuildPdf(bitmaps, toRasterize.Select(n => pageSizes[n - 1]).ToList(), pdf);
            return Assemble(document, rasterized, toRasterize, pageSizes.Count);
        }
        finally
        {
            foreach (var bitmap in bitmaps)
                bitmap.Dispose();
        }
    }

    /// <summary>The 1-based pages that have something to redact, in page order.</summary>
    internal static List<int> PagesNeedingRedaction(IEnumerable<Span> spans, IList<BoundingBoxModel> boundingBoxes,
        int pageCount)
    {
        var spanPages = spans.Select(s => s.PageNumber).ToHashSet();
        if (spanPages.Any(page => page < 1 || page > pageCount))
            return Enumerable.Range(1, pageCount).ToList();

        return Enumerable.Range(1, pageCount)
            .Where(page => spanPages.Contains(page) || BoxesForPage(boundingBoxes, page).Any())
            .ToList();
    }

    // Puts each page back in order: a rasterized page from rasterized (whose pages are toRasterize, in order),
    // and every other page copied from the source document unchanged, text layer and all.
    private static byte[] Assemble(byte[] source, byte[]? rasterized, List<int> toRasterize, int pageCount)
    {
        using var sourceDocument = PdfDocument.Open(source);
        using var rasterDocument = rasterized == null ? null : PdfDocument.Open(rasterized);
        var builder = new PdfDocumentBuilder();
        for (var page = 1; page <= pageCount; page++)
        {
            var rasterIndex = toRasterize.IndexOf(page);
            if (rasterIndex >= 0)
                builder.AddPage(rasterDocument!, rasterIndex + 1);
            else
                builder.AddPage(sourceDocument, page);
        }

        return builder.Build();
    }

    /// <summary>
    ///     Padding added to each side of a span's box, as a fraction of the box's height. The box is the union of
    ///     the glyph boxes PdfPig reports, and the rendered glyphs extend past it. Measured across Helvetica,
    ///     Helvetica-Bold, Times and Courier at 6 to 24 pt and 72 to 400 DPI, a word's glyphs extended at most 0.11
    ///     of its box's height beyond one device pixel. A single character's box can be much shorter than a word's:
    ///     at 0.2, the dot of a lone semicolon (24 pt Courier, 400 DPI) was left uncovered. See
    ///     philterd/phileas-dotnet#175.
    /// </summary>
    internal const float SpanPaddingFraction = 0.25f;

    // Renders one page and burns in the redaction boxes for its spans and bounding boxes.
    internal static SKBitmap RenderPage(byte[] document, int pageNumber, (double Width, double Height) pageSize,
        IList<Span> spans, IList<BoundingBoxModel> boundingBoxes, PdfConfig pdf)
    {
        var (widthPts, heightPts) = pageSize;

        var bitmap = Conversion.ToImage(document, page: pageNumber - 1,
            options: new RenderOptions(Dpi: pdf.Dpi));

        var scaleX = bitmap.Width / widthPts;
        var scaleY = bitmap.Height / heightPts;

        using (var canvas = new SKCanvas(bitmap))
        {
            foreach (var span in spans.Where(s => s.PageNumber == pageNumber))
            {
                var rect = ToPixelRect(span.LowerLeftX, span.LowerLeftY, span.UpperRightX,
                    span.UpperRightY, heightPts, scaleX, scaleY);
                // A span with no located box (e.g. one detected in an annotation or form field, whose
                // text isn't rendered into the image) has nothing to burn in, so skip it.
                if (rect.Width <= 0 || rect.Height <= 0)
                    continue;
                rect = PadSpanRect(rect, RunsVertically(span.TextDirection));
                // The bar uses the redacting strategy's color when set, else the policy-wide PDF color,
                // else black. A set-but-unrecognized color renders black (never left un-redacted).
                using var redactionPaint = new SKPaint
                    { Color = ParseColor(span.Color ?? pdf.RedactionColor, SKColors.Black), Style = SKPaintStyle.Fill };
                canvas.DrawRect(rect, redactionPaint);

                if (pdf.ShowReplacement && !string.IsNullOrEmpty(span.Replacement))
                    DrawReplacement(canvas, span.Replacement, rect, span.TextDirection, pdf, scaleY);
            }

            foreach (var box in BoxesForPage(boundingBoxes, pageNumber))
            {
                var rect = ToPixelRect(box.X, box.Y, box.X + box.W, box.Y + box.H,
                    heightPts, scaleX, scaleY);
                using var boxPaint = new SKPaint
                    { Color = ParseColor(box.Color ?? pdf.RedactionColor, SKColors.Black), Style = SKPaintStyle.Fill };
                canvas.DrawRect(rect, boxPaint);
            }
        }

        return bitmap;
    }

    /// <summary>
    ///     Whether a bounding box applies to a given 1-based page. A box's <see cref="BoundingBoxModel.Page" />
    ///     is normally the exact page it covers, but two values are open-ended so a single box can span pages
    ///     without knowing the page count up front: <c>0</c> covers <b>every</b> page, and a negative value
    ///     <c>-N</c> covers page <c>N</c> through the last page (so <c>-2</c> is "all but the first page").
    /// </summary>
    /// <summary>
    ///     The boxes to draw on a page, in the order to draw them.
    ///     <para>
    ///         A box switched off with <c>enabled: false</c> is not drawn, and boxes are ordered by
    ///         <c>priority</c> so a higher-priority box is drawn last and therefore lands on top of any
    ///         it overlaps. Both are declared by the schema for a bounding box and neither was read,
    ///         so a disabled box still covered the page. See philterd/phileas-dotnet#85.
    ///     </para>
    ///     <para>
    ///         The ordering is stable, so boxes sharing a priority keep the order the policy declared.
    ///     </para>
    /// </summary>
    internal static IEnumerable<BoundingBoxModel> BoxesForPage(IEnumerable<BoundingBoxModel> boxes,
        int pageNumber)
    {
        return boxes
            .Where(box => box.Enabled && BoxAppliesToPage(box, pageNumber))
            .OrderBy(box => box.Priority);
    }

    internal static bool BoxAppliesToPage(BoundingBoxModel box, int pageNumber) => box.Page switch
    {
        0 => true,                     // all pages
        < 0 => pageNumber >= -box.Page, // from page N to the last page
        _ => box.Page == pageNumber     // an exact page
    };

    /// <summary>Maps a PDF-user-space rectangle (bottom-left origin) to a pixel rectangle on the rasterized page (top-left origin).</summary>
    private static SKRect ToPixelRect(double lowerLeftX, double lowerLeftY, double upperRightX,
        double upperRightY, double pageHeightPts, double scaleX, double scaleY)
    {
        var left = (float)(lowerLeftX * scaleX);
        var right = (float)(upperRightX * scaleX);
        // PDF Y increases upward; image Y increases downward, so flip about the page height.
        var top = (float)((pageHeightPts - upperRightY) * scaleY);
        var bottom = (float)((pageHeightPts - lowerLeftY) * scaleY);
        return new SKRect(left, top, right, bottom);
    }

    /// <summary>Whether text in this direction (see <see cref="Span.TextDirection" />) runs up or down the page.</summary>
    private static bool RunsVertically(int textDirection) => textDirection is 90 or 270;

    /// <summary>
    ///     Grows a span's pixel rectangle so it covers the rendered glyphs: by <see cref="SpanPaddingFraction" />
    ///     of its height plus one device pixel for anti-aliasing on every side, with each edge then rounded
    ///     outward to a whole pixel, since an unantialiased fill leaves a pixel unpainted when its centre falls
    ///     outside the rectangle. The height is measured across the text, so over text that runs up or down the page
    ///     (<paramref name="vertical" />) it is the rectangle's width.
    /// </summary>
    internal static SKRect PadSpanRect(SKRect rect, bool vertical = false)
    {
        var padding = (vertical ? rect.Width : rect.Height) * SpanPaddingFraction + 1f;
        return new SKRect(
            MathF.Floor(rect.Left - padding),
            MathF.Floor(rect.Top - padding),
            MathF.Ceiling(rect.Right + padding),
            MathF.Ceiling(rect.Bottom + padding));
    }

    private byte[] BuildPdf(List<SKBitmap> bitmaps, List<(double Width, double Height)> pageSizes, PdfConfig pdf)
    {
        using var stream = new MemoryStream();
        var metadata = new SKDocumentPdfMetadata
        {
            RasterDpi = pdf.Dpi,
            EncodingQuality = ToEncodingQuality(pdf.CompressionQuality)
        };

        using (var document = SKDocument.CreatePdf(stream, metadata))
        {
            for (var i = 0; i < bitmaps.Count; i++)
            {
                var (widthPts, heightPts) = pageSizes[i];
                var outWidth = (float)(widthPts * pdf.Scale);
                var outHeight = (float)(heightPts * pdf.Scale);

                var canvas = document.BeginPage(outWidth, outHeight);
                canvas.DrawBitmap(bitmaps[i], new SKRect(0, 0, outWidth, outHeight));
                document.EndPage();
            }

            document.Close();
        }

        return stream.ToArray();
    }

    private static byte[] BuildImageArchive(List<SKBitmap> bitmaps, PdfConfig pdf)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            for (var i = 0; i < bitmaps.Count; i++)
            {
                var entry = archive.CreateEntry($"page-{i}.jpeg", CompressionLevel.Optimal);
                using var entryStream = entry.Open();
                using var data = bitmaps[i].Encode(SKEncodedImageFormat.Jpeg, ToEncodingQuality(pdf.CompressionQuality));
                data.SaveTo(entryStream);
            }
        }

        return stream.ToArray();
    }

    // Writes the replacement in the middle of the box, running the way the text under it does.
    private static void DrawReplacement(SKCanvas canvas, string text, SKRect rect, int textDirection, PdfConfig pdf,
        double scaleY)
    {
        using var restore = new SKAutoCanvasRestore(canvas);
        // Skia turns clockwise for positive degrees.
        canvas.RotateDegrees(-textDirection, rect.MidX, rect.MidY);
        if (RunsVertically(textDirection))
            rect = SKRect.Create(rect.MidX - rect.Height / 2f, rect.MidY - rect.Width / 2f, rect.Height, rect.Width);

        var typeface = SKTypeface.FromFamilyName(MapFont(pdf.ReplacementFont)) ?? SKTypeface.Default;

        var maxSize = (float)(pdf.ReplacementMaxFontSize * scaleY);
        var size = Math.Min(maxSize, rect.Height * 0.8f);
        if (size < 1f)
            return;

        using var font = new SKFont(typeface, size);

        // Shrink the font until the text fits the rectangle's width.
        var width = font.MeasureText(text);
        while (width > rect.Width && font.Size > 1f)
        {
            font.Size *= 0.9f;
            width = font.MeasureText(text);
        }

        using var textPaint = new SKPaint
            { Color = ParseColor(pdf.ReplacementFontColor ?? "white", SKColors.White), IsAntialias = true };

        var metrics = font.Metrics;
        var x = rect.MidX - width / 2f;
        var y = rect.MidY - (metrics.Ascent + metrics.Descent) / 2f;
        canvas.DrawText(text, x, y, font, textPaint);
    }

    private static int ToEncodingQuality(float compressionQuality)
    {
        return Math.Clamp((int)(compressionQuality * 100), 1, 100);
    }

    /// <summary>
    ///     Resolves a policy color string to an <see cref="SKColor" />. Accepts the named colors black, white, red,
    ///     orange, yellow, green, blue, and gray (grey), or a 6-digit hex string matching <c>^#[0-9A-Fa-f]{6}$</c>. A
    ///     <see langword="null" />, empty, unrecognized, or malformed value resolves to <paramref name="fallback" />.
    /// </summary>
    internal static SKColor ParseColor(string? name, SKColor fallback)
    {
        var value = name?.Trim();
        if (string.IsNullOrEmpty(value))
            return fallback;

        switch (value.ToLowerInvariant())
        {
            case "black": return SKColors.Black;
            case "white": return SKColors.White;
            case "red": return SKColors.Red;
            case "orange": return SKColors.Orange;
            case "yellow": return SKColors.Yellow;
            case "green": return SKColors.Green;
            case "blue": return SKColors.Blue;
            case "gray":
            case "grey": return SKColors.Gray;
        }

        // 6-digit hex, e.g. "#ff8800". Anything else (short hex, bad digits, unknown name) falls back.
        if (value.Length == 7 && value[0] == '#'
            && byte.TryParse(value.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r)
            && byte.TryParse(value.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g)
            && byte.TryParse(value.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
            return new SKColor(r, g, b);

        return fallback;
    }

    private static string MapFont(string? font)
    {
        return (font?.Trim().ToLowerInvariant()) switch
        {
            "times" => "Times New Roman",
            "courier" => "Courier New",
            _ => "Helvetica"
        };
    }
}
