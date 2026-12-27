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

using System.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Util;

namespace Phileas.Services.Pdf;

/// <summary>
///     Extracts positioned text from a PDF using PdfPig. Words are grouped into visual lines by their
///     baseline, and each character of a line keeps a reference to its source glyph so a detected span
///     can be mapped back to a bounding box on the page. Text that runs up, down, or upside down on the
///     displayed page is read along its own direction, apart from the upright text around it.
/// </summary>
public sealed class PdfTextExtractor : ITextExtractor
{
    /// <inheritdoc />
    public IReadOnlyList<PdfLine> GetLines(byte[] document)
    {
        var lines = new List<PdfLine>();

        using var pdf = PdfDocument.Open(document);
        foreach (var page in pdf.GetPages())
        {
            // PdfPig finds words, and GroupIntoLines lines, in text that reads left to right, so the letters that
            // run each way are turned to read that way, and their boxes are turned back onto the page.
            foreach (var (direction, letters) in LettersByDirection(page.Letters))
            {
                var upright = LevelBaselines(letters.Select(l => TurnUpright(l, direction)).ToList());
                var words = DefaultWordExtractor.Instance.GetWords(upright).Where(w => w.Letters.Count > 0).ToList();
                foreach (var lineWords in GroupIntoLines(words))
                    lines.Add(BuildLine(page.Number, lineWords, direction));
            }
        }

        return lines;
    }

    /// <summary>
    ///     Groups letters by the direction they run on the displayed page, to the nearest quarter turn: 0, then 90,
    ///     180, and 270 degrees counterclockwise. A letter with no width has no direction of its own, so it goes with
    ///     the letter drawn before it.
    /// </summary>
    private static SortedDictionary<int, List<Letter>> LettersByDirection(IEnumerable<Letter> letters)
    {
        var groups = new SortedDictionary<int, List<Letter>>();
        var direction = 0;
        foreach (var letter in letters)
        {
            var across = letter.EndBaseLine.X - letter.StartBaseLine.X;
            var up = letter.EndBaseLine.Y - letter.StartBaseLine.Y;
            if (across != 0 || up != 0)
                direction = Math.Abs(across) >= Math.Abs(up) ? across > 0 ? 0 : 180 : up > 0 ? 90 : 270;

            if (!groups.TryGetValue(direction, out var group))
                groups[direction] = group = new List<Letter>();
            group.Add(letter);
        }

        return groups;
    }

    /// <summary>
    ///     Turns a letter that runs in <paramref name="direction" /> clockwise about the page's origin, so it reads left
    ///     to right.
    /// </summary>
    private static Letter TurnUpright(Letter letter, int direction)
    {
        if (direction == 0)
            return letter;

        PdfPoint Turn(PdfPoint point) => direction switch
        {
            90 => new PdfPoint(point.Y, -point.X),
            180 => new PdfPoint(-point.X, -point.Y),
            _ => new PdfPoint(-point.Y, point.X)
        };
        PdfRectangle TurnBox(PdfRectangle box) =>
            new(Turn(box.TopLeft), Turn(box.TopRight), Turn(box.BottomLeft), Turn(box.BottomRight));

        return new Letter(letter.Value, TurnBox(letter.BoundingBox), TurnBox(letter.GlyphRectangleLoose),
            Turn(letter.StartBaseLine), Turn(letter.EndBaseLine), letter.Width, letter.FontSize, letter.FontDetails,
            letter.RenderingMode, letter.StrokeColor, letter.FillColor, letter.PointSize, letter.TextSequence);
    }

    /// <summary>
    ///     The steepest slope <see cref="LevelBaselines" /> takes for the rounding of a rotation matrix. Text that slopes
    ///     this much drifts by 0.15 points across a page 1,000 points wide. It is not a round number, since the letters of
    ///     a line that slopes by exactly the limit would fall on both sides of it.
    /// </summary>
    private const double MaxRoundingSlope = 0.00015;

    /// <summary>How far, in points, a letter's baseline can be from the end of the last letter's and still continue it.</summary>
    private const double BaselineTolerance = 0.01;

