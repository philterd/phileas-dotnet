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
using MimeKit;
using Phileas.Model;
using Phileas.Policy;
using Phileas.Services.Email;
using Xunit;
using static Phileas.Tests.Email.EmailFixtures;

namespace Phileas.Tests.Email;

/// <summary>Email redaction, ported from the Java <c>EmailFilterServiceTest</c> (philterd/phileas#540).</summary>
public class EmailFilterServiceTests
{
    private static readonly Dictionary<string, string[]> Groups = new()
    {
        ["removeTechnical"] = new[]
        {
            "Received", "Return-Path", "Message-ID", "User-Agent", "X-Mailer", "X-MimeOLE", "DKIM-Signature",
            "Authentication-Results", "Received-SPF", "Autocrypt", "X-Custom-Header", "ARC-Seal"
        },
        ["removeIdentity"] = new[]
        {
            "Bcc", "Reply-To", "Sender", "Resent-From", "Resent-Date", "Delivered-To", "Disposition-Notification-To",
            "Return-Receipt-To"
        },
        ["removeDate"] = new[] { "Date" },
        ["removeSubject"] = new[] { "Subject", "Thread-Topic" }
    };

    // Headers no setting removes.
    private static readonly string[] Untouched = { "Keywords", "MIME-Version", "Importance" };

    private static MimeMessage WithEveryHeader(MimeMessage message)
    {
        foreach (var name in Groups.Values.SelectMany(g => g))
        {
            if (name is "Subject" or "Date" or "Message-ID") continue;
            message.Headers.Add(name, "value-of-" + name.ToLowerInvariant());
        }

        message.Headers.Add("Keywords", "kept-keywords");
        message.Headers.Add("Importance", "kept-importance");
        return message;
    }

    private static string? Header(MimeMessage message, string name) => message.Headers[name];

    // --- Text fields -------------------------------------------------------------------------------

    [Fact]
    public void RedactsSubjectAddressesAndBodies()
    {
        var html = "<p>Write to <a href=\"mailto:" + OtherEmail + "\">us</a>, or pat&#64;example.com, SSN " + Ssn + ".</p>";
        var input = Message("SSN " + Ssn, Multipart("alternative",
            Text("Plain body for " + EmailAddress + " with SSN " + Ssn + ".", "plain"), Text(html, "html")));

        var result = Filter(EmailPolicy(), Bytes(input));
        var output = Parse(result.Document);
        var all = AllText(output);

        Assert.DoesNotContain(Ssn, all);
        Assert.DoesNotContain(EmailAddress, all);
        Assert.DoesNotContain(OtherEmail, all);
        Assert.DoesNotContain("pat&#64;example.com", all);
        Assert.Contains("{{{REDACTED-ssn}}}", all);
        Assert.Contains("Plain body for", all);
        Assert.StartsWith("SSN {{{REDACTED-ssn}}}", output.Subject);
        Assert.Contains("{{{REDACTED-email-address}}}", Header(output, "Cc"));

        // Spans are numbered by field: Subject, From, To, Cc, then the two bodies.
        Assert.Equal(new[] { "Subject", "From", "To", "Cc", "Body (text)", "Body (HTML)" },
            result.Fields.Select(f => f.Label));
        Assert.Contains(result.Spans, s => s.ParagraphIndex == 0);
        Assert.Contains(result.Spans, s => s.ParagraphIndex == 5);
        Assert.All(result.Spans, s => Assert.Equal(s.Text,
            result.Fields[s.ParagraphIndex].Text.Substring(s.CharacterStart, s.CharacterEnd - s.CharacterStart)));
        Assert.False(result.Report.HasNotices);
    }

    [Fact]
    public void RedactsAnAddressWrittenWithACharacterReferenceInHtml()
    {
        // Ported from Philter Desktop: the '@' is a character reference, so only the visible text shows the address.
        var input = Message("Entity encoded",
            Text("<html><body><p>Reach me at john&#64;example.com soon.</p></body></html>", "html"));

        var html = Parse(Filter(EmailPolicy(), Bytes(input)).Document).HtmlBody;

        Assert.DoesNotContain("john@example.com", html);
        Assert.DoesNotContain("john&#64;example.com", html);
        Assert.DoesNotContain("example.com", html);
        Assert.Contains("Reach me at {{{REDACTED-email-address}}} soon.", html);
    }

