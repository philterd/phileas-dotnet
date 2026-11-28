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
using System.Text;

namespace Phileas.Services.Email;

/// <summary>
///     The visible text of HTML, with where each visible character came from in the markup, so a value found in
///     the text can be replaced in the markup. Tags contribute no text; a character reference maps its decoded
///     characters to the whole reference. A value split by tags or written with character references, which a scan
///     of the markup misses, is found this way. Mirrors the Java <c>HtmlText</c>.
/// </summary>
internal sealed class HtmlText
{
    private static readonly Dictionary<string, string> Named = new(StringComparer.Ordinal)
    {
        ["amp"] = "&", ["lt"] = "<", ["gt"] = ">", ["quot"] = "\"", ["apos"] = "'", ["nbsp"] = "\u00a0",
        ["commat"] = "@", ["period"] = ".", ["hyphen"] = "-", ["dash"] = "-", ["lpar"] = "(", ["rpar"] = ")",
        ["plus"] = "+", ["colon"] = ":", ["sol"] = "/", ["num"] = "#", ["lowbar"] = "_", ["ndash"] = "\u2013",
        ["mdash"] = "\u2014", ["shy"] = "\u00ad"
    };

    private readonly int[] _rawStart;
    private readonly int[] _rawEnd;

    private HtmlText(string text, int[] rawStart, int[] rawEnd)
    {
        Text = text;
        _rawStart = rawStart;
        _rawEnd = rawEnd;
    }

    /// <summary>The visible text.</summary>
    public string Text { get; }

    /// <summary>Reads the visible text of HTML.</summary>
    public static HtmlText Of(string html)
    {
        var visible = new StringBuilder(html.Length);
        var starts = new int[html.Length];
        var ends = new int[html.Length];
        var count = 0;

        var i = 0;
        while (i < html.Length)
        {
            var c = html[i];

            if (c == '<')
            {
                var close = html.IndexOf('>', i + 1);
                i = close < 0 ? html.Length : close + 1;
                continue;
            }

            if (c == '&')
            {
                var semicolon = html.IndexOf(';', i + 1);
                if (semicolon > i && semicolon - i <= 12)
                {
                    var decoded = Decode(html.Substring(i + 1, semicolon - i - 1));
                    if (decoded != null)
                    {
                        foreach (var d in decoded)
                        {
                            visible.Append(d);
                            starts[count] = i;
                            ends[count] = semicolon + 1;
                            count++;
                        }

                        i = semicolon + 1;
                        continue;
                    }
                }
            }

            visible.Append(c);
            starts[count] = i;
            ends[count] = i + 1;
            count++;
            i++;
        }

        return new HtmlText(visible.ToString(), starts[..count], ends[..count]);
    }

    /// <summary>The start in the markup of a range that starts at <paramref name="start" /> in the visible text.</summary>
    public int RawStart(int start) => _rawStart[start];

    /// <summary>The end in the markup, exclusive, of a range that ends at <paramref name="end" /> in the visible text.</summary>
    public int RawEnd(int end) => _rawEnd[end - 1];

    // The characters a reference (without its "&" and ";") stands for, or null when it is not one. A reference
    // can decode to more characters than it has (a supplementary character is two), never more than the 12 it
    // may span, so the position arrays sized to the markup hold them.
    private static string? Decode(string reference)
    {
        if (reference.StartsWith("#x", StringComparison.OrdinalIgnoreCase))
            return CodePoint(reference[2..], NumberStyles.AllowHexSpecifier);
        if (reference.StartsWith('#'))
            return CodePoint(reference[1..], NumberStyles.None);
        return Named.GetValueOrDefault(reference);
    }

    private static string? CodePoint(string digits, NumberStyles style)
    {
        if (digits.Length == 0 || !int.TryParse(digits, style, CultureInfo.InvariantCulture, out var value))
            return null;
        try
        {
            return char.ConvertFromUtf32(value);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }
}
