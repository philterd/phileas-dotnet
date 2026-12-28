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

using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Phileas.Filters;
using Phileas.Filters.Strategies.Rules;
using Phileas.Model;
using Phileas.Policy;
using Phileas.Services;
using Phileas.Services.Email;
using Phileas.Services.Generators;
using Phileas.Services.Office;
using Phileas.Services.Pdf;
using SkiaSharp;
using Xunit;
using PhileasPolicy = Phileas.Policy.Policy;

namespace Phileas.Tests;

// #231: every occurrence of a value in one document gets the same replacement. The cases follow Phileas for Java's
// DocumentReplacementScopeTest. Every value is invented.
[Collection("Pdf")]
public class DocumentReplacementScopeTests
{
    private const string Phone = "212-555-0187";
    private const string Zip = "90210";
    private const string RandomDates = @"""date"":{""dateFilterStrategies"":[{""strategy"":""SHIFT"",""shiftRandom"":true}]}";

    // Enough documents that independent random replacements cannot all be equal by chance.
    private const int Documents = 8;

    private static PhileasPolicy Load(params string[] identifiers) =>
        PolicySerializer.DeserializeFromJson("{\"identifiers\":{" + string.Join(",", identifiers) + "}}");

    private static string Random(string filter, string scope = "DOCUMENT") =>
        $@"""{filter}"":{{""{filter}FilterStrategies"":[{{""strategy"":""RANDOM_REPLACE"",""replacementScope"":""{scope}""}}]}}";

    private static List<string> Replacements(IEnumerable<Span> spans, string text) =>
        spans.Where(span => span.Text == text).Select(span => span.Replacement!).ToList();

    private static int DaysMoved(Span span) =>
        (DateTime.ParseExact(span.Replacement!, "yyyy-MM-dd", CultureInfo.InvariantCulture)
         - DateTime.ParseExact(span.Text!, "yyyy-MM-dd", CultureInfo.InvariantCulture)).Days;

    [Fact]
    public void EveryOccurrenceOfAValueGetsOneReplacement()
    {
        var result = new FilterService().Filter(Load(Random("phoneNumber"), Random("zipCode")), "ctx", 0,
            $"Call {Phone} or {Phone} at {Zip}. Again {Phone}, zip {Zip}.");

        Assert.Equal(3, Replacements(result.Spans, Phone).Count);
        Assert.Single(Replacements(result.Spans, Phone).Distinct());
        Assert.Equal(2, Replacements(result.Spans, Zip).Count);
        Assert.Single(Replacements(result.Spans, Zip).Distinct());
        Assert.DoesNotContain(Phone, result.FilteredText);
    }

    [Fact]
    public void EachDocumentInOneContextGetsItsOwnReplacements()
    {
        var service = new FilterService(new InMemoryContextService());
        var policy = Load(Random("phoneNumber"));

        var replacements = Enumerable.Range(0, Documents)
            .SelectMany(_ => Replacements(service.Filter(policy, "ctx", 0, $"Call {Phone}.").Spans, Phone)).Distinct();

        Assert.True(replacements.Count() > 1);
    }

    [Fact]
    public void TheCallersContextIsNotUsed()
    {
        var context = new RecordingContextService();

        new FilterService().Filter(Load(Random("phoneNumber"), RandomDates), "ctx", 0,
            $"Call {Phone} on 2024-03-05 and {Phone} on 2024-03-09.", context);

        Assert.Empty(context.Calls);
    }

    [Fact]
    public void AContextStillKeepsItsReplacementsAcrossDocuments()
    {
        var context = new RecordingContextService();
        var policy = Load(Random("phoneNumber", "CONTEXT"));

        var replacements = Enumerable.Range(0, 3).SelectMany(_ => Replacements(
            new FilterService().Filter(policy, "ctx", 0, $"Call {Phone} or {Phone}.", context).Spans, Phone)).ToList();

        Assert.Equal(6, replacements.Count);
        Assert.Single(replacements.Distinct());
        Assert.Contains("Put " + Phone, context.Calls);
    }

