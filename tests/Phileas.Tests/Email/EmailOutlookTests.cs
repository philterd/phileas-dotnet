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
using static Phileas.Tests.Email.EmailFixtures;

namespace Phileas.Tests.Email;

/// <summary>
///     Outlook <c>.msg</c> input, written out as <c>.eml</c>. Ported from the Java <c>EmailFilterServiceTest</c> and
///     Philter Desktop's <c>EmailRedactorTests</c>, with fixtures written by MsgKit.
/// </summary>
public class EmailOutlookTests
{
    [Fact]
    public void ReadsAnOutlookMessageAndWritesARedactedEml()
    {
        var msg = Msg("Reach me at " + EmailAddress, "Pat Sender", EmailAddress, Recipients,
            "Please email " + EmailAddress + " about SSN " + Ssn + ". Thanks.", null);
        Assert.True(EmailFilterService.IsOutlookMessage(msg));

        var result = Filter(EmailPolicy(), msg);
        var output = Parse(result.Document);
        var raw = Eml(result.Document);

        Assert.False(EmailFilterService.IsOutlookMessage(result.Document));
        Assert.DoesNotContain(EmailAddress, raw);
        Assert.DoesNotContain(Ssn, raw);
        Assert.Contains("Thanks.", output.TextBody);
        Assert.Contains("{{{REDACTED-email-address}}}", output.Subject);
        Assert.Contains("{{{REDACTED-email-address}}}", output.Headers["To"]);
        Assert.Contains("{{{REDACTED-email-address}}}", output.Headers["Cc"]);
    }

    [Fact]
    public void CarriesOutlookBccRecipientsSoTheIdentitySettingDecides()
    {
        var msg = Msg("Hello", "Pat Sender", EmailAddress, Recipients, "Body.", null);

        var removed = Parse(Filter(EmailPolicy(), msg).Document);
        Assert.Null(removed.Headers["Bcc"]);
        Assert.DoesNotContain("hidden@example.net", AllText(removed));

        var kept = Parse(Filter(EmailPolicy("{\"headers\":{\"removeIdentity\":false}}"), msg).Document);
        Assert.Contains("hidden@example.net", kept.Headers["Bcc"]);
        Assert.DoesNotContain("hidden@example.net", kept.Headers["To"]);
    }

    [Fact]
    public void RedactsAnOutlookMessageWithAnRtfOnlyBody()
    {
        var rtf = "{\\rtf1\\ansi\\ansicpg1252\\deff0{\\fonttbl{\\f0 Arial;}}\\f0\\fs20 "
                  + "Call about SSN " + Ssn + "\\par Reply to " + EmailAddress + "\\par}";
        var msg = Msg("Case " + Ssn, "Pat Sender", EmailAddress, Recipients, null, rtf);

        var output = Parse(Filter(EmailPolicy(), msg).Document);
        var all = AllText(output);

        Assert.Contains("Call about SSN {{{REDACTED-ssn}}}", all);
        Assert.DoesNotContain(Ssn, all);
        Assert.DoesNotContain(EmailAddress, all);
        Assert.DoesNotContain("fonttbl", all);
        Assert.Contains("{{{REDACTED-ssn}}}", output.Subject);
    }

    [Fact]
    public void RecoversAnOutlookRtfBodyWithAFontTable()
    {
        // Outlook's RTF always carries a font table, which makes MsgReader resolve Windows-1252; that fails unless
        // the library registers the code pages.
        var msg = Msg("RTF only", "John Doe", "john@example.com", new[] { new MsgRecipient("Jane Roe", "jane@example.com", 1) },
            null, @"{\rtf1\ansi\ansicpg1252\deff0{\fonttbl{\f0\fswiss\fcharset0 Calibri;}}\f0\fs22 " +
                  @"Quarterly figures. Please email secret@example.com or call about SSN 123-45-6789.\par}");

        var body = Parse(Filter(EmailPolicy(), msg).Document).TextBody ?? string.Empty;

        Assert.Contains("Quarterly figures", body);
        Assert.DoesNotContain("secret@example.com", body);
        Assert.DoesNotContain(Ssn, body);
    }

