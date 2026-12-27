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

namespace Phileas.Model;

/// <summary>Why an email attachment was removed.</summary>
public enum EmailRemovalReason
{
    /// <summary>The policy removes attachments (<c>attachments: remove</c>, the default).</summary>
    Policy,

    /// <summary>
    ///     Under <c>attachments: redact</c>, the attachment is not a type the redaction supports (PDF, Word, Excel,
    ///     or plain text).
    /// </summary>
    UnsupportedType,

    /// <summary>
    ///     Under <c>attachments: redact</c>, the attachment is a supported type but could not be redacted, such as a
    ///     damaged file or text not valid in its character set.
    /// </summary>
    RedactionFailed
}

/// <summary>One part of an email message named in an <see cref="EmailReport" />.</summary>
/// <param name="FileName">
///     The part's filename, or <see langword="null" /> when it has none. A part that was removed or redacted is
///     named by its redacted filename; a part kept uninspected keeps, and is named by, its own.
/// </param>
/// <param name="ContentType">The part's media type, such as <c>application/pdf</c>.</param>
/// <param name="MessageNumber">
///     The message the part is in: 0 for the message itself, otherwise the nested message's number, counting from
///     1 in document order.
/// </param>
/// <param name="Reason">Why the part was removed, or <see langword="null" /> when it was not.</param>
public sealed record EmailReportPart(string? FileName, string ContentType, int MessageNumber,
    EmailRemovalReason? Reason = null)
{
    /// <inheritdoc />
    public override string ToString() =>
        $"{FileName ?? "(no name)"} ({ContentType}, message {MessageNumber})";
}

/// <summary>
///     What an email redaction left uninspected or took out beyond the policy's text redaction, for a caller (and
///     a leftover check) to warn about. Mirrors the Java <c>EmailReport</c>.
/// </summary>
public sealed class EmailReport
{
    /// <summary>Creates a report.</summary>
    public EmailReport(IEnumerable<EmailReportPart> uninspectedAttachments,
        IEnumerable<EmailReportPart> uninspectedInlineImages, IEnumerable<EmailReportPart> removedAttachments,
        IEnumerable<EmailReportPart> removedInlineImages, IEnumerable<EmailReportPart> droppedSignatures)
    {
        UninspectedAttachments = uninspectedAttachments.ToList().AsReadOnly();
        UninspectedInlineImages = uninspectedInlineImages.ToList().AsReadOnly();
        RemovedAttachments = removedAttachments.ToList().AsReadOnly();
        RemovedInlineImages = removedInlineImages.ToList().AsReadOnly();
        DroppedSignatures = droppedSignatures.ToList().AsReadOnly();
    }

    /// <summary>Attachments kept as they were, under <c>attachments: keep</c>. Their content was not inspected.</summary>
    public IReadOnlyList<EmailReportPart> UninspectedAttachments { get; }

    /// <summary>Inline images kept as they were, under <c>inlineImages: keep</c>. Their content was not inspected.</summary>
    public IReadOnlyList<EmailReportPart> UninspectedInlineImages { get; }

    /// <summary>
    ///     Attachments removed: every attachment under <c>attachments: remove</c>, the default, and those
    ///     <c>attachments: redact</c> could not redact, each with its <see cref="EmailRemovalReason" />.
    /// </summary>
    public IReadOnlyList<EmailReportPart> RemovedAttachments { get; }

    /// <summary>Inline images removed under <c>inlineImages: remove</c>, the default.</summary>
    public IReadOnlyList<EmailReportPart> RemovedInlineImages { get; }

    /// <summary>Signature parts (S/MIME or PGP) dropped because redacting the message invalidates them.</summary>
    public IReadOnlyList<EmailReportPart> DroppedSignatures { get; }

    /// <summary>Whether anything was left uninspected or taken out beyond the policy's text redaction.</summary>
    public bool HasNotices => UninspectedAttachments.Count > 0 || UninspectedInlineImages.Count > 0
                                                               || RemovedAttachments.Count > 0
                                                               || RemovedInlineImages.Count > 0
                                                               || DroppedSignatures.Count > 0;
}