    [Fact]
    public void ARandomShiftMovesEveryDateOfADocumentByTheSameDays()
    {
        // Two strategies: the shift belongs to the document, not to the strategy.
        var policy = Load(@"""date"":{""dateFilterStrategies"":[
            {""strategy"":""SHIFT"",""shiftRandom"":true,""condition"":""token == \""2024-03-05\""""},
            {""strategy"":""SHIFT"",""shiftRandom"":true}]}");

        var shifts = new HashSet<int>();
        for (var i = 0; i < Documents; i++)
        {
            var spans = new FilterService().Filter(policy, "ctx", 0, "Seen 2024-03-05, again 2024-03-09, and 2024-07-20.").Spans;
            Assert.Equal(3, spans.Count);
            shifts.Add(Assert.Single(spans.Select(DaysMoved).Distinct()));
        }

        Assert.True(shifts.Count > 1);
    }

    [Fact]
    public void RulesWithTheSameSettingsShareAReplacementAndOthersDoNot()
    {
        static SsnFilterStrategy Rule(string id, string color, string format) => new()
        {
            PolicyStrategy = new Policy.Filters.Strategies.SsnFilterStrategy
                { Id = id, Color = color, RedactionFormat = format }
        };

        var document = DocumentContextService.ForDocument();
        string? Get(AbstractFilterStrategy rule, FilterType type, string? made) =>
            document.GetOrAddReplacement(rule, type, "Paris", () => made);

        Assert.Null(Get(Rule("a", "red", "x"), FilterType.LocationCity, null));
        Assert.Equal("Denver", Get(Rule("a", "red", "x"), FilterType.LocationCity, "Denver"));
        Assert.Equal("Denver", Get(Rule("b", "blue", "x"), FilterType.LocationCity, "Lyon"));
        Assert.Equal("Lyon", Get(Rule("a", "red", "y"), FilterType.LocationCity, "Lyon"));
        Assert.Equal("Avery", Get(Rule("a", "red", "x"), FilterType.FirstName, "Avery"));
        // Made without a policy, each is a rule of its own.
        Assert.Equal("Oslo", Get(new SsnFilterStrategy(), FilterType.LocationCity, "Oslo"));
        Assert.Equal("Rome", Get(new SsnFilterStrategy(), FilterType.LocationCity, "Rome"));
    }

    [Fact]
    public void AGeneratorIsAskedOncePerValueInADocument()
    {
        var generator = new CountingGenerator();
        SsnFilterStrategy Strategy(IContextService document) => new()
        {
            Strategy = "MAP_REPLACE", ReplacementGenerator = generator, ContextService = document,
            PolicyStrategy = new Policy.Filters.Strategies.SsnFilterStrategy()
        };
        static string Replace(SsnFilterStrategy strategy) =>
            strategy.GetReplacement("ctx", "078-05-1120", [], 0.9, null, null, null, null).Value;

        var document = DocumentContextService.ForDocument();
        Assert.Equal("GENERATED-1", Replace(Strategy(document)));
        Assert.Equal("GENERATED-1", Replace(Strategy(document)));
        Assert.Equal("GENERATED-2", Replace(Strategy(DocumentContextService.ForDocument())));

        // Checking a generated value is not filtering the document, so it neither uses nor stores a replacement.
        AbstractFilterStrategy.SetRescanning(true);
        try
        {
            Assert.Contains("REDACTED", Replace(Strategy(document)));
        }
        finally
        {
            AbstractFilterStrategy.SetRescanning(false);
        }
    }

    [Fact]
    public void ConcurrentCallsKeepTheirOwnReplacements()
    {
        var service = new FilterService(new InMemoryContextService());
        var policy = Load(Random("phoneNumber"));
        var perCall = new List<string>[32];

        Parallel.For(0, perCall.Length, i => perCall[i] =
            Replacements(service.Filter(policy, "ctx", 0, $"Call {Phone} or {Phone}.").Spans, Phone));

        Assert.All(perCall, call => Assert.Equal(2, call.Count));
        Assert.All(perCall, call => Assert.Single(call.Distinct()));
        Assert.True(perCall.SelectMany(call => call).Distinct().Count() > 1);
    }

    [Fact]
    public void ThePiecesOfSplitTextAreOneDocument()
    {
        var policy = Load(Random("phoneNumber"));
        policy.Config.Splitting = new Splitting { Enabled = true, Threshold = 30, Method = "newline" };

        var result = new FilterService().Filter(policy, "ctx", 0, $"Call {Phone} today.\nOr call {Phone} later.\nOr {Phone}.");

        Assert.Equal(3, Replacements(result.Spans, Phone).Count);
        Assert.Single(Replacements(result.Spans, Phone).Distinct());
    }

    [Theory]
    [InlineData("DOCUMENT")]
    [InlineData("CONTEXT")] // with no context service, the store is made for the document
    public void ThePagesOfAPdfAreOneDocument(string scope)
    {
        var result = new PdfFilterService().Filter(Load(Random("phoneNumber", scope)), "ctx",
            TextPdf($"Call {Phone} today.", $"Or call {Phone} later."), MimeType.ApplicationPdf);

        Assert.Equal(2, Replacements(result.Spans, Phone).Count);
        Assert.Single(Replacements(result.Spans, Phone).Distinct());
    }

    [Fact]
    public void TheFieldsAndAttachmentsOfAnEmailAreOneDocument()
    {
        var eml = $"From: a@example.com\r\nSubject: Call {Phone}\r\nMIME-Version: 1.0\r\n"
                  + "Content-Type: multipart/mixed; boundary=\"b\"\r\n\r\n--b\r\nContent-Type: text/plain\r\n\r\n"
                  + $"Call {Phone} today.\r\n--b\r\nContent-Type: text/plain; name=\"note.txt\"\r\n"
                  + $"Content-Disposition: attachment; filename=\"note.txt\"\r\n\r\nOr {Phone}.\r\n--b--\r\n";
        var policy = PolicySerializer.DeserializeFromJson(
            "{\"config\":{\"email\":{\"attachments\":\"redact\"}},\"identifiers\":{" + Random("phoneNumber") + "}}");

        var result = new EmailFilterService().Filter(policy, "ctx", Encoding.ASCII.GetBytes(eml));
        var output = Encoding.ASCII.GetString(result.Document);

        var replacement = Assert.Single(result.Spans.Select(span => span.Replacement).Distinct());
        Assert.DoesNotContain(Phone, output);
        Assert.Equal(3, output.Split(replacement!).Length - 1);
    }

    [Fact]
    public void APdfAttachmentIsPartOfTheMessage()
    {
        var pdf = Convert.ToBase64String(TextPdf($"Call {Phone} today."), Base64FormattingOptions.InsertLineBreaks);
        var eml = $"From: a@example.com\r\nSubject: Call {Phone}\r\nMIME-Version: 1.0\r\n"
                  + "Content-Type: application/pdf; name=\"r.pdf\"\r\nContent-Transfer-Encoding: base64\r\n"
                  + $"Content-Disposition: attachment; filename=\"r.pdf\"\r\n\r\n{pdf}\r\n";
        // A PDF's replacements are not in the message's result, so the generator counts them.
        using var ollama = new OllamaStub();
        var policy = PolicySerializer.DeserializeFromJson(
            "{\"config\":{\"email\":{\"attachments\":\"redact\"}},\"generators\":{\"g\":{\"type\":\"ollama\",\"endpoint\":\""
            + ollama.Endpoint + "\",\"model\":\"m\",\"prompt\":\"Replace {{token}}.\",\"timeoutMs\":5000}},\"identifiers\":{"
            + "\"phoneNumber\":{\"phoneNumberFilterStrategies\":[{\"strategy\":\"MAP_REPLACE\",\"generator\":\"g\"}]}}}");

        var result = new EmailFilterService().Filter(policy, "ctx", Encoding.ASCII.GetBytes(eml));

        Assert.Contains("GENERATED1", Encoding.ASCII.GetString(result.Document));
        Assert.Equal(1, ollama.Calls);
    }

    [Fact]
    public void PhEyeNamesGetOneReplacement()
    {
        using var pheye = new PhEyeStub();
        var policy = PolicySerializer.DeserializeFromJson(
            "{\"identifiers\":{\"pheyes\":[{\"phEyeConfiguration\":{\"endpoint\":\"" + pheye.Endpoint
            + "\",\"labels\":[\"Person\"]},\"phEyeFilterStrategies\":[{\"strategy\":\"RANDOM_REPLACE\"}]}]}}");

        var result = new FilterService().Filter(policy, "ctx", 0, "Ann called. Later Ann wrote, and Ann left.");

        Assert.Equal(3, Replacements(result.Spans, "Ann").Count);
        Assert.Single(Replacements(result.Spans, "Ann").Distinct());
    }

    [Theory]
    [InlineData("DOCUMENT")]
    [InlineData("CONTEXT")]
    public void OneDocumentCanBeFilteredInSeveralCalls(string scope)
    {
        var policy = Load(Random("phoneNumber", scope), RandomDates);
        var service = new FilterService();
        var document = DocumentContextService.ForDocument();

        var spans = WordDocumentRedactor.Redact(Docx($"Call {Phone} on 2024-03-05.", $"Or {Phone} on 2024-03-09."),
            text => service.Filter(policy, "ctx", 0, text, document)).Spans;

        Assert.Equal(2, spans.Count(span => span.Text == Phone));
        Assert.Single(spans.Where(span => span.Text == Phone).Select(span => span.Replacement).Distinct());
        var dates = spans.Where(span => span.Text != Phone)
            .Select(span => DateTime.Parse(span.Replacement!, CultureInfo.InvariantCulture)).ToList();
        Assert.Equal(4, (dates[1] - dates[0]).Days);
    }

    [Fact]
    public void ADocumentUsesTheFilterServicesContext()
    {
        var context = new RecordingContextService();
        var service = new FilterService(context);

        service.Filter(Load(Random("phoneNumber", "CONTEXT")), "ctx", 0, $"Call {Phone}.", DocumentContextService.ForDocument());

        Assert.Contains("Put " + Phone, context.Calls);
    }

    private static byte[] Docx(params string[] paragraphs)
    {
        using var stream = new MemoryStream();
        using (var word = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
            word.AddMainDocumentPart().Document = new Document(new Body(
                paragraphs.Select(text => new Paragraph(new Run(new Text(text))))));
        return stream.ToArray();
    }

    private static byte[] TextPdf(params string[] pages)
    {
        using var stream = new MemoryStream();
        using (var document = SKDocument.CreatePdf(stream))
        using (var font = new SKFont(SKTypeface.Default, 14))
        using (var paint = new SKPaint())
        {
            foreach (var page in pages)
            {
                document.BeginPage(612, 792).DrawText(page, 72, 100, font, paint);
                document.EndPage();
            }

            document.Close();
        }

        return stream.ToArray();
    }

    // Answers each request on a local port with Answer.
    private abstract class HttpStub : IDisposable
    {
        private readonly HttpListener _listener = new();

        protected HttpStub()
        {
            using (var free = new TcpListener(IPAddress.Loopback, 0))
            {
                free.Start();
                Endpoint = $"http://localhost:{((IPEndPoint)free.LocalEndpoint).Port}";
            }

            _listener.Prefixes.Add(Endpoint + "/");
            _listener.Start();
            _ = Task.Run(Serve);
        }

        public string Endpoint { get; }

        public void Dispose() => _listener.Close();

        protected abstract string Answer();

        private async Task Serve()
        {
            try
            {
                while (true)
                {
                    var exchange = await _listener.GetContextAsync();
                    exchange.Response.ContentType = "application/json";
                    exchange.Response.Close(Encoding.UTF8.GetBytes(Answer()), willBlock: false);
                }
            }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException)
            {
                // Closed by the test.
            }
        }
    }

    private sealed class OllamaStub : HttpStub
    {
        private int _calls;

        public int Calls => _calls;

        protected override string Answer() => "{\"response\":\"GENERATED" + Interlocked.Increment(ref _calls) + "\"}";
    }

    private sealed class PhEyeStub : HttpStub
    {
        protected override string Answer() => "[" + string.Join(",", new[] { 0, 18, 33 }.Select(start =>
            $"{{\"start\":{start},\"end\":{start + 3},\"label\":\"Person\",\"text\":\"Ann\",\"score\":0.9}}")) + "]";
    }

    private sealed class CountingGenerator : IReplacementGenerator
    {
        private int _calls;

        public string Generate(string token, string? label) => $"GENERATED-{++_calls}";
    }

    private sealed class RecordingContextService : IContextService
    {
        private readonly InMemoryContextService _store = new();

        public List<string> Calls { get; } = [];

        public string? Get(string contextName, string token)
        {
            Calls.Add("Get " + token);
            return _store.Get(contextName, token);
        }

        public void Put(string contextName, string token, string replacement)
        {
            Calls.Add("Put " + token);
            _store.Put(contextName, token, replacement);
        }
    }
}