    /// <summary>
    ///     Puts each run of letters that slopes only by the rounding of its rotation matrix on one baseline. PdfPig sorts
    ///     letters by their exact baseline before their position along it, so text that rose by any amount was read last
    ///     letter first and split into single letters. Letters that are exactly level are left as they are, however
    ///     close their baselines: text is often drawn twice with a slight offset, for bold or a shadow, and putting both
    ///     copies on one baseline would interleave their letters.
    /// </summary>
    private static List<Letter> LevelBaselines(List<Letter> letters)
    {
        var levelled = new List<Letter>(letters.Count);
        Letter? previous = null; // the last letter of the current run, before it was levelled
        var baseline = 0.0;
        foreach (var letter in letters)
        {
            var start = letter.StartBaseLine;
            var end = letter.EndBaseLine;
            var continues = previous != null && start.X >= previous.StartBaseLine.X &&
                            Math.Abs(start.Y - previous.EndBaseLine.Y) <= BaselineTolerance;
            var slopes = end.Y != start.Y && Math.Abs(end.Y - start.Y) <= Math.Abs(end.X - start.X) * MaxRoundingSlope;
            // A letter with no width has no slope of its own, so it goes with the run it is in.
            if (!slopes && !(continues && start.Equals(end)))
            {
                previous = null;
                levelled.Add(letter);
                continue;
            }

            if (!continues)
                baseline = start.Y;
            previous = letter;
            // PdfPig takes a letter with no width to run the way its box is turned, so it is given a width.
            var endX = Math.Max(end.X, start.X + 0.001);
            levelled.Add(new Letter(letter.Value, letter.BoundingBox, letter.GlyphRectangleLoose,
                new PdfPoint(start.X, baseline), new PdfPoint(endX, baseline), letter.Width, letter.FontSize,
                letter.FontDetails, letter.RenderingMode, letter.StrokeColor, letter.FillColor, letter.PointSize,
                letter.TextSequence));
        }

        return levelled;
    }

    /// <summary>Turns the box of a letter turned by <see cref="TurnUpright" /> back to where the letter is on the page.</summary>
    private static CharBox TurnBack(CharBox box, int direction) => direction switch
    {
        90 => new CharBox(-box.Top, box.Left, -box.Bottom, box.Right),
        180 => new CharBox(-box.Right, -box.Top, -box.Left, -box.Bottom),
        270 => new CharBox(box.Bottom, -box.Right, box.Top, -box.Left),
        _ => box
    };

    /// <summary>The baseline Y (PDF user space) of a word, used to cluster words into visual lines.</summary>
    private static double Baseline(Word word) => word.Letters[0].StartBaseLine.Y;

    /// <summary>
    ///     Groups words into visual lines by clustering on baseline. Words are processed top-to-bottom; a
    ///     word starts a new line when its baseline drops more than a tolerance below the current line's
    ///     baseline. Each line is then ordered left-to-right.
    /// </summary>
    private static List<List<Word>> GroupIntoLines(List<Word> words)
    {
        var ordered = words.OrderByDescending(Baseline).ToList();

        var lines = new List<List<Word>>();
        List<Word>? current = null;
        var currentBaseline = double.NaN;

        foreach (var word in ordered)
        {
            var baseline = Baseline(word);
            var tolerance = Math.Max(2.0, word.BoundingBox.Height * 0.4);

            if (current == null || Math.Abs(baseline - currentBaseline) > tolerance)
            {
                current = new List<Word>();
                lines.Add(current);
                currentBaseline = baseline;
            }

            current.Add(word);
        }

        foreach (var line in lines)
            line.Sort((a, b) => a.BoundingBox.Left.CompareTo(b.BoundingBox.Left));

        return lines;
    }

    /// <summary>
    ///     Builds a <see cref="PdfLine" /> from the words of a single visual line, whose letters were turned upright from
    ///     <paramref name="direction" />.
    /// </summary>
    private static PdfLine BuildLine(int pageNumber, List<Word> lineWords, int direction)
    {
        var text = new StringBuilder();
        var charBoxes = new List<CharBox?>();

        for (var w = 0; w < lineWords.Count; w++)
        {
            if (w > 0)
            {
                // Words are separated by a single space that has no glyph of its own.
                text.Append(' ');
                charBoxes.Add(null);
            }

            foreach (var letter in lineWords[w].Letters)
            {
                var value = letter.Value ?? string.Empty;
                text.Append(value);
                var charBox = TurnBack(BoxOf(letter), direction);
                for (var c = 0; c < value.Length; c++)
                    charBoxes.Add(charBox);
            }
        }

        return new PdfLine(pageNumber, text.ToString(), charBoxes) { TextDirection = direction };
    }

    /// <summary>
    ///     The box of a letter. PdfPig measures a glyph's height from its outline, so a letter in a font that
    ///     isn't embedded, as form fields' fonts often aren't, comes back as a line along its baseline. The
    ///     redactor skips a box with no height, which left that text readable in the output. For such a
    ///     horizontal letter the box runs from a quarter of the font size below the baseline to the full font
    ///     size above it, which holds any Latin glyph's descender and ascender.
    /// </summary>
    internal static CharBox BoxOf(Letter letter)
    {
        var box = letter.BoundingBox;
        if (box.Height > 0 || letter.PointSize <= 0 || letter.TextOrientation != TextOrientation.Horizontal)
            return new CharBox(box.Left, box.Bottom, box.Right, box.Top);

        var baseline = letter.StartBaseLine.Y;
        return new CharBox(box.Left, baseline - letter.PointSize / 4, box.Right, baseline + letter.PointSize);
    }
}
