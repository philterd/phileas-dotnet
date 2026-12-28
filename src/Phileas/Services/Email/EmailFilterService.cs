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
using Phileas.Model;
using Phileas.Services.Office;
using Phileas.Services.Pdf;
using PhileasPolicy = Phileas.Policy.Policy;

namespace Phileas.Services.Email;

/// <summary>
///     Redacts email messages: <c>.eml</c> (<c>message/rfc822</c>) and Outlook <c>.msg</c>. Both are written out as
///     <c>.eml</c>. The <c>Subject</c>, <c>From</c>, <c>To</c>, <c>Cc</c>, <c>Thread-Topic</c>, <c>Keywords</c>, and
///     <c>Comments</c> headers and every text body part (plain text, and HTML as markup) are redacted with the
///     policy's identifiers, including in nested messages; the policy's <c>config.email</c> decides which other
///     headers are removed and what happens to attachments and inline images. Mirrors the Java
///     <c>EmailFilterService</c>.
/// </summary>
/// <remarks>
///     <para>
///         Redaction is one step (<see cref="Filter" />) or three: <see cref="ReadFields" /> lists the fields,
///         <see cref="Detect" /> finds the spans without writing anything, and <see cref="Apply" /> writes the message
///         with the spans a reviewer kept. Applying every detected span gives the same message as <see cref="Filter" />.
///     </para>
///     <para>
///         Under <c>attachments: redact</c>, PDF, Word (<c>.docx</c>), Excel (<c>.xlsx</c>), and plain-text
///         attachments are redacted with the same policy. RTF and CSV attachments are recognized but this library
///         does not redact those formats yet, so they are removed and reported as an unsupported type, as is any
///         other attachment.
///     </para>
/// </remarks>
public sealed class EmailFilterService
{
    /// <summary>
    ///     The label of the field that holds an attachment's filename. A filename can name a person, so the filename
    ///     of an attachment that is removed or redacted, and of a forwarded message, is redacted like a header: the
    ///     redacted name is what a redacted attachment or forwarded message keeps, and what the report gives for a
    ///     part that is removed. A part kept uninspected keeps its filename, and is reported by it.
    /// </summary>
    public const string FilenameLabel = "Attachment filename";

    private const string FallbackReplacement = "{{{REDACTED-custom}}}";

    // The attachment types this library redacts. RTF (#222) and CSV (#230) join when it redacts those formats.
    private static readonly IReadOnlySet<EmailDocumentType> Supported = new HashSet<EmailDocumentType>
    {
        EmailDocumentType.Pdf, EmailDocumentType.Docx, EmailDocumentType.Xlsx, EmailDocumentType.PlainText
    };

    private readonly FilterService _filterService;
    private readonly PdfFilterService _pdfFilterService;

    /// <summary>Creates an email filter service.</summary>
    /// <param name="filterService">The text detection pipeline (defaults to a new <see cref="FilterService" />).</param>
    public EmailFilterService(FilterService? filterService = null)
    {
        _filterService = filterService ?? new FilterService();
        _pdfFilterService = new PdfFilterService(_filterService);
    }

    /// <summary>Whether the input is an Outlook <c>.msg</c> rather than MIME.</summary>
    public static bool IsOutlookMessage(byte[] input) => MsgConverter.IsOle2(input);

    /// <summary>Redacts an email message.</summary>
    /// <param name="policy">The policy.</param>
    /// <param name="context">The context identifier.</param>
    /// <param name="input">The <c>.eml</c> or <c>.msg</c> bytes.</param>
    /// <param name="contextService">
    ///     The store of consistent replacements for this message. Defaults to the filter service's own, or else one
    ///     new in-memory store for the whole message.
    /// </param>
    /// <returns>The redacted message as <c>.eml</c>, the applied spans, the fields, and the report.</returns>
    /// <exception cref="EncryptedEmailException">The message, or a message nested in it, is encrypted.</exception>
    /// <exception cref="ArgumentException">The input is not an email message, or nests too deeply.</exception>
    /// <exception cref="FormatException">An Outlook message's RTF-only body is malformed.</exception>
    public EmailFilterResult Filter(PhileasPolicy policy, string context, byte[] input,
        IContextService? contextService = null)
    {
        // One draw for the message, not one per field or attachment.
        var reviewSampled = ReviewSampler.IsSelected(policy);

        var call = new Call(this, policy, context, contextService);
        var result = EmailRedactor.Redact(input, Settings(policy), call.DetectField, call.RedactAttachment, Supported);

        return new EmailFilterResult(result.Document, context, Spans(result), result.Fields.Select(f => f.Field).ToList(),
            result.Report, call.Tokens, reviewSampled);
    }

