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

namespace Phileas.Services.Email;

/// <summary>
///     Reads the visible text of an RTF document's body: its paragraphs, tables, and footnotes, without headers and
///     footers, comments, field instructions, hidden text, tracked deletions, or pictures and objects. For RTF that
///     encapsulates HTML, as Outlook writes, the RTF-only and HTML-only parts are left out. Formatting is discarded.
///     Used for an Outlook message whose only body is RTF; it needs no Windows API. Follows the Java
///     <c>RtfTextExtractor</c>.
/// </summary>
internal static class RtfText
{
    private const int MaxDepth = 1000;
    private const int MaxWord = 32;
    private const int MaxDigits = 10;

    // Destinations whose text is not body text, so is left out.
    private static readonly HashSet<string> OtherText = new(StringComparer.Ordinal)
    {
        "header", "headerl", "headerr", "headerf", "footer", "footerl", "footerr", "footerf", "annotation",
        "fldinst", "htmltag", "shptxt"
    };

    // Destinations with no text to read: tables, properties, pictures, objects, and bookkeeping.
    private static readonly HashSet<string> Skipped = new(StringComparer.Ordinal)
    {
        "fonttbl", "colortbl", "stylesheet", "info", "pict", "object", "objdata", "listtable", "listoverridetable",
        "rsidtbl", "generator", "xmlnstbl", "themedata", "colorschememapping", "latentstyles", "datastore",
        "filetbl", "revtbl", "pgdsctbl", "mmathPr", "listtext", "pntext", "pntxta", "pntxtb", "bkmkstart",
        "bkmkend", "atnid", "atnauthor", "atrfstart", "atrfend", "atndate", "atnparent", "atntime", "nonshppict",
        "sp", "sn", "sv", "userprops", "docvar", "oldcprops", "oldpprops", "oldsprops", "oldtprops", "background",
        "wgrffmtfilter", "falt", "panose", "fname"
    };

    // Control words that write a character.
    private static readonly Dictionary<string, string> Characters = new(StringComparer.Ordinal)
    {
        ["line"] = "\n", ["tab"] = "\t", ["emdash"] = "\u2014", ["endash"] = "\u2013", ["emspace"] = " ",
        ["enspace"] = " ", ["qmspace"] = " ", ["bullet"] = "\u2022", ["lquote"] = "\u2018",
        ["rquote"] = "\u2019", ["ldblquote"] = "\u201c", ["rdblquote"] = "\u201d"
    };

    // The code page of a font character set.
    private static readonly Dictionary<int, int> CharsetCodePages = new()
    {
        [77] = 10000, [128] = 932, [129] = 949, [134] = 936, [136] = 950, [161] = 1253, [162] = 1254,
        [163] = 1258, [177] = 1255, [178] = 1256, [186] = 1257, [204] = 1251, [222] = 874, [238] = 1250
    };

    private sealed class State
    {
        public bool Skip;
        public bool FontTable;
        public bool Hidden;
        public bool Deleted;
        public bool HtmlRtf;
        public int UnicodeSkip = 1;
        public Encoding Encoding = Encoding.Latin1;
        public Paragraphs Context = null!;

        public State Copy() => (State)MemberwiseClone();
    }

    // A destination's paragraphs: the text is added to the current one, which a paragraph or cell ends.
    private sealed class Paragraphs(List<(StringBuilder Text, string Ender)> targets)
    {
        private int _current = -1;
        private int _ended = -1;

        public void Add(string text)
        {
            if (_current < 0)
            {
                targets.Add((new StringBuilder(), "par"));
                _current = targets.Count - 1;
            }

            targets[_current].Text.Append(text);
        }

        public void End(string ender)
        {
            if (_current >= 0)
            {
                targets[_current] = (targets[_current].Text, ender);
                _ended = _current;
            }
            else if (_ended >= 0 && ender == "row")
            {
                // The row's last \cell already ended that cell; the row's end marks it.
                targets[_ended] = (targets[_ended].Text, ender);
            }

            _current = -1;
        }
    }

