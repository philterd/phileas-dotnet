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

using Phileas.Services.Email;
using Xunit;

namespace Phileas.Tests.Email;

/// <summary>The cross-platform RTF text reader used for an Outlook message's RTF-only body.</summary>
public class RtfTextTests
{
    [Fact]
    public void ReturnsThePlainTextOfRtf()
    {
        var text = RtfText.Extract(@"{\rtf1\ansi\deff0 Hello \b world\b0 .\par}");
        Assert.Equal("Hello world.", text);
    }

    [Fact]
    public void LeavesOutTablesOfFontsColorsAndStylesAndIgnorableDestinations()
    {
        var text = RtfText.Extract(@"{\rtf1\ansi{\fonttbl{\f0\fswiss Arial;}}{\colortbl;\red0\green0\blue0;}" +
                                   @"{\stylesheet{\s0 Normal;}}{\info{\author Pat Sender}}{\*\generator Writer;}" +
                                   @"{\*\unknowndestination secret}Body text.\par}");
        Assert.Equal("Body text.", text);
    }

    [Fact]
    public void WritesParagraphsAsLinesAndCellsWithTabs()
    {
        var text = RtfText.Extract(@"{\rtf1 First.\par Second.\line Same paragraph.\par" +
                                   @"\trowd\intbl A\cell B\cell\row After.\par}");
        Assert.Equal("First.\nSecond.\nSame paragraph.\nA\tB\nAfter.", text);
    }

    [Fact]
    public void DecodesHexEscapesInTheDocumentsCodePageAndUnicodeEscapes()
    {
        var text = RtfText.Extract(@"{\rtf1\ansi\ansicpg1252 Caf\'e9 \u8364? and \uc2\u8212\'97\'97 done.}");
        Assert.Equal("Caf\u00e9 \u20ac and \u2014 done.", text);
    }

    [Fact]
    public void DecodesHexEscapesInAFontsCharacterSet()
    {
        var text = RtfText.Extract(@"{\rtf1\ansi\ansicpg1252{\fonttbl{\f0 Arial;}{\f1\fcharset204 Arial Cyr;}}" +
                                   @"\f1 \'cf\'f0\'e8\'e2\'e5\'f2\f0  \'e9}");
        Assert.Equal("\u041f\u0440\u0438\u0432\u0435\u0442 \u00e9", text);
    }

    [Fact]
    public void LeavesOutHiddenDeletedHeaderFieldInstructionAndHtmlOnlyText()
    {
        var text = RtfText.Extract(@"{\rtf1 Shown{\v  hidden} and{\deleted  removed}.{\header Header text}" +
                                   @"{\field{\*\fldinst HYPERLINK ""x""}{\fldrslt  link}}" +
                                   @"{\*\htmltag84 <b>}\htmlrtf RTF only\htmlrtf0  end.\par}");
        Assert.Equal("Shown and. link end.", text);
    }

    [Fact]
    public void KeepsFootnotes()
    {
        var text = RtfText.Extract(@"{\rtf1 Body{\footnote Note text.} continues.\par}");
        Assert.Contains("Note text.", text);
        Assert.Contains("Body continues.", text);
    }

    [Fact]
    public void ReadsEscapedCharacters()
    {
        Assert.Equal("a\\b {c} d\u00a0e", RtfText.Extract(@"{\rtf1 a\\b \{c\} d\~e}"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not rtf at all")]
    [InlineData(@"{\rtf1 unclosed")]
    [InlineData(@"{\rtf1 bad \'zz escape}")]
    [InlineData(@"{\rtf1 ends with \")]
    [InlineData(@"{\rtf1 \thiscontrolwordismuchlongerthanthirtytwoletters text}")]
    [InlineData(@"{\rtf1 \fs12345678901 text}")]
    public void RefusesAMalformedDocument(string rtf)
    {
        Assert.Throws<FormatException>(() => RtfText.Extract(rtf));
    }

    [Fact]
    public void RefusesGroupsNestedTooDeeply()
    {
        var rtf = @"{\rtf1 " + new string('{', 1001) + "x" + new string('}', 1001) + "}";
        Assert.Throws<FormatException>(() => RtfText.Extract(rtf));
    }
}