    /// <summary>
    ///     Lists the fields of an email message that a redaction with <paramref name="policy" /> would redact, in
    ///     field order, with their text. Which fields there are depends on the policy: a removed header is not a
    ///     field, and the filename of an attachment kept uninspected is not one. Nothing is detected or written.
    /// </summary>
    public IReadOnlyList<EmailField> ReadFields(PhileasPolicy policy, byte[] input)
    {
        var result = EmailRedactor.Redact(input, Settings(policy),
            (_, text, _) => new EmailRedactor.FieldRedaction(text, Array.Empty<Span>()),
            (_, document, _, _) => new EmailRedactor.RedactedAttachment(document, null), Supported);
        return result.Fields.Select(f => f.Field).ToList();
    }

    /// <summary>
    ///     Finds the spans <see cref="Filter" /> would apply to the message's fields, without redacting attachments
    ///     or writing anything. Each span's <see cref="OfficeRedactionSpan.ParagraphIndex" /> is its field's number.
    /// </summary>
    public List<OfficeRedactionSpan> Detect(PhileasPolicy policy, string context, byte[] input,
        IContextService? contextService = null)
    {
        var call = new Call(this, policy, context, contextService);
        var result = EmailRedactor.Redact(input, Settings(policy), call.DetectField,
            (_, document, _, _) => new EmailRedactor.RedactedAttachment(document, null), Supported);
        return Spans(result);
    }

    /// <summary>
    ///     Writes the message with the given spans applied by position: each span's
    ///     <see cref="OfficeRedactionSpan.ParagraphIndex" /> is a field's number and its offsets are into that field,
    ///     as <see cref="Detect" /> and <see cref="Filter" /> return them. A span with no replacement is replaced with
    ///     <c>{{{REDACTED-custom}}}</c>, and overlapping spans are merged. Headers, attachments, and inline images are
    ///     handled by the policy's <c>config.email</c>, and attachments <c>attachments: redact</c> redacts are
    ///     redacted with the policy.
    /// </summary>
    /// <returns>The redacted message as <c>.eml</c>.</returns>
    public byte[] Apply(PhileasPolicy policy, byte[] input, IReadOnlyList<OfficeRedactionSpan> spans,
        IContextService? contextService = null)
    {
        var byField = spans.GroupBy(s => s.ParagraphIndex).ToDictionary(g => g.Key, g => g.ToList());

        EmailRedactor.FieldRedaction ApplyField(int index, string text, bool html)
        {
            if (!byField.TryGetValue(index, out var fieldSpans))
                return new EmailRedactor.FieldRedaction(text, Array.Empty<Span>());
            var resolved = EmailFields.Resolve(fieldSpans.Select(s => new Span
            {
                CharacterStart = s.CharacterStart,
                CharacterEnd = s.CharacterEnd,
                Text = s.Text,
                Replacement = s.Replacement,
                Classification = s.Classification
            }), text);
            return new EmailRedactor.FieldRedaction(EmailFields.Replace(text, resolved, FallbackReplacement), resolved);
        }

        var call = new Call(this, policy, "default", contextService);
        return EmailRedactor.Redact(input, Settings(policy), ApplyField, call.RedactAttachment, Supported).Document;
    }

    private static Policy.Email Settings(PhileasPolicy policy) => policy.Config?.Email ?? new Policy.Email();

