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
using System.Text.RegularExpressions;
using Phileas.Model;

namespace Phileas.Services.Email;

/// <summary>Detection and replacement over one email field. Mirrors the Java <c>EmailFields</c>.</summary>
internal static class EmailFields
{
    // A reference to a part of the message, such as an inline image. Its Content-ID is kept in the part's own
    // headers, so a value found in it is left alone rather than breaking the reference.
    private static readonly Regex ContentIdReference = new(@"cid:[^\s""'<>()]+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexDefaults.MatchTimeout);

    /// <summary>
    ///     Finds the spans in HTML, as Philter Desktop does: once in the markup, which reaches attribute values such
    ///     as a <c>mailto:</c> link, and once in the visible text, which reaches a value split by tags or written
    ///     with character references. Visible-text spans are mapped back to the markup, and overlapping spans are
    ///     merged. A value inside a <c>cid:</c> reference is left alone, since it names a part of the message.
    /// </summary>
    /// <returns>Non-overlapping spans with offsets into the markup, in order.</returns>
    public static List<Span> DetectHtml(string html, Func<string, IEnumerable<Span>> detect)
    {
        var spans = new List<Span>();

        var references = ContentIdReference.Matches(html).Select(m => (m.Index, End: m.Index + m.Length)).ToList();

        foreach (var span in detect(html))
            if (IsWithin(span, html.Length) && !references.Any(r => span.CharacterStart >= r.Index && span.CharacterEnd <= r.End))
                spans.Add(span.Copy());

        var visible = HtmlText.Of(html);
        if (visible.Text.Length > 0 && visible.Text != html)
        {
            foreach (var span in detect(visible.Text))
            {
                if (!IsWithin(span, visible.Text.Length))
                    continue;
                var mapped = span.Copy();
                mapped.CharacterStart = visible.RawStart(span.CharacterStart);
                mapped.CharacterEnd = visible.RawEnd(span.CharacterEnd);
                mapped.Text = html.Substring(mapped.CharacterStart, mapped.CharacterEnd - mapped.CharacterStart);
                spans.Add(mapped);
            }
        }

        return Merge(spans, html);
    }

    /// <summary>
    ///     Replaces non-overlapping spans in text, using <paramref name="fallbackReplacement" /> for a span with no
    ///     replacement.
    /// </summary>
    public static string Replace(string text, IReadOnlyList<Span> spans, string fallbackReplacement)
    {
        var output = new StringBuilder(text.Length);
        var copiedTo = 0;

        foreach (var span in spans.OrderBy(s => s.CharacterStart))
        {
            var replacement = string.IsNullOrEmpty(span.Replacement) ? fallbackReplacement : span.Replacement;
            output.Append(text, copiedTo, span.CharacterStart - copiedTo);
            output.Append(replacement);
            copiedTo = span.CharacterEnd;
        }

        output.Append(text, copiedTo, text.Length - copiedTo);
        return output.ToString();
    }

    /// <summary>The spans that fall within text, with overlaps merged, in order.</summary>
    public static List<Span> Resolve(IEnumerable<Span> spans, string text) =>
        Merge(spans.Where(s => IsWithin(s, text.Length)).Select(s => s.Copy()).ToList(), text);

    private static bool IsWithin(Span span, int length) =>
        span.CharacterStart >= 0 && span.CharacterEnd <= length && span.CharacterEnd > span.CharacterStart;

    // A span overlapping an earlier one extends it, and the earlier one's replacement is kept.
    private static List<Span> Merge(List<Span> spans, string text)
    {
        var merged = new List<Span>();
        foreach (var span in spans.OrderBy(s => s.CharacterStart).ThenByDescending(s => s.CharacterEnd))
        {
            if (merged.Count > 0 && span.CharacterStart < merged[^1].CharacterEnd)
            {
                var last = merged[^1];
                if (span.CharacterEnd > last.CharacterEnd)
                {
                    last.CharacterEnd = span.CharacterEnd;
                    last.Text = text.Substring(last.CharacterStart, last.CharacterEnd - last.CharacterStart);
                }

                continue;
            }

            merged.Add(span);
        }

        return merged;
    }
}
