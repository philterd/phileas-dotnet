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
using System.Text.RegularExpressions;
using MimeKit;
using Phileas.Model;
using EmailSettings = Phileas.Policy.Email;
using Phileas.Policy;

namespace Phileas.Services.Email;

/// <summary>The kinds of document an email attachment can be redacted as.</summary>
internal enum EmailDocumentType
{
    Pdf,
    Docx,
    Xlsx,
    Csv,
    Rtf,
    PlainText
}

/// <summary>
///     Redacts an email message (<c>.eml</c>, or an Outlook <c>.msg</c> read as MIME) and writes it out as
///     <c>.eml</c>. The policy's <c>config.email</c> decides which headers are removed and what happens to
///     attachments and inline images; the text fields (Subject, From, To, Cc, Thread-Topic, Keywords, Comments, and
///     every text body part) are redacted by a field redactor. Fields are numbered in a fixed order: each message's
///     redacted headers, then its body parts and attachment filenames in document order, with a nested message's
///     fields where the message is. Mirrors the Java <c>EmailRedactor</c>.
/// </summary>
internal static class EmailRedactor
{
    private static readonly HashSet<string> TechnicalHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "received", "return-path", "message-id", "user-agent", "x-mailer", "x-mimeole", "dkim-signature",
        "authentication-results", "received-spf", "autocrypt"
    };

    // Addresses of people other than the sender and the visible recipients, and where receipts go.
    private static readonly HashSet<string> IdentityHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "bcc", "reply-to", "sender", "delivered-to", "disposition-notification-to", "return-receipt-to"
    };

    // The headers redacted by the policy's identifiers, in field order. Outlook copies the Subject into
    // Thread-Topic, and Keywords and Comments are free text; they come after the others so the others keep their
    // numbers.
    private static readonly string[] RedactedHeaders =
        { "Subject", "From", "To", "Cc", "Thread-Topic", "Keywords", "Comments" };

    // Body parts that are read and redacted as plain text.
    private static readonly HashSet<string> PlainTextTypes = new(StringComparer.Ordinal)
    {
        "text/plain", "message/delivery-status", "message/disposition-notification", "text/rfc822-headers",
        "message/global-delivery-status", "message/global-headers", "message/global-disposition-notification"
    };

    private static readonly HashSet<string> EncryptedTypes = new(StringComparer.Ordinal)
    {
        "application/pkcs7-mime", "application/x-pkcs7-mime", "multipart/encrypted", "application/pgp-encrypted"
    };

    private const string PgpMessage = "-----BEGIN PGP MESSAGE-----";

    private const string NeutralizedReference = "about:blank";

    private const string DocxType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
    private const string XlsxType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    /// <summary>How deeply parts and messages may nest. Real mail stays far below it; a deeper message is refused.</summary>
    public const int MaxDepth = 100;

    // A MIME message has at least one of these; any other input is not taken for one.
    private static readonly HashSet<string> MessageHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "from", "to", "cc", "bcc", "subject", "date", "message-id", "mime-version", "received", "return-path",
        "sender", "reply-to", "in-reply-to", "references", "content-type"
    };

    // A header name is printable ASCII other than the colon.
    private static readonly Regex HeaderName = new("^[!-9;-~]+$", RegexOptions.CultureInvariant);

    private static readonly Lazy<bool> CodePages = new(() =>
    {
        // .NET ships only the Unicode, ASCII, and Latin-1 encodings. Mail declares many others, and MsgReader's
        // RTF parser needs Windows code pages: without them, nearly every Outlook message fails to read.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return true;
    });

    /// <summary>Registers the Windows code pages, once.</summary>
    public static void EnsureCodePages() => _ = CodePages.Value;

    /// <summary>What a field redactor did to one field: the redacted text and the spans applied, by offset into the field.</summary>
    public sealed record FieldRedaction(string Output, IReadOnlyList<Span> Spans);

    /// <summary>Redacts the text of one field: a header's decoded value, a body part's text (HTML as markup), or a filename.</summary>
    public delegate FieldRedaction FieldRedactor(int index, string text, bool html);

    /// <summary>
    ///     A redacted attachment. For a text type, <paramref name="Charset" /> is the character set it is written in,
    ///     and a part that declared none is labeled with it, so the label matches the bytes.
    /// </summary>
    public sealed record RedactedAttachment(byte[] Document, Encoding? Charset);

    /// <summary>
    ///     Redacts an attachment that is a supported document. Gets the attachment's filename (or its media type
    ///     when it has none), its bytes, its type, and the character set its part declares, or <see langword="null" />.
    /// </summary>
    public delegate RedactedAttachment AttachmentRedactor(string name, byte[] document, EmailDocumentType type,
        Encoding? charset);

    /// <summary>The redacted message, its fields with their spans, and what was left uninspected or taken out.</summary>
    public sealed record Result(byte[] Document, IReadOnlyList<(EmailField Field, IReadOnlyList<Span> Spans)> Fields,
        EmailReport Report);

    /// <summary>Redacts an email message.</summary>
    /// <param name="input">The <c>.eml</c> or <c>.msg</c> bytes.</param>
    /// <param name="settings">The policy's <c>config.email</c>.</param>
    /// <param name="fieldRedactor">Redacts each text field.</param>
    /// <param name="attachmentRedactor">Redacts supported attachments under <c>attachments: redact</c>.</param>
    /// <param name="supported">The attachment types <paramref name="attachmentRedactor" /> can redact.</param>
    /// <exception cref="EncryptedEmailException">The message, or a message nested in it, is encrypted.</exception>
    /// <exception cref="ArgumentException">The input is not an email message, or nests too deeply.</exception>
    public static Result Redact(byte[] input, EmailSettings settings, FieldRedactor fieldRedactor,
        AttachmentRedactor attachmentRedactor, IReadOnlySet<EmailDocumentType> supported)
    {
        EnsureCodePages();

        var message = Parse(input);
        var walk = new Walk(settings, fieldRedactor, attachmentRedactor, supported);

        // Refuse before changing anything, and find the inline images whose references must be neutralized.
        if (message.Body != null)
            walk.Inspect(message.Body, 0);

        walk.Message(message, 0);

        using var output = new MemoryStream();
        message.WriteTo(FormatOptions.Default, output);

        return new Result(output.ToArray(), walk.Fields, new EmailReport(walk.UninspectedAttachments,
            walk.UninspectedInlineImages, walk.RemovedAttachments, walk.RemovedInlineImages, walk.DroppedSignatures));
    }

    private static MimeMessage Parse(byte[] input)
    {
        if (MsgConverter.IsOle2(input))
            return MsgConverter.Convert(input);

        MimeMessage message;
        try
        {
            message = MimeMessage.Load(new MemoryStream(input, false));
        }
        catch (FormatException e)
        {
            throw new ArgumentException("The input is not an email message.", nameof(input), e);
        }

        var known = false;
        foreach (var header in message.Headers)
        {
            if (!HeaderName.IsMatch(header.Field))
                throw new ArgumentException("The input is not an email message.", nameof(input));
            known |= MessageHeaders.Contains(header.Field);
        }

        if (!known)
            throw new ArgumentException("The input is not an email message.", nameof(input));

        return message;
    }

    private enum Outcome
    {
        Keep,
        Remove
    }

    /// <summary>One pass over a message tree.</summary>
    private sealed class Walk(
        EmailSettings settings,
        FieldRedactor fieldRedactor,
        AttachmentRedactor attachmentRedactor,
        IReadOnlySet<EmailDocumentType> supported)
    {
        public readonly List<(EmailField Field, IReadOnlyList<Span> Spans)> Fields = new();
        public readonly List<EmailReportPart> UninspectedAttachments = new();
        public readonly List<EmailReportPart> UninspectedInlineImages = new();
        public readonly List<EmailReportPart> RemovedAttachments = new();
        public readonly List<EmailReportPart> RemovedInlineImages = new();
        public readonly List<EmailReportPart> DroppedSignatures = new();

        private readonly List<string> _removedContentIds = new();
        private readonly Dictionary<MimeEntity, string?> _redactedFileNames = new(ReferenceEqualityComparer.Instance);
        private int _messages;

        // A read-only pass: refuses an encrypted message, and notes the inline images to remove.
        public void Inspect(MimeEntity entity, int depth)
        {
            if (depth > MaxDepth)
                throw new ArgumentException(
                    $"The email message nests parts more than {MaxDepth} levels deep and was not processed.");

            var type = BaseType(entity);

            if (EncryptedTypes.Contains(type))
                throw new EncryptedEmailException(
                    $"The email message's content is encrypted or wrapped ({type}) and cannot be read, so it was not redacted.");

            switch (entity)
            {
                case Multipart multipart:
                    foreach (var child in multipart)
                        Inspect(child, depth + 1);
                    break;
                case MessagePart { Message: { } nested } when type == "message/rfc822":
                    if (nested.Body != null)
                        Inspect(nested.Body, depth + 1);
                    break;
                default:
                    if (IsBodyText(entity, type))
                    {
                        if (ReadText(entity, type).Contains(PgpMessage, StringComparison.Ordinal))
                            throw new EncryptedEmailException(
                                "The email message has a PGP-encrypted body, which cannot be read, so it was not redacted.");
                    }
                    else if (IsInlineImage(entity, type) && settings.InlineImages == EmailInlineImages.Remove
                                                         && !string.IsNullOrEmpty(entity.ContentId))
                    {
                        _removedContentIds.Add(entity.ContentId.Trim());
                    }

                    break;
            }
        }

        public void Message(MimeMessage message, int messageNumber)
        {
            RemoveHeaders(message);

            foreach (var name in RedactedHeaders)
                RedactHeader(message, name, messageNumber);

            if (message.Body != null
                && Content(message.Body, messageNumber, replacement => message.Body = replacement) == Outcome.Remove)
            {
                // The message's whole body was an attachment that is removed.
                message.Body = EmptyText();
            }
        }

        private void RemoveHeaders(MimeMessage message)
        {
            var headers = settings.Headers;
            for (var i = message.Headers.Count - 1; i >= 0; i--)
            {
                var name = message.Headers[i].Field;
                if ((headers.RemoveTechnical && (TechnicalHeaders.Contains(name)
                                                 || name.StartsWith("x-", StringComparison.OrdinalIgnoreCase)
                                                 || name.StartsWith("arc-", StringComparison.OrdinalIgnoreCase)))
                    || (headers.RemoveIdentity && (IdentityHeaders.Contains(name)
                                                   || name.StartsWith("resent-", StringComparison.OrdinalIgnoreCase)))
                    || (headers.RemoveDate && name.Equals("date", StringComparison.OrdinalIgnoreCase))
                    || (headers.RemoveSubject && (name.Equals("subject", StringComparison.OrdinalIgnoreCase)
                                                  || name.Equals("thread-topic", StringComparison.OrdinalIgnoreCase))))
                {
                    message.Headers.RemoveAt(i);
                }
            }
        }

        private void RedactHeader(MimeMessage message, string name, int messageNumber)
        {
            foreach (var header in message.Headers.Where(h => h.Field.Equals(name, StringComparison.OrdinalIgnoreCase))
                         .ToList())
            {
                var decoded = header.Value ?? string.Empty;
                if (string.IsNullOrWhiteSpace(decoded))
                    continue;

                var field = Field(messageNumber, name, false, decoded);
                if (field.Output == decoded)
                    continue;

                // A replacement cannot end the header or start another. The length is kept, so offsets hold.
                header.Value = field.Output.Replace('\r', ' ').Replace('\n', ' ');
            }
        }

        private EmailField Field(int messageNumber, string label, bool html, string text)
        {
            var index = Fields.Count;
            var redaction = fieldRedactor(index, text, html);
            var field = new EmailField(index, messageNumber, label, html, text, redaction.Output);
            Fields.Add((field, redaction.Spans));
            return field;
        }

        // Processes an entity. Returns Remove when the entity itself is to be removed from its parent; replace puts
        // another entity in its place.
        private Outcome Content(MimeEntity entity, int messageNumber, Action<MimeEntity> replace)
        {
            var type = BaseType(entity);

            if (type == "multipart/signed" && entity is Multipart signed)
            {
                // Replaced by the content it signs, since redacting invalidates the signature.
                for (var i = 1; i < signed.Count; i++)
                    DroppedSignatures.Add(ReportPart(signed[i], messageNumber, null));

                if (signed.Count == 0)
                    return Outcome.Keep;

                var content = signed[0];
                replace(content);
                return Content(content, messageNumber, replace);
            }

            switch (entity)
            {
                case Multipart multipart:
                    Multipart(multipart, messageNumber);
                    return Outcome.Keep;

                case MessagePart messagePart when type == "message/rfc822":
                    if (settings.Attachments == EmailAttachments.Remove && IsAttachment(entity))
                    {
                        RemovedAttachments.Add(ReportPart(entity, messageNumber, EmailRemovalReason.Policy));
                        return Outcome.Remove;
                    }

                    // A forwarded message's filename is often its subject.
                    var fileName = RedactedFileName(entity, messageNumber);
                    var number = ++_messages;
                    if (messagePart.Message != null)
                        Message(messagePart.Message, number);
                    Rename(entity, fileName);
                    return Outcome.Keep;
            }

            if (IsBodyText(entity, type))
            {
                BodyText(entity, type, messageNumber, replace);
                return Outcome.Keep;
            }

            if (IsInlineImage(entity, type))
            {
                if (settings.InlineImages == EmailInlineImages.Remove)
                {
                    RemovedInlineImages.Add(ReportPart(entity, messageNumber, null));
                    return Outcome.Remove;
                }

                UninspectedInlineImages.Add(UninspectedPart(entity, messageNumber));
                return Outcome.Keep;
            }

            return Attachment(entity, type, messageNumber, replace);
        }

        private void Multipart(Multipart multipart, int messageNumber)
        {
            var removed = new List<int>();
            for (var i = 0; i < multipart.Count; i++)
            {
                var index = i;
                if (Content(multipart[i], messageNumber, replacement => multipart[index] = replacement) == Outcome.Remove)
                    removed.Add(i);
            }

            for (var i = removed.Count - 1; i >= 0; i--)
                multipart.RemoveAt(removed[i]);

            // A multipart with no parts cannot be written.
            if (multipart.Count == 0)
                multipart.Add(EmptyText());
        }

        private void BodyText(MimeEntity entity, string type, int messageNumber, Action<MimeEntity> replace)
        {
            var html = type == "text/html";
            var original = ReadText(entity, type);
            var text = html && _removedContentIds.Count > 0 ? Neutralize(original) : original;

            var field = Field(messageNumber, html ? "Body (HTML)" : "Body (text)", html, text);

            if (field.Output == original)
                return;

            if (entity is TextPart textPart && type is "text/plain" or "text/html")
            {
                textPart.SetText(Encoding.UTF8, field.Output);
                textPart.ContentTransferEncoding = textPart.GetBestEncoding(EncodingConstraint.SevenBit);
                return;
            }

            // A delivery report or a headers part: the same type, with the redacted text as its content.
            replace(WithContent(entity, Encoding.UTF8.GetBytes(field.Output)));
        }

        // Points each reference to a removed inline image at about:blank, so it does not dangle.
        private string Neutralize(string html)
        {
            var result = html;
            foreach (var contentId in _removedContentIds)
                result = Regex.Replace(result, "cid:" + Regex.Escape(contentId), NeutralizedReference,
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            return result;
        }

        private Outcome Attachment(MimeEntity entity, string type, int messageNumber, Action<MimeEntity> replace)
        {
            switch (settings.Attachments)
            {
                case EmailAttachments.Remove:
                    RemovedAttachments.Add(ReportPart(entity, messageNumber, EmailRemovalReason.Policy));
                    return Outcome.Remove;

                case EmailAttachments.Redact:
                {
                    var document = DecodedContent(entity);
                    var documentType = DocumentType(type, FileName(entity), document);
                    if (documentType == null || !supported.Contains(documentType.Value))
                    {
                        RemovedAttachments.Add(ReportPart(entity, messageNumber, EmailRemovalReason.UnsupportedType));
                        return Outcome.Remove;
                    }

                    var fileName = RedactedFileName(entity, messageNumber);
                    RedactedAttachment redacted;
                    try
                    {
                        redacted = attachmentRedactor(fileName ?? type, document, documentType.Value,
                            DeclaredCharset(entity));
                    }
                    catch (EncryptedEmailException)
                    {
                        throw;
                    }
                    catch (Exception e) when (e is not OutOfMemoryException)
                    {
                        RemovedAttachments.Add(ReportPart(entity, messageNumber, EmailRemovalReason.RedactionFailed));
                        return Outcome.Remove;
                    }

                    var part = WithContent(entity, redacted.Document);
                    Label(part, redacted.Charset);
                    Rename(part, fileName);
                    if (!ReferenceEquals(part, entity))
                        replace(part);
                    return Outcome.Keep;
                }

                default:
                    UninspectedAttachments.Add(UninspectedPart(entity, messageNumber));
                    return Outcome.Keep;
            }
        }

        // A part taken out or changed, reported by its redacted filename.
        private EmailReportPart ReportPart(MimeEntity entity, int messageNumber, EmailRemovalReason? reason) =>
            new(RedactedFileName(entity, messageNumber), BaseType(entity), messageNumber, reason);

        // A part kept as it is, filename and all, reported by the filename it keeps.
        private static EmailReportPart UninspectedPart(MimeEntity entity, int messageNumber) =>
            new(FileName(entity), BaseType(entity), messageNumber);

        // The part's filename redacted as a field, once per part, or null when it has none.
        private string? RedactedFileName(MimeEntity entity, int messageNumber)
        {
            if (_redactedFileNames.TryGetValue(entity, out var known))
                return known;

            var fileName = FileName(entity);
            var redacted = string.IsNullOrWhiteSpace(fileName)
                ? fileName
                : Field(messageNumber, EmailFilterService.FilenameLabel, false, fileName).Output
                    .Replace('\r', ' ').Replace('\n', ' ');
            _redactedFileNames[entity] = redacted;
            return redacted;
        }
    }

    // Gives the part its redacted filename, in its Content-Disposition and its Content-Type's name.
    private static void Rename(MimeEntity entity, string? fileName)
    {
        if (fileName == null || fileName == FileName(entity))
            return;

        if (entity is MimePart part)
        {
            part.FileName = fileName;
            return;
        }

        entity.ContentDisposition ??= new ContentDisposition(ContentDisposition.Attachment);
        entity.ContentDisposition.FileName = fileName;
        entity.ContentType.Name = fileName;
    }

    // Labels a text part that declares no charset with the one it was written in.
    private static void Label(MimeEntity entity, Encoding? charset)
    {
        if (charset == null || !entity.ContentType.MediaType.Equals("text", StringComparison.OrdinalIgnoreCase)
                            || !string.IsNullOrWhiteSpace(entity.ContentType.Charset))
            return;
        entity.ContentType.Charset = charset.WebName.ToUpperInvariant();
    }

    // The entity with the given content: the entity itself when it is a leaf part, otherwise a new part of the same
    // type with the same headers, which takes its place.
    private static MimePart WithContent(MimeEntity entity, byte[] content)
    {
        if (entity is not MimePart part)
        {
            var type = new ContentType(entity.ContentType.MediaType, entity.ContentType.MediaSubtype);
            foreach (var parameter in entity.ContentType.Parameters)
                type.Parameters.Add(parameter.Name, parameter.Value);
            part = new MimePart(type);
            foreach (var header in entity.Headers)
                if (header.Id is not (HeaderId.ContentType or HeaderId.ContentTransferEncoding))
                    part.Headers.Add(header.Clone());
        }

        part.Content = new MimeContent(new MemoryStream(content));
        part.ContentTransferEncoding = part.GetBestEncoding(EncodingConstraint.SevenBit);
        return part;
    }

    private static TextPart EmptyText()
    {
        var part = new TextPart("plain");
        part.SetText(Encoding.UTF8, string.Empty);
        return part;
    }

    /// <summary>
    ///     An attachment's type, from its media type, its filename, or its content; otherwise
    ///     <see langword="null" />. A plain-text attachment is one by its media type, or a <c>.txt</c> file sent with
    ///     the generic type: a part only gets here as an attachment, since body text is handled first.
    /// </summary>
    internal static EmailDocumentType? DocumentType(string type, string? fileName, byte[] document)
    {
        var name = fileName?.ToLowerInvariant() ?? string.Empty;

        if (type == "application/pdf" || name.EndsWith(".pdf", StringComparison.Ordinal))
            return EmailDocumentType.Pdf;
        if (type == DocxType || name.EndsWith(".docx", StringComparison.Ordinal))
            return EmailDocumentType.Docx;
        if (type == XlsxType || name.EndsWith(".xlsx", StringComparison.Ordinal))
            return EmailDocumentType.Xlsx;
        if (type == "text/csv" || name.EndsWith(".csv", StringComparison.Ordinal))
            return EmailDocumentType.Csv;
        if (type is "application/rtf" or "text/rtf" || name.EndsWith(".rtf", StringComparison.Ordinal))
            return EmailDocumentType.Rtf;
        if (type == "text/plain" || (type == "application/octet-stream" && name.EndsWith(".txt", StringComparison.Ordinal)))
            return EmailDocumentType.PlainText;

        // A generic type with no telling name: look at the content.
        if (type == "application/octet-stream" && !name.Contains('.'))
        {
            if (StartsWith(document, "%PDF-"))
                return EmailDocumentType.Pdf;
            var ooxml = OoxmlType(document);
            if (ooxml != null)
                return ooxml;
            if (StartsWith(document, "{\\rtf"))
                return EmailDocumentType.Rtf;
        }

        return null;
    }

    private static bool StartsWith(byte[] document, string prefix) =>
        document.Length >= prefix.Length && Encoding.ASCII.GetString(document, 0, prefix.Length) == prefix;

    // A Word document or Excel workbook, by the main part its package holds.
    private static EmailDocumentType? OoxmlType(byte[] document)
    {
        if (!StartsWith(document, "PK"))
            return null;
        try
        {
            using var zip = new ZipArchive(new MemoryStream(document, false), ZipArchiveMode.Read);
            if (zip.GetEntry("[Content_Types].xml") == null)
                return null;
            if (zip.GetEntry("word/document.xml") != null)
                return EmailDocumentType.Docx;
            if (zip.GetEntry("xl/workbook.xml") != null)
                return EmailDocumentType.Xlsx;
        }
        catch (InvalidDataException)
        {
        }

        return null;
    }

    private static bool IsAttachment(MimeEntity entity) =>
        string.Equals(entity.ContentDisposition?.Disposition, ContentDisposition.Attachment,
            StringComparison.OrdinalIgnoreCase) || FileName(entity) != null;

    private static bool IsBodyText(MimeEntity entity, string type) =>
        (type == "text/html" || PlainTextTypes.Contains(type)) && !IsAttachment(entity);

    // An image shown in the body, as opposed to an image attached as a file.
    private static bool IsInlineImage(MimeEntity entity, string type)
    {
        var disposition = entity.ContentDisposition?.Disposition;
        if (!type.StartsWith("image/", StringComparison.Ordinal)
            || string.Equals(disposition, ContentDisposition.Attachment, StringComparison.OrdinalIgnoreCase))
            return false;
        return string.Equals(disposition, ContentDisposition.Inline, StringComparison.OrdinalIgnoreCase)
               || !string.IsNullOrEmpty(entity.ContentId);
    }

    private static string? FileName(MimeEntity entity)
    {
        var fileName = entity is MimePart part
            ? part.FileName
            : entity.ContentDisposition?.FileName ?? entity.ContentType.Name;
        return fileName;
    }

    private static string BaseType(MimeEntity entity) => entity.ContentType.MimeType.ToLowerInvariant();

    // The charset a part's content type declares, or null when it declares none. One .NET cannot use is refused.
    private static Encoding? DeclaredCharset(MimeEntity entity)
    {
        var charset = entity.ContentType.Charset;
        return string.IsNullOrWhiteSpace(charset) ? null : Encoding.GetEncoding(charset.Trim());
    }

    // A part's content with its transfer encoding decoded. A nested message is its whole text.
    private static byte[] DecodedContent(MimeEntity entity)
    {
        using var buffer = new MemoryStream();
        switch (entity)
        {
            case MimePart { Content: { } content }:
                content.DecodeTo(buffer);
                break;
            case MessagePart { Message: { } message }:
                message.WriteTo(buffer);
                break;
        }

        return buffer.ToArray();
    }

    private static string ReadText(MimeEntity entity, string type)
    {
        if (entity is TextPart textPart && type is "text/plain" or "text/html")
            return textPart.Text ?? string.Empty;
        return Encoding.UTF8.GetString(DecodedContent(entity));
    }
}
