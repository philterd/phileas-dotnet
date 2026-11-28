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
using MimeKit;
using Phileas.Model;
using Phileas.Services.Email;
using Xunit;
using static Phileas.Tests.Email.EmailFixtures;

namespace Phileas.Tests.Email;

/// <summary>
///     Which attachments <c>attachments: redact</c> recognizes and how plain-text ones are read and written, ported
///     from the Java <c>EmailAttachmentTypesTest</c> (philterd/phileas#550). RTF and CSV attachments are recognized
///     but removed as an unsupported type until this library redacts those formats (#222, #230).
/// </summary>
public class EmailAttachmentTypeTests
{
    private static readonly Encoding Latin1 = Encoding.Latin1;

    private static MimeMessage WithAttachments(params MimeEntity[] attachments)
    {
        var parts = new List<MimeEntity> { Text("Body " + EmailAddress + ".", "plain") };
        parts.AddRange(attachments);
        var message = new MimeMessage();
        message.Subject = "Files";
        message.From.Add(MailboxAddress.Parse("sender@example.net"));
        message.To.Add(MailboxAddress.Parse("recipient@example.net"));
        message.Body = Multipart("mixed", parts.ToArray());
        return message;
    }

    private static EmailFilterResult Redact(MimeMessage message, string attachments = "redact") =>
        Filter(EmailPolicy("{\"attachments\":\"" + attachments + "\"}"), Bytes(message));

    private static List<string> Removed(EmailFilterResult result) =>
        result.Report.RemovedAttachments.Select(p => p.FileName + "|" + p.Reason).ToList();

    // A message with one attachment part written exactly as given, so it can declare no charset.
    private static byte[] Raw(string contentType, string fileName, byte[] content) => Encoding.UTF8.GetBytes(
        "From: sender@example.net\r\nTo: recipient@example.net\r\nSubject: Files\r\nMIME-Version: 1.0\r\n"
        + "Content-Type: multipart/mixed; boundary=\"b\"\r\n\r\n"
        + "--b\r\nContent-Type: text/plain; charset=utf-8\r\n\r\nBody.\r\n"
        + "--b\r\nContent-Type: " + contentType + "\r\nContent-Disposition: attachment; filename=\"" + fileName + "\"\r\n"
        + "Content-Transfer-Encoding: base64\r\n\r\n" + Convert.ToBase64String(content) + "\r\n--b--\r\n");

    [Fact]
    public void APlainTextAttachmentIsRedactedInItsDeclaredCharsetOrElseUtf8()
    {
        var text = "Caf\u00e9 notes: " + EmailAddress;
        var redacted = "Caf\u00e9 notes: {{{REDACTED-email-address}}}";

        var declared = Redact(WithAttachments(Attachment("notes.txt", "text/plain; charset=ISO-8859-1", Latin1.GetBytes(text))));
        var part = Attachments(Parse(declared.Document))[0];
        Assert.Equal("notes.txt", part.FileName);
        Assert.Equal("text/plain", part.ContentType.MimeType);
        Assert.Equal(Latin1.GetBytes(redacted), Content(part));
        Assert.Equal("ISO-8859-1", part.ContentType.Charset, ignoreCase: true);

        var undeclared = Filter(EmailPolicy("{\"attachments\":\"redact\"}"),
            Raw("text/plain; name=notes.txt", "notes.txt", Encoding.UTF8.GetBytes(text)));
        var undeclaredPart = Attachments(Parse(undeclared.Document))[0];
        Assert.Equal(Encoding.UTF8.GetBytes(redacted), Content(undeclaredPart));
        Assert.Equal("UTF-8", undeclaredPart.ContentType.Charset, ignoreCase: true);

        // The body is still redacted as body text, not as an attachment.
        Assert.Equal("Body {{{REDACTED-email-address}}}.", ((TextPart)((Multipart)Parse(declared.Document).Body!)[0]).Text);

        // A .txt file sent with the generic type is plain text too, and is refused if it is not valid text.
        var generic = Redact(WithAttachments(
            Attachment("notes.txt", "application/octet-stream", Encoding.UTF8.GetBytes(text)),
            Attachment("binary.txt", "application/octet-stream", new byte[] { (byte)'h', (byte)'i', 0xFF })));
        var genericPart = Assert.Single(Attachments(Parse(generic.Document)));
        Assert.Equal(Encoding.UTF8.GetBytes(redacted), Content(genericPart));
        // A part that is not text gets no charset.
        Assert.Null(genericPart.ContentType.Charset);
        Assert.Equal(new[] { "binary.txt|RedactionFailed" }, Removed(generic));
    }

    [Fact]
    public void AnAttachmentItsRedactionRefusesIsRemovedAndReported()
    {
        var result = Redact(WithAttachments(
            Attachment("bad.txt", "text/plain; charset=UTF-8", new byte[] { (byte)'h', (byte)'i', 0xFF }),
            Attachment("unknown.txt", "text/plain; charset=x-no-such-charset", Encoding.UTF8.GetBytes(EmailAddress)),
            Attachment("damaged.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
                Encoding.UTF8.GetBytes(EmailAddress))));

        Assert.Equal(new[] { "bad.txt|RedactionFailed", "unknown.txt|RedactionFailed", "damaged.docx|RedactionFailed" },
            Removed(result));
        Assert.Empty(Attachments(Parse(result.Document)));
        Assert.DoesNotContain(EmailAddress, Eml(result.Document));
    }