    /// <summary>The visible text of an RTF document, a line for each paragraph and a tab between a row's cells.</summary>
    /// <exception cref="FormatException">The document is malformed or exceeds a limit.</exception>
    public static string Extract(string rtf)
    {
        var start = 0;
        while (start < rtf.Length && char.IsWhiteSpace(rtf[start])) start++;
        if (string.CompareOrdinal(rtf, start, "{\\rtf", 0, 5) != 0)
            throw new FormatException("The document is not RTF: it does not start with {\\rtf.");

        var targets = new List<(StringBuilder Text, string Ender)>();
        var fonts = new Dictionary<int, Encoding?>();
        var documentEncoding = CodePage(1252);
        var fontTableFont = -1;

        var stack = new Stack<State>();
        var state = new State { Encoding = documentEncoding, Context = new Paragraphs(targets) };

        var bytes = new List<byte>();
        var pendingSkip = 0;
        // After "{", and after "{\*": the next control word names the group's destination.
        var atGroupStart = false;
        var ignorable = false;

        void Emit(string text)
        {
            if (!state.Skip && !state.Hidden && !state.Deleted && !state.HtmlRtf)
                state.Context.Add(text);
        }

        void FlushBytes()
        {
            if (bytes.Count == 0) return;
            Emit(state.Encoding.GetString(bytes.ToArray()));
            bytes.Clear();
        }

        // A character the \u skip count consumes, if any are left to skip.
        bool Skipping()
        {
            if (pendingSkip <= 0) return false;
            pendingSkip--;
            return true;
        }

        var i = start;
        var depth = 0;
        while (i < rtf.Length)
        {
            var c = rtf[i];

            if (c == '{' || c == '}')
            {
                FlushBytes();
                pendingSkip = 0;
                atGroupStart = false;
                ignorable = false;
                i++;
                if (c == '{')
                {
                    if (++depth > MaxDepth)
                        throw new FormatException($"The RTF document nests groups more than {MaxDepth} deep.");
                    stack.Push(state);
                    state = state.Copy();
                    atGroupStart = true;
                }
                else
                {
                    depth--;
                    var outer = stack.Pop();
                    if (state.Context != outer.Context)
                        state.Context.End("par");
                    state = outer;
                    // The document's own group closed: anything after it is not part of the document.
                    if (depth == 0)
                        break;
                }

                continue;
            }

            if (c == '\\')
            {
                if (i + 1 >= rtf.Length)
                    throw new FormatException("The RTF document ends with a backslash.");

                var next = rtf[i + 1];

                if (next == '\'')
                {
                    if (i + 3 >= rtf.Length || !IsHex(rtf[i + 2]) || !IsHex(rtf[i + 3]))
                        throw new FormatException("The RTF document has a malformed hex escape.");
                    i += 4;
                    atGroupStart = false;
                    if (Skipping()) continue;
                    if (!state.FontTable)
                        bytes.Add(Convert.ToByte(rtf.Substring(i - 2, 2), 16));
                    continue;
                }

                if (!char.IsAsciiLetter(next))
                {
                    // A control symbol.
                    i += 2;
                    if (next == '*')
                    {
                        ignorable = atGroupStart;
                        continue;
                    }

                    atGroupStart = false;
                    if (Skipping()) continue;
                    FlushBytes();
                    switch (next)
                    {
                        case '\\' or '{' or '}':
                            Emit(next.ToString());
                            break;
                        case '~':
                            Emit("\u00a0");
                            break;
                        case '_':
                            Emit("\u2011");
                            break;
                        case '\r' or '\n':
                            if (!state.Skip) state.Context.End("par");
                            break;
                    }

                    continue;
                }

                // A control word: letters, an optional signed number, and an optional space delimiter.
                var j = i + 1;
                while (j < rtf.Length && char.IsAsciiLetter(rtf[j])) j++;
                if (j - i - 1 > MaxWord)
                    throw new FormatException($"The RTF document has a control word longer than {MaxWord} letters.");
                var word = rtf.Substring(i + 1, j - i - 1);

                int? parameter = null;
                var k = j;
                if (k < rtf.Length && rtf[k] == '-' && k + 1 < rtf.Length && char.IsAsciiDigit(rtf[k + 1])) k++;
                var digitsStart = k;
                while (k < rtf.Length && char.IsAsciiDigit(rtf[k]))
                {
                    if (k - digitsStart >= MaxDigits)
                        throw new FormatException(
                            $"The RTF document has a control word parameter longer than {MaxDigits} digits.");
                    k++;
                }

                if (k > digitsStart)
                {
                    var value = long.Parse(rtf.AsSpan(j, k - j));
                    if (value is < int.MinValue or > int.MaxValue)
                        throw new FormatException("The RTF document has a control word parameter out of range.");
                    parameter = (int)value;
                }

                if (k < rtf.Length && rtf[k] == ' ') k++;
                i = k;

                if (word == "bin")
                {
                    // Binary data: the parameter is its length, and none of it is text.
                    var length = Math.Max(0, parameter ?? 0);
                    if (i + length > rtf.Length)
                        throw new FormatException("The RTF document declares more binary data than it has.");
                    i += length;
                    atGroupStart = false;
                    continue;
                }

                if (atGroupStart)
                {
                    atGroupStart = false;
                    if (!state.Skip)
                    {
                        if (word == "fonttbl")
                        {
                            state.Skip = true;
                            state.FontTable = true;
                        }
                        else if (word == "footnote")
                        {
                            state.Context = new Paragraphs(targets);
                        }
                        else if (OtherText.Contains(word) || Skipped.Contains(word) || ignorable)
                        {
                            state.Skip = true;
                        }
                    }

                    ignorable = false;
                }

                if (state.FontTable)
                {
                    if (word == "f" && parameter != null)
                        fontTableFont = parameter.Value;
                    else if (word == "fcharset" && parameter != null && fontTableFont >= 0)
                        fonts.TryAdd(fontTableFont,
                            CharsetCodePages.TryGetValue(parameter.Value, out var page) ? CodePage(page) : null);
                    else if (word == "cpg" && parameter != null && fontTableFont >= 0)
                        fonts[fontTableFont] = CodePage(parameter.Value);
                    continue;
                }

                var on = parameter is null or not 0;
                switch (word)
                {
                    case "ansicpg":
                        FlushBytes();
                        documentEncoding = CodePage(parameter ?? 1252);
                        state.Encoding = documentEncoding;
                        break;
                    case "f":
                        FlushBytes();
                        state.Encoding = parameter != null && fonts.GetValueOrDefault(parameter.Value) is { } font
                            ? font
                            : documentEncoding;
                        break;
                    case "uc":
                        state.UnicodeSkip = Math.Max(0, parameter ?? 1);
                        break;
                    case "v":
                        FlushBytes();
                        state.Hidden = on;
                        break;
                    case "deleted":
                        FlushBytes();
                        state.Deleted = on;
                        break;
                    case "htmlrtf":
                        FlushBytes();
                        state.HtmlRtf = on;
                        break;
                    case "plain":
                        FlushBytes();
                        state.Hidden = false;
                        state.Deleted = false;
                        break;
                    case "u":
                        FlushBytes();
                        if (parameter != null)
                            Emit(((char)(parameter.Value < 0 ? parameter.Value + 65536 : parameter.Value)).ToString());
                        pendingSkip = state.UnicodeSkip;
                        continue;
                    case "par" or "sect" or "page":
                        FlushBytes();
                        if (!state.Skip) state.Context.End("par");
                        break;
                    case "cell" or "nestcell":
                        FlushBytes();
                        if (!state.Skip) state.Context.End("cell");
                        break;
                    case "row" or "nestrow":
                        FlushBytes();
                        if (!state.Skip) state.Context.End("row");
                        break;
                    default:
                        if (Characters.TryGetValue(word, out var character))
                        {
                            if (Skipping()) continue;
                            FlushBytes();
                            Emit(character);
                            continue;
                        }

                        break;
                }

                // Any other control word counts as one of the characters a \u skips.
                Skipping();
                continue;
            }

            // Plain text. Line breaks in the source are not text.
            i++;
            atGroupStart = false;
            if (c is '\r' or '\n') continue;
            if (Skipping()) continue;
            FlushBytes();
            Emit(c.ToString());
        }

        if (depth > 0)
            throw new FormatException("The RTF document ends before its groups are closed.");

        var text = new StringBuilder();
        foreach (var (paragraph, ender) in targets)
        {
            if (paragraph.Length == 0) continue;
            text.Append(paragraph).Append(ender == "cell" ? '\t' : '\n');
        }

        return text.ToString().Trim();
    }

    private static bool IsHex(char c) => char.IsAsciiHexDigit(c);

    private static Encoding CodePage(int codePage)
    {
        EmailRedactor.EnsureCodePages();
        try
        {
            return Encoding.GetEncoding(codePage);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException)
        {
            return Encoding.GetEncoding(1252);
        }
    }
}
