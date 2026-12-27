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

using System.IO.Compression;
using System.Text;
using MimeKit;
using Phileas.Policy;
using Phileas.Services.Email;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using PhileasPolicy = Phileas.Policy.Policy;

namespace Phileas.Tests.Email;

/// <summary>Messages and attachments generated for the email tests. None is taken from real correspondence.</summary>
internal static class EmailFixtures
{
    public const string Ssn = "123-45-6789";
    public const string EmailAddress = "pat@example.com";
    public const string OtherEmail = "lee@example.org";

    /// <summary>A policy with the email address and SSN identifiers and the given <c>config.email</c>, if any.</summary>
    public static PhileasPolicy EmailPolicy(string? email = null, string extraConfig = "") =>
        PolicySerializer.DeserializeFromJson("{\"identifiers\":{\"emailAddress\":{},\"ssn\":{}},\"config\":{"
                                             + (email == null ? "" : "\"email\":" + email)
                                             + (email != null && extraConfig.Length > 0 ? "," : "")
                                             + extraConfig + "}}");

    public static EmailFilterResult Filter(PhileasPolicy policy, byte[] input) =>
        new EmailFilterService().Filter(policy, "context", input);

    public static MimeMessage Message(string subject, MimeEntity? body)
    {
        var message = new MimeMessage();
        message.Subject = subject;
        message.From.Add(MailboxAddress.Parse("Pat Sender <" + EmailAddress + ">"));
        message.To.Add(MailboxAddress.Parse("Lee Recipient <" + OtherEmail + ">"));
        message.Cc.Add(MailboxAddress.Parse("copy@example.net"));
        message.Body = body ?? Text("", "plain");
        return message;
    }

    public static TextPart Text(string text, string subtype)
    {
        var part = new TextPart(subtype);
        part.SetText(Encoding.UTF8, text);
        return part;
    }

    public static MimePart Attachment(string fileName, string type, byte[] content)
    {
        var part = new MimePart(ContentType.Parse(type))
        {
            Content = new MimeContent(new MemoryStream(content)),
            ContentDisposition = new ContentDisposition(ContentDisposition.Attachment),
            ContentTransferEncoding = ContentEncoding.Base64
        };
        part.FileName = fileName;
        return part;
    }

    public static Multipart Multipart(string subtype, params MimeEntity[] parts)
    {
        var multipart = new Multipart(subtype);
        foreach (var part in parts)
            multipart.Add(part);
        return multipart;
    }

    public static MessagePart Nested(MimeMessage message) => new("rfc822") { Message = Parse(Bytes(message)) };

    public static byte[] Bytes(MimeMessage message)
    {
        using var output = new MemoryStream();
        message.WriteTo(output);
        return output.ToArray();
    }

    public static MimeMessage Parse(byte[] eml) => MimeMessage.Load(new MemoryStream(eml));

    public static string Eml(byte[] eml) => Encoding.UTF8.GetString(eml);

    /// <summary>Every header and every piece of text in a message and the messages nested in it, decoded.</summary>
    public static string AllText(MimeMessage message)
    {
        var text = new StringBuilder();
        foreach (var header in message.Headers)
            text.Append(header.Field).Append(": ").Append(header.Value).Append('\n');
        if (message.Body != null)
            AllText(message.Body, text);
        return text.ToString();
    }

    private static void AllText(MimeEntity entity, StringBuilder text)
    {
        foreach (var header in entity.Headers)
            text.Append(header.Field).Append(": ").Append(header.Value).Append('\n');
        switch (entity)
        {
            case Multipart multipart:
                foreach (var child in multipart)
                    AllText(child, text);
                break;
            case MessagePart { Message: { } nested }:
                text.Append(AllText(nested));
                break;
            case TextPart textPart:
                text.Append(textPart.Text).Append('\n');
                break;
            case MimePart part when part.ContentType.MediaType is "text" or "message":
                text.Append(Encoding.UTF8.GetString(Content(part))).Append('\n');
                break;
        }
    }

    /// <summary>The first message nested in a message's top-level multipart.</summary>
    public static MimeMessage InnerMessage(MimeMessage message) =>
        ((Multipart)message.Body!).OfType<MessagePart>().First().Message!;

    /// <summary>The parts in a message's top-level multipart with an attachment disposition.</summary>
    public static List<MimePart> Attachments(MimeMessage message) =>
        message.Body is Multipart multipart
            ? multipart.OfType<MimePart>().Where(p => p.IsAttachment).ToList()
            : new List<MimePart>();

    public static byte[] Content(MimePart part)
    {
        using var output = new MemoryStream();
        part.Content!.DecodeTo(output);
        return output.ToArray();
    }

    // --- Documents -----------------------------------------------------------------------------

