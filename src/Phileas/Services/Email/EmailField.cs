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

namespace Phileas.Services.Email;

/// <summary>
///     One redactable text field of an email message. Fields are numbered in a fixed order, which a span's
///     <see cref="Office.OfficeRedactionSpan.ParagraphIndex" /> refers to: each message's <c>Subject</c>,
///     <c>From</c>, <c>To</c>, <c>Cc</c>, <c>Thread-Topic</c>, <c>Keywords</c>, and <c>Comments</c> headers (one field
///     per occurrence), then its body parts and the filenames of its removed or redacted attachments in document
///     order, with a nested message's fields where the message is.
/// </summary>
/// <param name="Index">The field's number.</param>
/// <param name="MessageNumber">
///     The message the field is in: 0 for the message itself, otherwise the nested message's number, counting
///     from 1 in document order.
/// </param>
/// <param name="Label">
///     The header's name (such as <c>Subject</c>), <c>Body (text)</c>, <c>Body (HTML)</c>, or
///     <see cref="EmailFilterService.FilenameLabel" />.
/// </param>
/// <param name="IsHtml">Whether the field is an HTML body, whose text is its markup.</param>
/// <param name="Text">The field's text: a header's decoded value, a body part's text (HTML as markup), or a filename.</param>
/// <param name="Output">The field's redacted text.</param>
public sealed record EmailField(int Index, int MessageNumber, string Label, bool IsHtml, string Text, string Output)
{
    /// <summary>Whether the field is a body part (free text), as opposed to a header or a filename.</summary>
    public bool IsBody => Label.StartsWith("Body (", StringComparison.Ordinal);
}
