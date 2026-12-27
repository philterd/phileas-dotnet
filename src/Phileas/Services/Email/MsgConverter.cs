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

using MimeKit;
using MsgReader.Outlook;
using Storage = MsgReader.Outlook.Storage;

namespace Phileas.Services.Email;

/// <summary>
///     Reads an Outlook <c>.msg</c> into a MIME message, which is redacted and written out as <c>.eml</c>. The
///     subject, sender, recipients (To, Cc, and Bcc), date, bodies, and attachments are carried over, and an
///     embedded message becomes a nested <c>message/rfc822</c> part. A message whose only body is RTF has that body
///     read as plain text so it is not dropped. The transport headers an Outlook message may hold are not carried
///     over. Mirrors the Java <c>MsgConverter</c>.
/// </summary>
internal static class MsgConverter
{
    // OLE2 compound file signature.
    private static readonly byte[] Ole2 = { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 };

    private const string UnknownAddress = "unknown@invalid";

    /// <summary>Whether the input is an OLE2 compound file, as an Outlook message is.</summary>
    public static bool IsOle2(byte[] input) => input.AsSpan().StartsWith(Ole2);

    /// <summary>Reads an Outlook message.</summary>
    /// <exception cref="ArgumentException">The input is not an Outlook message.</exception>
    /// <exception cref="EncryptedEmailException">The message is encrypted.</exception>
    public static MimeMessage Convert(byte[] input)
    {
        EmailRedactor.EnsureCodePages();

        Storage.Message msg;
        try
        {
            msg = new Storage.Message(new MemoryStream(input, false));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            throw new ArgumentException("The input is not an Outlook message.", nameof(input), e);
        }

        using (msg)
        {
            return Convert(msg);
        }
    }

    private static MimeMessage Convert(Storage.Message msg)
    {
        if (Read(() => msg.IsEncrypted))
            throw new EncryptedEmailException(
                "The Outlook message is encrypted and cannot be read, so it was not redacted.");

        var message = new MimeMessage();
        // A new MimeMessage has a From, Date, Subject, and Message-Id of its own; only what the input has is kept.
        message.Headers.Clear();

        var subject = Read(() => msg.Subject);
        if (!string.IsNullOrWhiteSpace(subject))
            message.Subject = subject;

        var from = Address(Read(() => msg.Sender?.DisplayName), Read(() => msg.Sender?.Email));
        if (from != null)
            message.From.Add(from);

        foreach (var recipient in Read(() => msg.Recipients) ?? new List<Storage.Recipient>())
        {
            var address = Address(Read(() => recipient.DisplayName), Read(() => recipient.Email));
            if (address == null)
                continue;
            switch (Read(() => recipient.Type))
            {
                case RecipientType.Cc:
                    message.Cc.Add(address);
                    break;
                case RecipientType.Bcc:
                    message.Bcc.Add(address);
                    break;
                default:
                    message.To.Add(address);
                    break;
            }
        }

        var sentOn = Read(() => msg.SentOn);
        if (sentOn.HasValue)
            message.Date = sentOn.Value;

        var bodies = new List<MimeEntity>();

        var text = Read(() => msg.BodyText);
        var html = Read(() => msg.BodyHtml);
        if (!string.IsNullOrWhiteSpace(text))
            bodies.Add(TextPart(text, "plain"));
        if (!string.IsNullOrWhiteSpace(html))
            bodies.Add(TextPart(html, "html"));
        if (bodies.Count == 0)
        {
            var rtf = Read(() => msg.BodyRtf);
            // A malformed RTF body is refused rather than dropped, since its text could not be redacted.
            if (!string.IsNullOrWhiteSpace(rtf))
                bodies.Add(TextPart(RtfText.Extract(rtf), "plain"));
        }

        var attachments = new List<MimeEntity>();
        foreach (var attachment in Read(() => msg.Attachments) ?? new List<object>())
        {
            var part = AttachmentPart(attachment);
            if (part != null)
                attachments.Add(part);
        }

        MimeEntity body = bodies.Count switch
        {
            0 => TextPart("", "plain"),
            1 => bodies[0],
            _ => Alternative(bodies)
        };

        if (attachments.Count == 0)
        {
            message.Body = body;
        }
        else
        {
            var mixed = new Multipart("mixed") { body };
            foreach (var part in attachments)
                mixed.Add(part);
            message.Body = mixed;
        }

        return message;
    }

    private static MimeEntity? AttachmentPart(object attachment)
    {
        if (attachment is Storage.Message embedded)
        {
            var name = Read(() => embedded.FileName);
            var nested = new MessagePart("rfc822")
            {
                Message = Convert(embedded),
                ContentDisposition = new ContentDisposition(ContentDisposition.Attachment)
            };
            if (!string.IsNullOrWhiteSpace(name))
            {
                nested.ContentDisposition.FileName = name.Trim();
                nested.ContentType.Name = name.Trim();
            }

            return nested;
        }

        if (attachment is not Storage.Attachment file)
            return null;

        var data = Read(() => file.Data);
        if (data == null)
            return null;

        var fileName = Read(() => file.FileName);
        var mimeType = Read(() => file.MimeType);
        if (string.IsNullOrWhiteSpace(mimeType) || !ContentType.TryParse(mimeType.Trim(), out var contentType))
            contentType = new ContentType("application", "octet-stream");

        var part = new MimePart(contentType)
        {
            Content = new MimeContent(new MemoryStream(data)),
            ContentTransferEncoding = ContentEncoding.Base64
        };

        var contentId = Read(() => file.ContentId);
        if (!string.IsNullOrWhiteSpace(contentId)
            && contentType.MediaType.Equals("image", StringComparison.OrdinalIgnoreCase))
        {
            part.ContentDisposition = new ContentDisposition(ContentDisposition.Inline);
            part.ContentId = contentId.Trim().TrimStart('<').TrimEnd('>');
        }
        else
        {
            part.ContentDisposition = new ContentDisposition(ContentDisposition.Attachment);
        }

        if (!string.IsNullOrWhiteSpace(fileName))
            part.FileName = fileName.Trim();

        return part;
    }

    private static Multipart Alternative(IEnumerable<MimeEntity> bodies)
    {
        var alternative = new Multipart("alternative");
        foreach (var body in bodies)
            alternative.Add(body);
        return alternative;
    }

    private static TextPart TextPart(string text, string subtype)
    {
        var part = new TextPart(subtype);
        part.SetText(System.Text.Encoding.UTF8, text);
        return part;
    }

    // MimeKit's MailboxAddress requires an address; a clearly fake one stands in when the source has only a name.
    private static MailboxAddress? Address(string? name, string? email)
    {
        if (string.IsNullOrWhiteSpace(email) && string.IsNullOrWhiteSpace(name))
            return null;
        var address = string.IsNullOrWhiteSpace(email) ? UnknownAddress : email.Trim();
        var display = string.IsNullOrWhiteSpace(name) || name.Trim() == address ? string.Empty : name.Trim();
        try
        {
            return new MailboxAddress(display, address);
        }
        catch (ParseException)
        {
            return null;
        }
    }

    // A property that is missing or unreadable is treated as absent.
    private static T? Read<T>(Func<T?> read)
    {
        try
        {
            return read();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return default;
        }
    }
}