    private static List<OfficeRedactionSpan> Spans(EmailRedactor.Result result)
    {
        var spans = new List<OfficeRedactionSpan>();
        foreach (var (field, fieldSpans) in result.Fields)
        {
            foreach (var span in fieldSpans.OrderBy(s => s.CharacterStart))
            {
                var entity = new OfficeRedactionSpan
                {
                    Order = spans.Count,
                    ParagraphIndex = field.Index,
                    CharacterStart = span.CharacterStart,
                    CharacterEnd = span.CharacterEnd,
                    Text = field.Text.Substring(span.CharacterStart, span.CharacterEnd - span.CharacterStart),
                    Replacement = span.Replacement ?? string.Empty,
                    Classification = span.Classification ?? string.Empty
                };
                OfficeSpanExplanation.Populate(entity, span);
                spans.Add(entity);
            }
        }

        return spans;
    }

    /// <summary>One call's detection: its policy, context, one store of replacements, and the tokens counted.</summary>
    private sealed class Call
    {
        private readonly EmailFilterService _service;
        private readonly PhileasPolicy _policy;
        private readonly string _context;
        private readonly IContextService _contextService;
        private int _piece;

        public Call(EmailFilterService service, PhileasPolicy policy, string context, IContextService? contextService)
        {
            _service = service;
            _policy = policy;
            _context = context;
            // One store for the whole message, so a value replaced in a header and a body is replaced the same way.
            _contextService = DocumentContextService.ForCall(contextService, service._filterService.ContextService);
        }

        public long Tokens { get; private set; }

        private TextFilterResult FilterText(string text) => FilterText(text, true);

        private TextFilterResult FilterText(string text, bool count)
        {
            var result = _service._filterService.FilterUnsampled(_policy, _context, _piece++, text, _contextService);
            if (count)
                Tokens += result.Tokens;
            return result;
        }

        public EmailRedactor.FieldRedaction DetectField(int index, string text, bool html)
        {
            if (html)
            {
                // The markup and its visible text are both scanned; the field's tokens are counted once, as the
                // markup's.
                var first = true;
                var spans = EmailFields.DetectHtml(text, value =>
                {
                    var result = FilterText(value, first);
                    first = false;
                    return result.Spans;
                });
                return new EmailRedactor.FieldRedaction(EmailFields.Replace(text, spans, FallbackReplacement), spans);
            }

            var result = FilterText(text);
            return new EmailRedactor.FieldRedaction(result.FilteredText, result.Spans.ToList());
        }

        public EmailRedactor.RedactedAttachment RedactAttachment(string name, byte[] document, EmailDocumentType type,
            Encoding? charset)
        {
            switch (type)
            {
                case EmailDocumentType.Pdf:
                {
                    var result = _service._pdfFilterService.Filter(_policy, _context, document, MimeType.ApplicationPdf,
                        _contextService);
                    Tokens += result.Tokens;
                    return new EmailRedactor.RedactedAttachment(result.Document, null);
                }
                case EmailDocumentType.Docx:
                    return new EmailRedactor.RedactedAttachment(WordDocumentRedactor.Redact(document, FilterText).Document,
                        null);
                case EmailDocumentType.Xlsx:
                    return new EmailRedactor.RedactedAttachment(XlsxRedactor.Redact(document, FilterText).Document, null);
                case EmailDocumentType.PlainText:
                    return RedactPlainText(document, charset ?? Encoding.UTF8);
                default:
                    throw new NotSupportedException($"{name}: {type} attachments are not redacted by this library.");
            }
        }

        // Read and written strictly in the part's charset, so text not valid in it is refused rather than
        // misread, and redacted text the charset cannot hold is refused rather than written as '?'.
        private EmailRedactor.RedactedAttachment RedactPlainText(byte[] document, Encoding declared)
        {
            var strict = Encoding.GetEncoding(declared.CodePage, EncoderFallback.ExceptionFallback,
                DecoderFallback.ExceptionFallback);

            string text;
            try
            {
                text = strict.GetString(document);
            }
            catch (DecoderFallbackException e)
            {
                throw new ArgumentException($"The plain-text attachment is not valid {declared.WebName}.", e);
            }

            var redacted = FilterText(text).FilteredText;

            try
            {
                return new EmailRedactor.RedactedAttachment(strict.GetBytes(redacted), declared);
            }
            catch (EncoderFallbackException e)
            {
                throw new ArgumentException(
                    $"The redacted plain-text attachment cannot be written in {declared.WebName}.", e);
            }
        }
    }
}