    [Fact]
    public void RecoversOutlookHtmlEncapsulatedInRtf()
    {
        var msg = Msg("HTML in RTF", "John Doe", "john@example.com", new[] { new MsgRecipient("Jane Roe", "jane@example.com", 1) },
            null, @"{\rtf1\ansi\ansicpg1252\fromhtml1 \deff0{\fonttbl{\f0\fswiss\fcharset0 Arial;}}" +
                  @"{\*\htmltag19 <html>}{\*\htmltag50 <body>}Quarterly figures. Please email secret@example.com " +
                  @"or call about SSN 123-45-6789.{\*\htmltag58 </body>}{\*\htmltag27 </html>}}");

        var output = Parse(Filter(EmailPolicy(), msg).Document);
        var body = (output.HtmlBody ?? string.Empty) + (output.TextBody ?? string.Empty);

        Assert.Contains("Quarterly figures", body);
        Assert.DoesNotContain("secret@example.com", body);
        Assert.DoesNotContain(Ssn, body);
    }

    [Fact]
    public void RefusesAnOutlookMessageWhoseRtfOnlyBodyIsMalformed()
    {
        var msg = Msg("Case", "Pat Sender", EmailAddress, Recipients, null, "{\\rtf1 unclosed");
        Assert.Throws<FormatException>(() => Filter(EmailPolicy(), msg));
    }

    [Fact]
    public void CarriesOverOutlookAttachments()
    {
        var msg = Msg("Outer", "Pat Sender", EmailAddress, Recipients, "Outer body.", null, attachments: new[]
        {
            new MsgAttachment("report.pdf", Pdf("SSN " + Ssn)),
            new MsgAttachment("notes.txt", System.Text.Encoding.UTF8.GetBytes("Write to " + EmailAddress + "."))
        });

        var redacted = Filter(EmailPolicy("{\"attachments\":\"redact\"}"), msg);
        var attachments = Attachments(Parse(redacted.Document));
        Assert.Equal(new[] { "report.pdf", "notes.txt" }, attachments.Select(a => a.FileName));
        Assert.DoesNotContain(Ssn, PdfText(Content(attachments[0])));
        Assert.Equal("Write to {{{REDACTED-email-address}}}.", System.Text.Encoding.UTF8.GetString(Content(attachments[1])));

        var removed = Filter(EmailPolicy(), msg);
        Assert.Empty(Attachments(Parse(removed.Document)));
        Assert.Equal(new[] { "report.pdf", "notes.txt" }, removed.Report.RemovedAttachments.Select(p => p.FileName));
    }

    [Theory]
    [InlineData("keep")]
    [InlineData("remove")]
    [InlineData("redact")]
    public void RefusesAnOutlookMessageCarryingAnEncryptedSmimeBody(string attachments)
    {
        // An S/MIME Outlook message carries its encrypted content as an smime.p7m attachment, which MsgReader
        // reports as application/pkcs7-mime. It is refused whatever the attachments setting, never removed or kept.
        var msg = Msg("Encrypted", "Pat Sender", EmailAddress, Recipients, "", null, attachments: new[]
        {
            new MsgAttachment("smime.p7m", new byte[] { 0x30, 0x82, 1, 2, 3, 4 })
        });

        Assert.Throws<EncryptedEmailException>(() =>
            Filter(EmailPolicy("{\"attachments\":\"" + attachments + "\"}"), msg));
    }

    [Fact]
    public void RefusesAnOleFileThatIsNotAnOutlookMessage()
    {
        var notMail = new byte[512];
        new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 }.CopyTo(notMail, 0);
        Assert.ThrowsAny<ArgumentException>(() => Filter(EmailPolicy(), notMail));
    }
}
