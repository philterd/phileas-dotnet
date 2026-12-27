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

using Phileas.Model;
using Phileas.Services.Office;

namespace Phileas.Services.Email;

/// <summary>The result of redacting an email message.</summary>
public sealed class EmailFilterResult
{
    /// <summary>Creates an email filter result.</summary>
    public EmailFilterResult(byte[] document, string context, IReadOnlyList<OfficeRedactionSpan> spans,
        IReadOnlyList<EmailField> fields, EmailReport report, long tokens, bool reviewSampled)
    {
        Document = document;
        Context = context;
        Spans = spans;
        Fields = fields;
        Report = report;
        Tokens = tokens;
        ReviewSampled = reviewSampled;
    }

    /// <summary>Gets the redacted message, as <c>.eml</c> (an Outlook <c>.msg</c> input is written out as <c>.eml</c>).</summary>
    public byte[] Document { get; }

    /// <summary>Gets the context identifier.</summary>
    public string Context { get; }

    /// <summary>
    ///     Gets the spans applied to the message's fields. Each span's
    ///     <see cref="OfficeRedactionSpan.ParagraphIndex" /> is its field's <see cref="EmailField.Index" />, and its
    ///     offsets are into that field's <see cref="EmailField.Text" />, so the spans can be stored, reviewed, and
    ///     re-applied with <see cref="EmailFilterService.Apply" />. Spans inside redacted attachments are not listed.
    /// </summary>
    public IReadOnlyList<OfficeRedactionSpan> Spans { get; }

    /// <summary>Gets the message's redactable fields, with their text before and after redaction.</summary>
    public IReadOnlyList<EmailField> Fields { get; }

    /// <summary>
    ///     Gets what was left uninspected or taken out beyond the policy's text redaction: attachments and inline
    ///     images kept uninspected, attachments and inline images removed, and dropped signatures.
    /// </summary>
    public EmailReport Report { get; }

    /// <summary>Gets the number of whitespace-delimited tokens in the message's fields and redacted attachments.</summary>
    public long Tokens { get; }

    /// <summary>
    ///     Gets whether the request was selected for human spot review by the policy's
    ///     <c>config.review.samplingRate</c>. Selection does not change the redacted output.
    /// </summary>
    public bool ReviewSampled { get; }
}
