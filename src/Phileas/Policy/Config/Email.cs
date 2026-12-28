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

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Phileas.Policy;

/// <summary>What happens to an email message's attachments (<c>config.email.attachments</c>).</summary>
public enum EmailAttachments
{
    /// <summary>Attachments are left as they are, uninspected, and reported.</summary>
    Keep,

    /// <summary>Attachments are deleted, including their filenames, and reported. The default.</summary>
    Remove,

    /// <summary>
    ///     PDF, Word, Excel, and plain-text attachments are redacted with the policy; any other attachment is
    ///     removed and reported.
    /// </summary>
    Redact
}

/// <summary>
///     What happens to images embedded in an email body and referenced by <c>cid:</c>
///     (<c>config.email.inlineImages</c>).
/// </summary>
public enum EmailInlineImages
{
    /// <summary>Inline images are left as they are, uninspected, and reported.</summary>
    Keep,

    /// <summary>Inline images are deleted, the references to them neutralized, and reported. The default.</summary>
    Remove
}

/// <summary>The header fields of an email message that are removed outright (<c>config.email.headers</c>).</summary>
public class EmailHeaders
{
    /// <summary>
    ///     Gets or sets whether the technical headers are removed: <c>Received</c>, <c>Return-Path</c>,
    ///     <c>Message-ID</c>, <c>User-Agent</c>, <c>X-Mailer</c>, <c>X-MimeOLE</c>, <c>DKIM-Signature</c>,
    ///     <c>Authentication-Results</c>, <c>Received-SPF</c>, <c>Autocrypt</c>, and every header beginning
    ///     <c>X-</c> or <c>ARC-</c>. Defaults to <see langword="true" />.
    /// </summary>
    public bool RemoveTechnical { get; set; } = true;

    /// <summary>
    ///     Gets or sets whether the identity headers are removed: <c>Bcc</c>, <c>Reply-To</c>, <c>Sender</c>,
    ///     <c>Delivered-To</c>, <c>Disposition-Notification-To</c>, <c>Return-Receipt-To</c>, and every header
    ///     beginning <c>Resent-</c>. Defaults to <see langword="true" />.
    /// </summary>
    public bool RemoveIdentity { get; set; } = true;

    /// <summary>
    ///     Gets or sets whether the <c>Date</c> header is removed, whatever its format, without relying on a date
    ///     identifier. Defaults to <see langword="false" />.
    /// </summary>
    public bool RemoveDate { get; set; }

    /// <summary>
    ///     Gets or sets whether the <c>Subject</c> and <c>Thread-Topic</c> headers are removed instead of redacted.
    ///     Defaults to <see langword="false" />.
    /// </summary>
    public bool RemoveSubject { get; set; }
}

/// <summary>
///     Configures how email messages (<c>.eml</c>, and Outlook <c>.msg</c> written out as <c>.eml</c>) are redacted
///     beyond their text: which headers are removed, and what happens to attachments and inline images. The text
///     fields are always redacted by the policy's identifiers.
/// </summary>
/// <remarks>
///     Read strictly, as in Phileas for Java, so a policy the schema would not allow fails to load even when schema
///     validation is off: an unknown key, a header setting that is not a boolean, and an <c>attachments</c> or
///     <c>inlineImages</c> value outside its list are refused. Keys and values are case-sensitive.
/// </remarks>
[JsonConverter(typeof(EmailConverter))]
public class Email
{
    /// <summary>Gets or sets the header fields removed outright.</summary>
    public EmailHeaders Headers { get; set; } = new();

    /// <summary>Gets or sets what happens to attachments. Defaults to <see cref="EmailAttachments.Remove" />.</summary>
    public EmailAttachments Attachments { get; set; } = EmailAttachments.Remove;

    /// <summary>Gets or sets what happens to inline images. Defaults to <see cref="EmailInlineImages.Remove" />.</summary>
    public EmailInlineImages InlineImages { get; set; } = EmailInlineImages.Remove;
}