    [Fact]
    public void RtfAndCsvAttachmentsAreRemovedAsUnsupportedUntilThisLibraryRedactsThem()
    {
        var result = Redact(WithAttachments(
            Attachment("people.csv", "text/csv", Encoding.UTF8.GetBytes("Email\n" + EmailAddress + "\n")),
            Attachment("letter.rtf", "application/rtf", Latin1.GetBytes("{\\rtf1 Write to " + EmailAddress + ".}")),
            Attachment("memo.rtf", "text/rtf", Latin1.GetBytes("{\\rtf1 Hi.}"))));

        Assert.Equal(new[] { "people.csv|UnsupportedType", "letter.rtf|UnsupportedType", "memo.rtf|UnsupportedType" },
            Removed(result));
        Assert.Empty(Attachments(Parse(result.Document)));
        Assert.DoesNotContain(EmailAddress, Eml(result.Document));
    }

    [Fact]
    public void KeepAndRemoveAreUnchangedAndOtherTypesAreStillRemoved()
    {
        MimeEntity[] Parts() => new MimeEntity[]
        {
            Attachment("people.csv", "text/csv", Encoding.UTF8.GetBytes("Email\n" + EmailAddress + "\n")),
            Attachment("letter.rtf", "application/rtf", Latin1.GetBytes("{\\rtf1 Hi.}")),
            Attachment("notes.txt", "text/plain", Encoding.UTF8.GetBytes("Hi."))
        };

        var kept = Redact(WithAttachments(Parts()), "keep");
        Assert.Equal(new[] { "people.csv", "letter.rtf", "notes.txt" },
            kept.Report.UninspectedAttachments.Select(p => p.FileName));
        Assert.Contains(EmailAddress, Encoding.UTF8.GetString(Content(Attachments(Parse(kept.Document))[0])));

        var removed = Redact(WithAttachments(Parts()), "remove");
        Assert.Empty(Attachments(Parse(removed.Document)));

        var others = Redact(WithAttachments(
            Attachment("photo.png", "image/png", new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }),
            Attachment("archive.zip", "application/zip", new byte[] { (byte)'P', (byte)'K', 3, 4 }),
            Attachment("old.doc", "application/msword", new byte[] { 1, 2, 3 }),
            Attachment("old.xls", "application/vnd.ms-excel", new byte[] { 1, 2, 3 })));
        Assert.Equal(new[]
        {
            "photo.png|UnsupportedType", "archive.zip|UnsupportedType", "old.doc|UnsupportedType",
            "old.xls|UnsupportedType"
        }, Removed(others));
    }

    [Theory]
    [InlineData("text/plain", "notes", "PlainText")]
    [InlineData("application/octet-stream", "notes.txt", "PlainText")]
    [InlineData("text/csv", null, "Csv")]
    [InlineData("application/octet-stream", "people.csv", "Csv")]
    [InlineData("application/rtf", null, "Rtf")]
    [InlineData("text/rtf", null, "Rtf")]
    [InlineData("application/octet-stream", "letter.rtf", "Rtf")]
    [InlineData("application/pdf", null, "Pdf")]
    [InlineData("application/octet-stream", "report.PDF", "Pdf")]
    [InlineData("application/octet-stream", "letter.docx", "Docx")]
    [InlineData("application/octet-stream", "sheet.xlsx", "Xlsx")]
    [InlineData("application/zip", "archive.zip", null)]
    [InlineData("application/msword", "old.doc", null)]
    [InlineData("application/octet-stream", "data.bin", null)]
    public void RecognizesAttachmentTypesByMediaTypeAndFilename(string type, string? fileName, string? expected)
    {
        var actual = EmailRedactor.DocumentType(type, fileName, Array.Empty<byte>());
        Assert.Equal(expected, actual?.ToString());
    }

    [Fact]
    public void RecognizesAnUnnamedGenericAttachmentByItsContent()
    {
        Assert.Equal(EmailDocumentType.Rtf,
            EmailRedactor.DocumentType("application/octet-stream", null, Latin1.GetBytes("{\\rtf1 Hi.}")));
        Assert.Equal(EmailDocumentType.Pdf,
            EmailRedactor.DocumentType("application/octet-stream", null, Pdf("Hi.")));
        Assert.Equal(EmailDocumentType.Docx,
            EmailRedactor.DocumentType("application/octet-stream", null, Docx("Hi.")));
        Assert.Equal(EmailDocumentType.Xlsx,
            EmailRedactor.DocumentType("application/octet-stream", null, Xlsx("Hi.")));
        // A named file is judged by its name, not its content.
        Assert.Null(EmailRedactor.DocumentType("application/octet-stream", "data.bin", Latin1.GetBytes("{\\rtf1 Hi.}")));
        Assert.Null(EmailRedactor.DocumentType("application/octet-stream", null, new byte[] { 1, 2, 3 }));
    }

    [Fact]
    public void APlainTextBodyPartStaysBodyText()
    {
        // text/plain with no attachment disposition and no filename is the body, whatever the attachments setting.
        var message = WithAttachments(Text("Second body " + EmailAddress + ".", "plain"));

        var result = Redact(message, "remove");

        Assert.Empty(result.Report.RemovedAttachments);
        Assert.Contains("Second body {{{REDACTED-email-address}}}.", AllText(Parse(result.Document)));
        Assert.Equal(2, result.Fields.Count(f => f.Label == "Body (text)"));
    }
}