    public static byte[] Pdf(string line)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        builder.AddPage(612, 792).AddText(line, 12, new PdfPoint(72, 700), font);
        return builder.Build();
    }

    /// <summary>The text of every page of a PDF. A redacted PDF is rasterized, so it has none.</summary>
    public static string PdfText(byte[] pdf)
    {
        using var document = UglyToad.PdfPig.PdfDocument.Open(pdf);
        return string.Join("\n", document.GetPages().Select(p => p.Text));
    }

    private const string RelsNs = "http://schemas.openxmlformats.org/package/2006/relationships";

    private const string OfficeDocument =
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument";

    public static byte[] Docx(string paragraph) => Zip(new Dictionary<string, string>
    {
        ["[Content_Types].xml"] =
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"
            + "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>"
            + "<Default Extension=\"xml\" ContentType=\"application/xml\"/>"
            + "<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/></Types>",
        ["_rels/.rels"] = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Relationships xmlns=\"" + RelsNs + "\">"
                          + "<Relationship Id=\"rId1\" Type=\"" + OfficeDocument +
                          "\" Target=\"word/document.xml\"/></Relationships>",
        ["word/document.xml"] =
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?><w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\">"
            + "<w:body><w:p><w:r><w:t xml:space=\"preserve\">" + paragraph + "</w:t></w:r></w:p></w:body></w:document>"
    });

    public static byte[] Xlsx(string cell) => Zip(new Dictionary<string, string>
    {
        ["[Content_Types].xml"] =
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"
            + "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>"
            + "<Default Extension=\"xml\" ContentType=\"application/xml\"/>"
            + "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>"
            + "<Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/></Types>",
        ["_rels/.rels"] = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Relationships xmlns=\"" + RelsNs + "\">"
                          + "<Relationship Id=\"rId1\" Type=\"" + OfficeDocument +
                          "\" Target=\"xl/workbook.xml\"/></Relationships>",
        ["xl/workbook.xml"] =
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" "
            + "xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"Sheet1\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>",
        ["xl/_rels/workbook.xml.rels"] = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Relationships xmlns=\"" + RelsNs + "\">"
                                         + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/></Relationships>",
        ["xl/worksheets/sheet1.xml"] =
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">"
            + "<sheetData><row r=\"1\"><c r=\"A1\" t=\"inlineStr\"><is><t>" + cell +
            "</t></is></c></row></sheetData></worksheet>"
    });

    /// <summary>The text of every XML entry in a zip package.</summary>
    public static string PackageXml(byte[] package)
    {
        var xml = new StringBuilder();
        using var zip = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read);
        foreach (var entry in zip.Entries.Where(e => e.FullName.EndsWith(".xml", StringComparison.Ordinal)))
        {
            using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
            xml.Append(reader.ReadToEnd());
        }

        return xml.ToString();
    }

    private static byte[] Zip(Dictionary<string, string> entries)
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            foreach (var (name, content) in entries)
            {
                using var stream = zip.CreateEntry(name).Open();
                stream.Write(Encoding.UTF8.GetBytes(content));
            }
        }

        return output.ToArray();
    }

    // --- Outlook .msg --------------------------------------------------------------------------

    public sealed record MsgRecipient(string Name, string Email, int Type);

    public sealed record MsgAttachment(string Name, byte[] Data, bool Inline = false, string ContentId = "");

    /// <summary>An Outlook message written with MsgKit. Recipient type 1 is To, 2 Cc, and 3 Bcc.</summary>
    public static byte[] Msg(string subject, string fromName, string fromEmail, IEnumerable<MsgRecipient> recipients,
        string? textBody, string? rtfBody, string? htmlBody = null, IEnumerable<MsgAttachment>? attachments = null)
    {
        using var email = new MsgKit.Email(new MsgKit.Sender(fromEmail, fromName), subject);
        foreach (var recipient in recipients)
        {
            switch (recipient.Type)
            {
                case 2:
                    email.Recipients.AddCc(recipient.Email, recipient.Name);
                    break;
                case 3:
                    email.Recipients.AddBcc(recipient.Email, recipient.Name);
                    break;
                default:
                    email.Recipients.AddTo(recipient.Email, recipient.Name);
                    break;
            }
        }

        if (textBody != null) email.BodyText = textBody;
        if (rtfBody != null) email.BodyRtf = rtfBody;
        if (htmlBody != null) email.BodyHtml = htmlBody;
        foreach (var attachment in attachments ?? Array.Empty<MsgAttachment>())
            email.Attachments.Add(new MemoryStream(attachment.Data), attachment.Name, -1, attachment.Inline,
                attachment.ContentId);

        using var output = new MemoryStream();
        email.Save(output);
        return output.ToArray();
    }

    public static readonly MsgRecipient[] Recipients =
    {
        new("Lee Recipient", OtherEmail, 1),
        new("Copy Person", "copy@example.net", 2),
        new("Hidden Person", "hidden@example.net", 3)
    };
}