    [Fact]
    public void RedactsAnAddressSplitByTagsInHtml()
    {
        // Ported from Philter Desktop: a scan of the markup alone misses an address split by a tag.
        var input = Message("Tag split",
            Text("<html><body><p>Write to john<span>@</span>example.com please.</p></body></html>", "html"));

        var html = Parse(Filter(EmailPolicy(), Bytes(input)).Document).HtmlBody;

        Assert.DoesNotContain("@example.com", html);
        Assert.Contains("Write to {{{REDACTED-email-address}}} please.", html);
    }

    [Fact]
    public void RedactsEncodedHeadersAndDeliveryStatusParts()
    {
        var subject = "=?UTF-8?B?" + Convert.ToBase64String(Encoding.UTF8.GetBytes("Caf\u00e9 SSN " + Ssn)) + "?=";
        var eml = "From: postmaster@example.net\r\nTo: " + EmailAddress + "\r\nSubject: " + subject + "\r\n"
                  + "MIME-Version: 1.0\r\nContent-Type: multipart/report; report-type=delivery-status; boundary=\"r\"\r\n\r\n"
                  + "--r\r\nContent-Type: text/plain\r\n\r\nDelivery failed.\r\n"
                  + "--r\r\nContent-Type: message/delivery-status\r\n\r\nReporting-MTA: dns; mail.example.net\r\n\r\n"
                  + "Final-Recipient: rfc822; " + OtherEmail + "\r\nAction: failed\r\nStatus: 5.1.1\r\n"
                  + "--r\r\nContent-Type: text/rfc822-headers\r\n\r\nFrom: " + EmailAddress + "\r\nSubject: SSN " + Ssn + "\r\n"
                  + "--r--\r\n";

        var result = Filter(EmailPolicy(), Encoding.UTF8.GetBytes(eml));
        var output = Parse(result.Document);
        var all = AllText(output);
        var raw = Eml(result.Document);

        Assert.Equal("Caf\u00e9 SSN {{{REDACTED-ssn}}}", output.Subject);
        Assert.DoesNotContain(OtherEmail, raw);
        Assert.DoesNotContain(EmailAddress, raw);
        Assert.DoesNotContain(Ssn, raw);
        Assert.Contains("Final-Recipient: rfc822; {{{REDACTED-email-address}}}", raw);
        Assert.Contains("Delivery failed.", all);
        Assert.Empty(result.Report.UninspectedAttachments);
        Assert.Empty(result.Report.RemovedAttachments);
    }

    [Fact]
    public void RedactsANestedMessageWithTheSameSettings()
    {
        var forwarded = WithEveryHeader(Message("Forwarded SSN " + Ssn, Text("Inner body " + EmailAddress + ".", "plain")));
        var input = Message("Outer", Multipart("mixed", Text("See below.", "plain"), Nested(forwarded)));

        var output = Parse(Filter(EmailPolicy("{\"headers\":{\"removeSubject\":false}}"), Bytes(input)).Document);
        var inner = InnerMessage(output);

        Assert.Contains("{{{REDACTED-ssn}}}", inner.Subject);
        var all = AllText(inner);
        Assert.DoesNotContain(EmailAddress, all);
        Assert.DoesNotContain(Ssn, all);
        Assert.Null(Header(inner, "Received"));
        Assert.Null(Header(inner, "Bcc"));
        Assert.NotNull(Header(inner, "Date"));
    }

