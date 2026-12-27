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
using Phileas.Policy;
using Phileas.Services.Email;
using Phileas.Services.Office;
using Xunit;
using static Phileas.Tests.Email.EmailFixtures;

namespace Phileas.Tests.Email;

/// <summary>
///     The detect-then-apply flow a review preview uses: read the fields, detect the spans, and apply the spans a
///     reviewer kept. Ported from Philter Desktop's <c>EmailRedactorTests</c>.
/// </summary>
public class EmailDetectApplyTests
{
    private const string SampleEml =
        "From: John Doe <john@example.com>\r\n" +
        "To: Jane Roe <jane@example.com>\r\n" +
        "Cc: Sam Poe <sam@example.com>\r\n" +
        "Subject: Reach me at secret@example.com\r\n" +
        "Date: Tue, 01 Apr 2025 10:00:00 +0000\r\n" +
        "Content-Type: text/plain; charset=utf-8\r\n" +
        "\r\n" +
        "Please email secret@example.com or call 555-123-4567. Thanks.\r\n";

    private static Policy.Policy PhonePolicy(string email = "") => PolicySerializer.DeserializeFromJson(
        "{\"identifiers\":{\"emailAddress\":{},\"phoneNumber\":{},\"ssn\":{}}" +
        (email.Length > 0 ? ",\"config\":{\"email\":" + email + "}" : "") + "}");

    private static byte[] Sample => Encoding.UTF8.GetBytes(SampleEml);

    // Every kind of field, with attachments the policy redacts, removes, and refuses.
    private static byte[] Rich() => Bytes(Message("SSN " + Ssn, Multipart("mixed",
        Multipart("alternative", Text("Body " + EmailAddress + ".", "plain"),
            Text("<p>Body <a href=\"mailto:" + EmailAddress + "\">" + EmailAddress + "</a>.</p>", "html")),
        Attachment("for " + EmailAddress + ".pdf", "application/pdf", Pdf("SSN " + Ssn)),
        Attachment("notes.txt", "text/plain", Encoding.UTF8.GetBytes("Call " + Ssn + ".")),
        Attachment("archive.zip", "application/zip", new byte[] { 1, 2, 3 }),
        Nested(Message("Inner " + Ssn, Text("Inner " + EmailAddress + ".", "plain"))))));

    [Fact]
    public void ReadFieldsReturnsLabeledFieldsWithABodyFlag()
    {
        var fields = new EmailFilterService().ReadFields(PhonePolicy(), Sample);

        Assert.Equal(new[] { "Subject", "From", "To", "Cc", "Body (text)" }, fields.Select(f => f.Label));
        Assert.Equal(Enumerable.Range(0, fields.Count), fields.Select(f => f.Index));
        Assert.Contains(fields, f => f.Text.Contains("Thanks", StringComparison.Ordinal));
        Assert.True(fields.Single(f => f.Label == "Body (text)").IsBody);
        Assert.False(fields.Single(f => f.Label == "Subject").IsBody);
        Assert.False(fields.Single(f => f.Label == "To").IsBody);
        Assert.All(fields, f => Assert.Equal(f.Text, f.Output));
    }

    [Fact]
    public void ReadFieldsMatchesTheFieldsOfARedaction()
    {
        foreach (var email in new[] { "", "{\"attachments\":\"redact\"}", "{\"attachments\":\"keep\"}", "{\"headers\":{\"removeSubject\":true}}" })
        {
            var service = new EmailFilterService();
            var input = Rich();
            var read = service.ReadFields(PhonePolicy(email), input);
            var filtered = service.Filter(PhonePolicy(email), "ctx", input).Fields;

            Assert.Equal(filtered.Select(f => (f.Index, f.MessageNumber, f.Label, f.Text)),
                read.Select(f => (f.Index, f.MessageNumber, f.Label, f.Text)));
        }
    }

    [Fact]
    public void DetectFindsFieldIndexedSpansWithoutWriting()
    {
        var input = Sample;
        var before = (byte[])input.Clone();

        var spans = new EmailFilterService().Detect(PhonePolicy(), "ctx", input);

        Assert.NotEmpty(spans);
        Assert.All(spans, s => Assert.True(s.ParagraphIndex >= 0));
        Assert.Contains(spans, s => s.FilterType == "EmailAddress");
        Assert.Contains(spans, s => s.FilterType == "PhoneNumber");
        Assert.Equal(Enumerable.Range(0, spans.Count), spans.Select(s => s.Order));
        Assert.Equal(before, input);
    }

