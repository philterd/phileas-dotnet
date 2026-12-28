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
using Phileas.Model;
using Phileas.Policy;
using Phileas.Services;
using Phileas.Services.Pdf;
using UglyToad.PdfPig;

namespace Phileas.Tests.Conformance;

/// <summary>Runs one corpus case, as SCHEMA.md in phileas-conformance defines it.</summary>
internal static class ConformanceCase
{
    private const double ConfidenceTolerance = 0.005;

    /// <summary>Returns what does not match, or nothing when the case passes.</summary>
    public static IReadOnlyList<string> Run(string root, string policyJson, JsonElement testCase)
    {
        var expect = testCase.GetProperty("expect");
        try
        {
            if (testCase.TryGetProperty("document", out var document))
                return RunPdf(policyJson, File.ReadAllBytes(Path.Combine(root, document.GetString()!)), expect);

            var text = testCase.GetProperty("text").GetString()!;
            if (!expect.TryGetProperty("refused", out _))
                return Compare(expect, Filter(policyJson, text));
            try
            {
                return new[] { $"refused: expected an error, got \"{Filter(policyJson, text).FilteredText}\"" };
            }
            catch (Exception)
            {
                return Array.Empty<string>();
            }
        }
        catch (Exception ex)
        {
            return new[] { $"threw {ex.GetType().Name}: {ex.Message}" };
        }
    }

    // A new service for each case, so nothing one stores, such as a consistent replacement, reaches another.
    private static TextFilterResult Filter(string policyJson, string text) =>
        new FilterService().Filter(PolicySerializer.DeserializeFromJson(policyJson), "context", 0, text);

    public static IReadOnlyList<string> Compare(JsonElement expect, TextFilterResult result)
    {
        var problems = new List<string>();
        var spans = result.Spans.OrderBy(s => s.CharacterStart).ThenBy(s => s.CharacterEnd).ToList();
        var expected = expect.GetProperty("spans").EnumerateArray().ToList();

        var want = expected.Select(s => Describe(s.GetProperty("start").GetInt32(), s.GetProperty("end").GetInt32(),
            s.GetProperty("type").GetString()!, s.GetProperty("text").GetString()!)).ToList();
        var got = spans.Select(s =>
            Describe(s.CharacterStart, s.CharacterEnd, s.FilterType.GetFilterTypeName(), s.Text)).ToList();
        if (!want.SequenceEqual(got))
            problems.Add($"spans: expected {List(want)}, got {List(got)}");
        else
            for (var i = 0; i < spans.Count; i++)
                if (expected[i].TryGetProperty("confidence", out var confidence) &&
                    Math.Abs(confidence.GetDouble() - spans[i].Confidence) >= ConfidenceTolerance)
                    problems.Add($"confidence of {got[i]}: expected {confidence}, got {spans[i].Confidence}");

        if (expect.TryGetProperty("filtered_text", out var filtered) && filtered.GetString() != result.FilteredText)
            problems.Add($"filtered_text: expected \"{filtered.GetString()}\", got \"{result.FilteredText}\"");

        if (expect.TryGetProperty("properties", out var properties))
            foreach (var property in properties.EnumerateArray())
                if (!Holds(property.GetString()!, spans, result.FilteredText))
                    problems.Add($"{property}: does not hold for \"{result.FilteredText}\"");

        return problems;
    }

    private static bool Holds(string property, List<Span> spans, string filteredText) => property switch
    {
        "original-absent" => spans.All(s => !filteredText.Contains(s.Text, StringComparison.Ordinal)),
        "replacement-differs" => spans.All(s => s.Text != s.Replacement),
        "format-preserved" => spans.All(s => SameShape(s.Text, s.Replacement)),
        "consistent-within-document" => spans.GroupBy(s => s.Text)
            .All(g => g.Select(s => s.Replacement).Distinct().Count() == 1),
        "distinct-values-differ" => spans.GroupBy(s => s.Replacement)
            .All(g => g.Select(s => s.Text).Distinct().Count() == 1),
        _ => throw new NotSupportedException($"unknown property {property}: this loader needs to learn it")
    };

    private static bool SameShape(string original, string replacement) =>
        original.Length == replacement.Length && original.Zip(replacement).All(p =>
            char.IsDigit(p.First) ? char.IsDigit(p.Second)
            : char.IsLetter(p.First) ? char.IsLetter(p.Second)
            : p.First == p.Second);

    private static IReadOnlyList<string> RunPdf(string policyJson, byte[] input, JsonElement expect)
    {
        var output = new PdfFilterService().Filter(PolicySerializer.DeserializeFromJson(policyJson), "context", input,
            MimeType.ApplicationPdf).Document;
        using var pdf = PdfDocument.Open(output);

        var expected = expect.GetProperty("pages").EnumerateArray().ToList();
        if (expected.Count != pdf.NumberOfPages)
            return new[] { $"pages: expected {expected.Count}, got {pdf.NumberOfPages}" };

        var problems = new List<string>();
        for (var i = 0; i < expected.Count; i++)
        {
            // A rasterized page has no text. Words joined by one space are the text with its whitespace collapsed.
            var want = expected[i].TryGetProperty("text", out var text) ? text.GetString()! : "";
            var got = string.Join(" ", pdf.GetPage(i + 1).GetWords().Select(w => w.Text));
            if (want != got)
                problems.Add($"page {i + 1}: expected \"{want}\", got \"{got}\"");
        }

        return problems;
    }

    private static string Describe(int start, int end, string type, string text) => $"[{start},{end}) {type} \"{text}\"";

    private static string List(IEnumerable<string> spans) => "[" + string.Join(", ", spans) + "]";
}