    [Fact]
    public void EachHeaderSettingRemovesExactlyItsGroup()
    {
        foreach (var setting in Groups.Keys)
        {
            var headers = "{" + string.Join(",", Groups.Keys.Select(o => $"\"{o}\":{(o == setting ? "true" : "false")}")) + "}";

            var forwarded = WithEveryHeader(Message("Inner subject", Text("Inner.", "plain")));
            var input = WithEveryHeader(Message("Outer subject", Multipart("mixed", Text("Outer.", "plain"), Nested(forwarded))));
            input.Headers.Add("Thread-Topic", "Outer subject");

            var output = Parse(Filter(EmailPolicy("{\"headers\":" + headers + "}"), Bytes(input)).Document);

            foreach (var message in new[] { output, InnerMessage(output) })
            {
                foreach (var (group, names) in Groups)
                foreach (var name in names)
                {
                    var removed = group == setting;
                    Assert.True(removed == (Header(message, name) == null),
                        $"{setting}: {name} was {(removed ? "kept" : "removed")}");
                }

                foreach (var name in Untouched)
                    Assert.True(Header(message, name) != null, $"{setting} removed {name}");
                Assert.Equal("kept-keywords", Header(message, "Keywords"));
            }
        }
    }

    [Fact]
    public void RedactsTheThreadTopicKeywordsAndComments()
    {
        var input = Message("Results for " + Ssn, Text("Body.", "plain"));
        input.Headers.Add("Thread-Topic", "Results for " + Ssn);
        input.Headers.Add("Keywords", "patient " + EmailAddress);
        input.Headers.Add("Comments", "Call about " + Ssn);

        var output = Parse(Filter(EmailPolicy(), Bytes(input)).Document);

        Assert.Equal("Results for {{{REDACTED-ssn}}}", Header(output, "Thread-Topic"));
        Assert.Equal("patient {{{REDACTED-email-address}}}", Header(output, "Keywords"));
        Assert.Equal("Call about {{{REDACTED-ssn}}}", Header(output, "Comments"));
    }

    [Fact]
    public void RemoveSubjectRemovesItInNestedMessagesToo()
    {
        var forwarded = Message("Inner " + Ssn, Text("Inner.", "plain"));
        var input = Message("Outer " + Ssn, Multipart("mixed", Text("Outer.", "plain"), Nested(forwarded)));

        var result = Filter(EmailPolicy("{\"headers\":{\"removeSubject\":true}}"), Bytes(input));
        var output = Parse(result.Document);

        Assert.Null(Header(output, "Subject"));
        Assert.Null(Header(InnerMessage(output), "Subject"));
        Assert.DoesNotContain(result.Fields, f => f.Label == "Subject");
    }

    [Fact]
    public void AddsNoDateOrMessageIdTheInputDidNotHave()
    {
        var eml = Regex.Replace(Eml(Bytes(Message("Hello", Text("Body.", "plain")))),
            "(?im)^(Date|Message-ID):.*\\r?\\n", "");
        Assert.Null(Header(Parse(Encoding.UTF8.GetBytes(eml)), "Date"));

        var output = Parse(Filter(EmailPolicy("{\"headers\":{\"removeTechnical\":false}}"), Encoding.UTF8.GetBytes(eml)).Document);

        Assert.Null(Header(output, "Date"));
        Assert.Null(Header(output, "Message-ID"));
    }

    [Fact]
    public void KeepsTheMessageIdWhenTechnicalHeadersAreKept()
    {
        var eml = Regex.Replace(Eml(Bytes(Message("Hello", Text("Body.", "plain")))),
            "(?im)^Message-ID:.*$", "Message-ID: <value-of-message-id@example.net>\r");
        var output = Parse(Filter(EmailPolicy("{\"headers\":{\"removeTechnical\":false}}"), Encoding.UTF8.GetBytes(eml)).Document);

        Assert.Equal("value-of-message-id@example.net", output.MessageId);
    }

    [Fact]
    public void MatchesHeaderNamesWithoutRegardToCase()
    {
        var eml = "From: a@example.com\r\nsubject: SSN " + Ssn + "\r\nx-mailer: Example Mail\r\n"
                  + "bcc: hidden@example.net\r\nreceived: from mail.example.net\r\n\r\nBody.\r\n";

        var output = Parse(Filter(EmailPolicy(), Encoding.UTF8.GetBytes(eml)).Document);
        var all = AllText(output).ToLowerInvariant();

        Assert.DoesNotContain("x-mailer", all);
        Assert.DoesNotContain("bcc", all);
        Assert.DoesNotContain("received", all);
        Assert.Equal("SSN {{{REDACTED-ssn}}}", output.Subject);
    }