    [Fact]
    public void DetectFindsTheSpansAOneStepRedactionApplies()
    {
        var service = new EmailFilterService();
        var input = Rich();
        var detected = service.Detect(PhonePolicy("{\"attachments\":\"redact\"}"), "ctx", input);
        var filtered = service.Filter(PhonePolicy("{\"attachments\":\"redact\"}"), "ctx", input).Spans;

        Assert.Equal(filtered.Select(Key), detected.Select(Key));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{\"attachments\":\"redact\"}")]
    [InlineData("{\"attachments\":\"keep\",\"inlineImages\":\"keep\"}")]
    [InlineData("{\"headers\":{\"removeTechnical\":false,\"removeIdentity\":false,\"removeDate\":true,\"removeSubject\":true}}")]
    public void ApplyingEveryDetectedSpanGivesTheSameMessageAsAOneStepRedaction(string email)
    {
        var service = new EmailFilterService();
        var policy = PhonePolicy(email);

        var input = Rich();

        var oneStep = service.Filter(policy, "ctx", input);
        var spans = service.Detect(policy, "ctx", input);
        var applied = service.Apply(policy, input, spans);

        Assert.Equal(AllText(Parse(oneStep.Document)), AllText(Parse(applied)));
        Assert.Equal(Attachments(Parse(oneStep.Document)).Select(a => (a.FileName, a.ContentType.MimeType)),
            Attachments(Parse(applied)).Select(a => (a.FileName, a.ContentType.MimeType)));
        Assert.Equal(oneStep.Document, applied);
    }

    [Fact]
    public void ApplyWritesOnlyTheSpansAReviewerKept()
    {
        var service = new EmailFilterService();
        var spans = service.Detect(PhonePolicy(), "ctx", Sample);
        var subjectSpan = spans.Single(s => s.ParagraphIndex == 0);

        // The reviewer rejected the subject's span and kept the rest.
        var applied = Parse(service.Apply(PhonePolicy(), Sample, spans.Where(s => s != subjectSpan).ToList()));

        Assert.Equal("Reach me at secret@example.com", applied.Subject);
        Assert.DoesNotContain("secret@example.com", applied.TextBody);
        Assert.DoesNotContain("555-123-4567", applied.TextBody);
    }

    [Fact]
    public void AManualSelectionInTheBodyIsApplied()
    {
        var service = new EmailFilterService();
        var fields = service.ReadFields(PhonePolicy(), Sample);
        var body = fields.Single(f => f.IsBody);
        var start = body.Text.IndexOf("Thanks", StringComparison.Ordinal);

        // A word the detector would not flag, with no replacement of its own.
        var manual = new OfficeRedactionSpan
            { ParagraphIndex = body.Index, CharacterStart = start, CharacterEnd = start + "Thanks".Length, Text = "Thanks" };

        var output = service.ReadFields(PhonePolicy(), service.Apply(PhonePolicy(), Sample, new[] { manual }));

        Assert.Contains("{{{REDACTED-custom}}}", output.Single(f => f.IsBody).Text);
        Assert.DoesNotContain("Thanks", output.Single(f => f.IsBody).Text);
        Assert.Contains("secret@example.com", output.Single(f => f.Label == "Subject").Text);
    }

    [Fact]
    public void ApplyIgnoresSpansOutsideTheirFieldAndMergesOverlaps()
    {
        var service = new EmailFilterService();
        var spans = new List<OfficeRedactionSpan>
        {
            new() { ParagraphIndex = 0, CharacterStart = 0, CharacterEnd = 5, Replacement = "[A]" },
            new() { ParagraphIndex = 0, CharacterStart = 3, CharacterEnd = 8, Replacement = "[B]" },
            new() { ParagraphIndex = 0, CharacterStart = 5, CharacterEnd = 10_000, Replacement = "[C]" },
            new() { ParagraphIndex = 99, CharacterStart = 0, CharacterEnd = 1, Replacement = "[D]" }
        };

        var output = Parse(service.Apply(PhonePolicy(), Sample, spans));

        // The overlapping spans merge into one, 0 to 8, which keeps the first one's replacement.
        Assert.Equal("[A] at secret@example.com", output.Subject);
    }

    private static (int, int, int, string, string) Key(OfficeRedactionSpan s) =>
        (s.ParagraphIndex, s.CharacterStart, s.CharacterEnd, s.Text, s.Replacement);
}