/// <summary>Reads and writes <see cref="Email" /> strictly, as the schema defines it.</summary>
internal sealed class EmailConverter : JsonConverter<Email>
{
    public override Email Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var email = new Email();

        foreach (var (key, value) in Object(ref reader, "email"))
        {
            switch (key)
            {
                case "headers":
                    email.Headers = Headers(value);
                    break;
                case "attachments":
                    email.Attachments = String(value, "attachments") switch
                    {
                        "keep" => EmailAttachments.Keep,
                        "remove" => EmailAttachments.Remove,
                        "redact" => EmailAttachments.Redact,
                        var other => throw Invalid("/config/email/attachments",
                            $"The email attachments '{other}' is not valid. Valid values are keep, remove, and redact.")
                    };
                    break;
                case "inlineImages":
                    email.InlineImages = String(value, "inlineImages") switch
                    {
                        "keep" => EmailInlineImages.Keep,
                        "remove" => EmailInlineImages.Remove,
                        var other => throw Invalid("/config/email/inlineImages",
                            $"The email inlineImages '{other}' is not valid. Valid values are keep and remove.")
                    };
                    break;
                default:
                    throw Invalid($"/config/email/{key}",
                        $"The email has an unknown key '{key}'. Valid keys are headers, attachments, and inlineImages.");
            }
        }

        return email;
    }

    private static EmailHeaders Headers(JsonElement json)
    {
        if (json.ValueKind != JsonValueKind.Object)
            throw Invalid("/config/email/headers", "The email headers must be an object.");

        var headers = new EmailHeaders();
        foreach (var property in json.EnumerateObject())
        {
            if (property.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                throw Invalid($"/config/email/headers/{property.Name}",
                    $"The email headers {property.Name} must be true or false.");

            var value = property.Value.GetBoolean();
            switch (property.Name)
            {
                case "removeTechnical":
                    headers.RemoveTechnical = value;
                    break;
                case "removeIdentity":
                    headers.RemoveIdentity = value;
                    break;
                case "removeDate":
                    headers.RemoveDate = value;
                    break;
                case "removeSubject":
                    headers.RemoveSubject = value;
                    break;
                default:
                    throw Invalid($"/config/email/headers/{property.Name}",
                        $"The email headers has an unknown key '{property.Name}'. Valid keys are removeTechnical, " +
                        "removeIdentity, removeDate, and removeSubject.");
            }
        }

        return headers;
    }

    private static List<(string Key, JsonElement Value)> Object(ref Utf8JsonReader reader, string name)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw Invalid("/config/" + name, $"The {name} must be an object.");
        return document.RootElement.EnumerateObject().Select(p => (p.Name, p.Value.Clone())).ToList();
    }

    private static string String(JsonElement json, string name)
    {
        if (json.ValueKind != JsonValueKind.String)
            throw Invalid("/config/email/" + name, $"The email {name} must be a string.");
        return json.GetString()!;
    }

    private static PolicyValidationException Invalid(string location, string message) =>
        new(new[] { $"{location}: {message}" }, "The policy's email settings are not valid");

    public override void Write(Utf8JsonWriter writer, Email value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteStartObject("headers");
        writer.WriteBoolean("removeTechnical", value.Headers.RemoveTechnical);
        writer.WriteBoolean("removeIdentity", value.Headers.RemoveIdentity);
        writer.WriteBoolean("removeDate", value.Headers.RemoveDate);
        writer.WriteBoolean("removeSubject", value.Headers.RemoveSubject);
        writer.WriteEndObject();
        writer.WriteString("attachments", value.Attachments switch
        {
            EmailAttachments.Keep => "keep",
            EmailAttachments.Redact => "redact",
            _ => "remove"
        });
        writer.WriteString("inlineImages", value.InlineImages == EmailInlineImages.Keep ? "keep" : "remove");
        writer.WriteEndObject();
    }
}