    [Fact]
    public void AReplacementCannotAddAHeader()
    {
        var policy = PolicySerializer.DeserializeFromJson("{\"identifiers\":{\"ssn\":{\"ssnFilterStrategies\":[{"
                                                          + "\"strategy\":\"STATIC_REPLACE\",\"staticReplacement\":\"X\\r\\nBcc: added@example.com\"}]}}}");
        var eml = Encoding.UTF8.GetBytes("From: a@example.com\r\nSubject: SSN 123-45-6789\r\n\r\nBody.\r\n");

        var output = Parse(Filter(policy, eml).Document);

        Assert.Null(Header(output, "Bcc"));
        Assert.Equal("SSN X  Bcc: added@example.com", output.Subject);
    }

    // --- Attachments -------------------------------------------------------------------------------

    private static MimeMessage WithAttachments() => Message("Files", Multipart("mixed", Text("Attached.", "plain"),
        Attachment("report.pdf", "application/pdf", Pdf("SSN " + Ssn)),
        Attachment("letter.docx", "application/octet-stream", Docx("Write to " + EmailAddress)),
        Attachment("sheet.xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            Xlsx("Write to " + EmailAddress)),
        Attachment("archive.zip", "application/zip", Encoding.UTF8.GetBytes("not inspected"))));

    private static readonly string[] AttachmentNames = { "report.pdf", "letter.docx", "sheet.xlsx", "archive.zip" };

    [Fact]
    public void KeepsAttachmentsAndReportsThemUninspected()
    {
        var result = Filter(EmailPolicy("{\"attachments\":\"keep\"}"), Bytes(WithAttachments()));

        Assert.Equal(AttachmentNames, result.Report.UninspectedAttachments.Select(p => p.FileName));
        Assert.Equal(4, Attachments(Parse(result.Document)).Count);
        Assert.Contains(Ssn, PdfText(Content(Attachments(Parse(result.Document))[0])));
    }

    [Fact]
    public void RemovesAttachmentsAndTheirNames()
    {
        var result = Filter(EmailPolicy("{\"attachments\":\"remove\"}"), Bytes(WithAttachments()));
        var eml = Eml(result.Document);

        Assert.Empty(Attachments(Parse(result.Document)));
        foreach (var name in AttachmentNames)
            Assert.DoesNotContain(name, eml);
        Assert.Equal(AttachmentNames, result.Report.RemovedAttachments.Select(p => p.FileName));
        Assert.All(result.Report.RemovedAttachments, p => Assert.Equal(EmailRemovalReason.Policy, p.Reason));
        Assert.Empty(result.Report.UninspectedAttachments);
        Assert.Contains("Attached.", AllText(Parse(result.Document)));
    }

    [Fact]
    public void RedactsPdfWordAndExcelAttachmentsAndRemovesTheRest()
    {
        var result = Filter(EmailPolicy("{\"attachments\":\"redact\"}"), Bytes(WithAttachments()));
        var attachments = Attachments(Parse(result.Document));

        Assert.Equal(new[] { "report.pdf", "letter.docx", "sheet.xlsx" }, attachments.Select(a => a.FileName));

        Assert.DoesNotContain(Ssn, PdfText(Content(attachments[0])));
        var docx = PackageXml(Content(attachments[1]));
        Assert.DoesNotContain(EmailAddress, docx);
        Assert.Contains("{{{REDACTED-email-address}}}", docx);
        Assert.DoesNotContain(EmailAddress, PackageXml(Content(attachments[2])));

        var removed = Assert.Single(result.Report.RemovedAttachments);
        Assert.Equal("archive.zip", removed.FileName);
        Assert.Equal(EmailRemovalReason.UnsupportedType, removed.Reason);
        Assert.Empty(result.Report.UninspectedAttachments);
    }

    [Fact]
    public void RemoveAlsoRemovesAForwardedMessageAttachedAsAFile()
    {
        var forwarded = Nested(Message("Inner", Text("Inner.", "plain")));
        forwarded.ContentDisposition = new ContentDisposition(ContentDisposition.Attachment);
        var input = Message("Outer", Multipart("mixed", Text("Outer.", "plain"), forwarded));

        var result = Filter(EmailPolicy("{\"attachments\":\"remove\"}"), Bytes(input));
        var all = AllText(Parse(result.Document));

        Assert.DoesNotContain("Inner.", all);
        Assert.Contains("Outer.", all);
        Assert.Equal(new[] { "message/rfc822" }, result.Report.RemovedAttachments.Select(p => p.ContentType));
    }

    [Fact]
    public void RedactsTheFilenamesOfAttachmentsItRedactsOrRemoves()
    {
        var named = "SSN " + Ssn + ".pdf";
        var input = Message("Files", Multipart("mixed", Text("Attached.", "plain"),
            Attachment(named, "application/pdf", Pdf("Nothing here.")),
            Attachment("for " + EmailAddress + " notes.zip", "application/zip", Encoding.UTF8.GetBytes("zip"))));

        var redacted = Filter(EmailPolicy("{\"attachments\":\"redact\"}"), Bytes(input));
        var eml = Eml(redacted.Document);
        Assert.DoesNotContain(Ssn, eml);
        Assert.DoesNotContain(EmailAddress, eml);
        Assert.Equal(new[] { "SSN {{{REDACTED-ssn}}}.pdf" }, Attachments(Parse(redacted.Document)).Select(a => a.FileName));
        Assert.Equal(new[] { "for {{{REDACTED-email-address}}} notes.zip" },
            redacted.Report.RemovedAttachments.Select(p => p.FileName));
        Assert.Contains(redacted.Fields, f => f.Label == EmailFilterService.FilenameLabel);

        // Removed by the policy, the names are reported redacted.
        var removed = Filter(EmailPolicy("{\"attachments\":\"remove\"}"), Bytes(input));
        Assert.Equal(new[] { "SSN {{{REDACTED-ssn}}}.pdf", "for {{{REDACTED-email-address}}} notes.zip" },
            removed.Report.RemovedAttachments.Select(p => p.FileName));

        // Kept uninspected, an attachment keeps its name, and is reported by it.
        var kept = Filter(EmailPolicy("{\"attachments\":\"keep\"}"), Bytes(input));
        Assert.Equal(named, kept.Report.UninspectedAttachments[0].FileName);
        Assert.DoesNotContain(kept.Fields, f => f.Label == EmailFilterService.FilenameLabel);
    }

    [Fact]
    public void RedactsTheFilenameOfAForwardedMessage()
    {
        var forwarded = Nested(Message("Inner", Text("Inner.", "plain")));
        forwarded.ContentDisposition = new ContentDisposition(ContentDisposition.Attachment)
            { FileName = "Results for " + EmailAddress + ".eml" };
        var input = Message("Outer", Multipart("mixed", Text("Outer.", "plain"), forwarded));

        var result = Filter(EmailPolicy("{\"attachments\":\"redact\"}"), Bytes(input));

        Assert.DoesNotContain(EmailAddress, Eml(result.Document));
        Assert.Contains("Inner.", AllText(Parse(result.Document)));
    }

    [Fact]
    public void RecognizesAnUnnamedGenericAttachmentByItsContent()
    {
        var unnamed = new MimePart("application", "octet-stream")
        {
            Content = new MimeContent(new MemoryStream(Docx("Write to " + EmailAddress))),
            ContentDisposition = new ContentDisposition(ContentDisposition.Attachment),
            ContentTransferEncoding = ContentEncoding.Base64
        };
        var input = Message("Files", Multipart("mixed", Text("Attached.", "plain"), unnamed));

        var result = Filter(EmailPolicy("{\"attachments\":\"redact\"}"), Bytes(input));
        var attachment = Assert.Single(Attachments(Parse(result.Document)));

        Assert.DoesNotContain(EmailAddress, PackageXml(Content(attachment)));
        Assert.Empty(result.Report.RemovedAttachments);
    }

    [Fact]
    public void RemovesAnAttachmentThatCannotBeRedacted()
    {
        var input = Message("Files", Multipart("mixed", Text("Attached.", "plain"),
            Attachment("damaged.pdf", "application/pdf", Encoding.ASCII.GetBytes("%PDF-not really"))));

        var result = Filter(EmailPolicy("{\"attachments\":\"redact\"}"), Bytes(input));

        Assert.Empty(Attachments(Parse(result.Document)));
        Assert.Equal(EmailRemovalReason.RedactionFailed, result.Report.RemovedAttachments[0].Reason);
    }

    [Fact]
    public void AMessageWhoseWholeBodyIsARemovedAttachmentIsLeftWithAnEmptyBody()
    {
        var input = Message("File", Attachment("report.pdf", "application/pdf", Pdf("SSN " + Ssn)));

        var result = Filter(EmailPolicy(), Bytes(input));
        var output = Parse(result.Document);

        Assert.Equal("text/plain", output.Body!.ContentType.MimeType);
        Assert.DoesNotContain("report.pdf", Eml(result.Document));
        Assert.Single(result.Report.RemovedAttachments);
    }

    // --- Signed and encrypted ----------------------------------------------------------------------

    [Theory]
    [InlineData("application/pkcs7-signature")]
    [InlineData("application/pgp-signature")]
    public void DropsTheSignatureOfASignedMessageAndReportsIt(string signatureType)
    {
        var signed = Multipart("signed", Text("Signed body " + EmailAddress + ".", "plain"),
            Attachment("smime.p7s", signatureType, new byte[] { 1, 2, 3 }));
        signed.ContentType.Parameters.Add("protocol", signatureType);
        var input = Message("Signed", signed);

        var result = Filter(EmailPolicy(), Bytes(input));
        var output = Parse(result.Document);

        Assert.NotEqual("multipart/signed", output.Body!.ContentType.MimeType);
        Assert.DoesNotContain(signatureType, Eml(result.Document));
        Assert.DoesNotContain(EmailAddress, AllText(output));
        Assert.Contains("Signed body", AllText(output));
        var dropped = Assert.Single(result.Report.DroppedSignatures);
        Assert.Equal(signatureType, dropped.ContentType);
    }

    [Fact]
    public void DropsTheSignatureOfASignedPartInsideAMultipart()
    {
        var signed = Multipart("signed", Text("Signed body " + EmailAddress + ".", "plain"),
            Attachment("smime.p7s", "application/pkcs7-signature", new byte[] { 1, 2, 3 }));
        var input = Message("Signed", Multipart("mixed", Text("Cover.", "plain"), signed));

        var result = Filter(EmailPolicy(), Bytes(input));
        var raw = Eml(result.Document);

        Assert.DoesNotContain("multipart/signed", raw);
        Assert.DoesNotContain(EmailAddress, raw);
        Assert.Contains("Signed body", AllText(Parse(result.Document)));
        Assert.Single(result.Report.DroppedSignatures);
    }

    [Fact]
    public void RefusesAnEncryptedMessage()
    {
        var smime = Message("Encrypted", new MimePart(ContentType.Parse("application/pkcs7-mime; smime-type=enveloped-data"))
        {
            Content = new MimeContent(new MemoryStream(new byte[] { 1, 2, 3 })),
            ContentTransferEncoding = ContentEncoding.Base64
        });

        var pgpMultipart = Multipart("encrypted",
            Attachment("version.asc", "application/pgp-encrypted", Encoding.ASCII.GetBytes("Version: 1")),
            Attachment("encrypted.asc", "application/octet-stream", Encoding.ASCII.GetBytes("data")));
        pgpMultipart.ContentType.Parameters.Add("protocol", "application/pgp-encrypted");
        var pgp = Message("Encrypted", pgpMultipart);

        var inline = Message("Encrypted", Text("-----BEGIN PGP MESSAGE-----\nhQEMA\n-----END PGP MESSAGE-----", "plain"));

        var nestedEncrypted = Message("Outer", Multipart("mixed", Text("See below.", "plain"), Nested(smime)));

        foreach (var input in new[] { smime, pgp, inline, nestedEncrypted })
        {
            var eml = Bytes(input);
            Assert.Throws<EncryptedEmailException>(() => Filter(EmailPolicy(), eml));
        }
    }

    // --- Inline images -----------------------------------------------------------------------------

    private static MimePart InlineImage()
    {
        var image = new MimePart("image", "png")
        {
            Content = new MimeContent(new MemoryStream(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' })),
            ContentDisposition = new ContentDisposition(ContentDisposition.Inline),
            ContentTransferEncoding = ContentEncoding.Base64,
            ContentId = "image001.png@01D9A1B2.C3D4E5F0"
        };
        return image;
    }

    private static MimeMessage WithInlineImage() => Message("Picture", Multipart("related",
        Text("<p>Logo <img src=\"cid:image001.png@01D9A1B2.C3D4E5F0\"></p>", "html"), InlineImage()));

    [Fact]
    public void RemovesInlineImagesAndNeutralizesTheirReferences()
    {
        var result = Filter(EmailPolicy("{\"inlineImages\":\"remove\"}"), Bytes(WithInlineImage()));
        var all = AllText(Parse(result.Document));

        Assert.DoesNotContain("cid:", all);
        Assert.Contains("about:blank", all);
        Assert.DoesNotContain("image/png", Eml(result.Document));
        Assert.Equal(new[] { "image/png" }, result.Report.RemovedInlineImages.Select(p => p.ContentType));
        Assert.Empty(result.Report.UninspectedInlineImages);
    }

    [Fact]
    public void KeepsInlineImagesAndReportsThemUninspected()
    {
        var result = Filter(EmailPolicy("{\"inlineImages\":\"keep\"}"), Bytes(WithInlineImage()));

        var image = Assert.Single(result.Report.UninspectedInlineImages);
        Assert.Equal("image/png", image.ContentType);
        Assert.Contains("cid:image001.png@01D9A1B2.C3D4E5F0", AllText(Parse(result.Document)));
        Assert.Empty(result.Report.RemovedInlineImages);
    }

    [Fact]
    public void AValueInsideACidReferenceIsLeftAlone()
    {
        var input = Message("Picture", Multipart("related",
            Text("<p>Write to " + EmailAddress + " <img src=\"cid:" + EmailAddress + "\"></p>", "html"),
            InlineImage()));

        var result = Filter(EmailPolicy("{\"inlineImages\":\"keep\"}"), Bytes(input));
        var html = Parse(result.Document).HtmlBody;

        Assert.Contains("Write to {{{REDACTED-email-address}}}", html);
        Assert.Contains("cid:" + EmailAddress, html);
    }

    private static MimeMessage WithAttachmentAndInlineImage() => Message("Files", Multipart("mixed",
        Multipart("related", Text("<p>Logo <img src=\"cid:image001.png@01D9A1B2.C3D4E5F0\"></p>", "html"), InlineImage()),
        Attachment("report.pdf", "application/pdf", Pdf("SSN " + Ssn))));

    [Fact]
    public void RemovesAttachmentsAndInlineImagesWithoutEmailSettings()
    {
        var result = Filter(EmailPolicy(), Bytes(WithAttachmentAndInlineImage()));
        var eml = Eml(result.Document);
        var all = AllText(Parse(result.Document));

        Assert.Empty(Attachments(Parse(result.Document)));
        Assert.DoesNotContain("report.pdf", eml);
        Assert.DoesNotContain("image/png", eml);
        Assert.DoesNotContain("cid:", all);
        Assert.Contains("about:blank", all);

        var report = result.Report;
        Assert.Equal(new[] { "report.pdf" }, report.RemovedAttachments.Select(p => p.FileName));
        Assert.Equal(EmailRemovalReason.Policy, report.RemovedAttachments[0].Reason);
        Assert.Equal(new[] { "image/png" }, report.RemovedInlineImages.Select(p => p.ContentType));
        Assert.Empty(report.UninspectedAttachments);
        Assert.Empty(report.UninspectedInlineImages);
        Assert.True(report.HasNotices);
    }

    [Fact]
    public void KeepsAttachmentsAndInlineImagesWhenTheyAreSetToKeep()
    {
        var result = Filter(EmailPolicy("{\"attachments\":\"keep\",\"inlineImages\":\"keep\"}"),
            Bytes(WithAttachmentAndInlineImage()));

        Assert.Equal(new[] { "report.pdf" }, Attachments(Parse(result.Document)).Select(a => a.FileName));
        Assert.Contains("cid:image001.png@01D9A1B2.C3D4E5F0", AllText(Parse(result.Document)));

        var report = result.Report;
        Assert.Equal(new[] { "report.pdf" }, report.UninspectedAttachments.Select(p => p.FileName));
        Assert.Equal(new[] { "image/png" }, report.UninspectedInlineImages.Select(p => p.ContentType));
        Assert.Empty(report.RemovedAttachments);
        Assert.Empty(report.RemovedInlineImages);
    }

    [Fact]
    public void InlineImagesAreIndependentOfAttachments()
    {
        var removeImagesOnly = Filter(EmailPolicy("{\"attachments\":\"keep\",\"inlineImages\":\"remove\"}"),
            Bytes(WithAttachmentAndInlineImage()));
        Assert.Equal(new[] { "report.pdf" }, removeImagesOnly.Report.UninspectedAttachments.Select(p => p.FileName));
        Assert.Single(removeImagesOnly.Report.RemovedInlineImages);
        Assert.DoesNotContain("cid:", AllText(Parse(removeImagesOnly.Document)));

        var removeAttachmentsOnly = Filter(EmailPolicy("{\"attachments\":\"remove\",\"inlineImages\":\"keep\"}"),
            Bytes(WithAttachmentAndInlineImage()));
        Assert.Single(removeAttachmentsOnly.Report.RemovedAttachments);
        Assert.Single(removeAttachmentsOnly.Report.UninspectedInlineImages);
        Assert.Contains("cid:image001.png", AllText(Parse(removeAttachmentsOnly.Document)));
    }

    // --- Service contract --------------------------------------------------------------------------

    [Fact]
    public void RefusesInputThatIsNotAnEmailMessage()
    {
        foreach (var input in new[]
                 {
                     Array.Empty<byte>(), Pdf("SSN " + Ssn), Docx("Text"),
                     Encoding.UTF8.GetBytes("Just some text.\nOn two lines."),
                     Encoding.UTF8.GetBytes("Note: this is not mail\n\nBody.")
                 })
        {
            var e = Assert.ThrowsAny<ArgumentException>(() => Filter(EmailPolicy(), input));
            Assert.IsNotType<EncryptedEmailException>(e);
        }
    }

    [Theory]
    [InlineData(100, false)]
    [InlineData(5000, true)]
    public void RefusesAMessageNestedTooDeeply(int depth, bool refused)
    {
        var eml = new StringBuilder("From: a@example.com\r\nMIME-Version: 1.0\r\n");
        for (var i = 0; i < depth; i++)
            eml.Append("Content-Type: multipart/mixed; boundary=\"b").Append(i).Append("\"\r\n\r\n--b").Append(i).Append("\r\n");
        eml.Append("Content-Type: text/plain\r\n\r\nSSN ").Append(Ssn).Append("\r\n");
        for (var i = depth - 1; i >= 0; i--)
            eml.Append("--b").Append(i).Append("--\r\n");
        var input = Encoding.UTF8.GetBytes(eml.ToString());

        if (refused)
            Assert.ThrowsAny<ArgumentException>(() => Filter(EmailPolicy(), input));
        else
            Assert.DoesNotContain(Ssn, Eml(Filter(EmailPolicy(), input).Document));
    }

    [Fact]
    public void CountsAnHtmlBodysTokensOnce()
    {
        const string markup = "<p>one two three four</p>";

        var html = Filter(EmailPolicy(), Bytes(Message("Hello", Text(markup, "html"))));
        var plain = Filter(EmailPolicy(), Bytes(Message("Hello", Text(markup, "plain"))));

        Assert.True(plain.Tokens > 0);
        Assert.Equal(plain.Tokens, html.Tokens);
    }

    [Fact]
    public void DisabledIdentifiersLeaveTheTextUnchanged()
    {
        var policy = PolicySerializer.DeserializeFromJson(
            "{\"identifiers\":{\"emailAddress\":{\"enabled\":false},\"ssn\":{\"enabled\":false}}}");
        var input = Message("SSN " + Ssn, Text("Write to " + EmailAddress + ".", "plain"));

        var result = Filter(policy, Bytes(input));

        Assert.Empty(result.Spans);
        Assert.Equal("SSN " + Ssn, Parse(result.Document).Subject);
        Assert.Contains("Write to " + EmailAddress + ".", Parse(result.Document).TextBody);
    }
}
