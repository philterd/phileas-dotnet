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

using System.Net;
using System.Text;
using Phileas.Filters;
using Phileas.Filters.PhEye;
using Phileas.Policy;
using Phileas.Policy.Filters;
using Phileas.Services;
using Xunit;

namespace Phileas.Tests;

// #290: config.postFilters trims custom identifiers, sections and PhEye values, as it does every other filter's.
public class PostFilterCoverageTests
{
    private static Phileas.Model.TextFilterResult Filter(string identifiers, string text, string postFilters = "") =>
        new FilterService().Filter(PolicySerializer.DeserializeFromJson(
            $"{{\"config\":{{\"postFilters\":{{{postFilters}}}}},\"identifiers\":{{{identifiers}}}}}"), "context", 0, text);

    private static string Identifier(string pattern, string options = "") =>
        $"\"identifiers\":[{{\"classification\":\"account\",\"pattern\":\"{pattern}\"{options}}}]";

    private static string Section(string end) =>
        $"\"sections\":[{{\"startPattern\":\"BEGIN\",\"endPattern\":\"{end}\"}}]";

    [Theory]
    [InlineData("removeTrailingPeriods", @"\\.?", ".")]
    [InlineData("removeTrailingSpaces", " ?", " ")]
    [InlineData("removeTrailingNewLines", @"\\n?", "\n")]
    public void EachSettingTrimsCustomIdentifiersAndSections(string setting, string ending, string character)
    {
        foreach (var (identifiers, value) in new[]
                 {
                     (Identifier(@"ACCT-\\d{6}" + ending), "ACCT-482913"), (Section("END" + ending), "BEGIN x END")
                 })
        {
            var text = "See " + value + character + "Closed";

            var trimmed = Assert.Single(Filter(identifiers, text, $"\"{setting}\":true").Spans);
            Assert.Equal(value, trimmed.Text);
            Assert.Equal(value, text[trimmed.CharacterStart..trimmed.CharacterEnd]);
            Assert.Equal(value, Assert.Single(Filter(identifiers, text).Spans).Text);

            var kept = Assert.Single(Filter(identifiers, text, $"\"{setting}\":false").Spans);
            Assert.Equal(value + character, kept.Text);
            Assert.Equal(value + character, text[kept.CharacterStart..kept.CharacterEnd]);
        }
    }

    [Fact]
    public void TheReplacementIsMadeFromTheTrimmedValue()
    {
        const string mask = ",\"identifierFilterStrategies\":[{\"strategy\":\"MASK\"}]";
        Assert.Equal("Account ***********. Closed.",
            Filter(Identifier(@"ACCT-\\d{6}\\.?", mask), "Account ACCT-482913. Closed.").FilteredText);
    }

    [Fact]
    public void ACaptureGroupIsTrimmed() =>
        Assert.Equal("482913", Assert.Single(Filter(Identifier(@"ACCT-(\\d{6}\\.?)", ",\"groupNumber\":1"),
            "Account ACCT-482913. Closed.").Spans).Text);

    [Fact]
    public void AValueOfOnlyTrimmedCharactersIsDropped() =>
        Assert.Empty(Filter(Identifier(@"\\.{3}"), "Wait... what").Spans);

    [Fact]
    public void AnIgnoredTermMatchesTheTrimmedValue() =>
        Assert.Empty(Filter(Identifier(@"ACCT-\\d{6}\\.?", ",\"ignored\":[\"ACCT-482913\"]"),
            "Account ACCT-482913. Closed.").Spans);

    [Theory]
    [InlineData("ACCT-482913", 0)]
    [InlineData("ACCT-482913.", 1)]
    public void APolicyWideIgnoredTermIsComparedWithTheTrimmedValue(string term, int spans)
    {
        var policy = PolicySerializer.DeserializeFromJson(
            $"{{\"ignored\":[{{\"name\":\"known\",\"terms\":[\"{term}\"]}}],\"identifiers\":{{{Identifier(@"ACCT-\\d{6}\\.?")}}}}}");
        Assert.Equal(spans, new FilterService().Filter(policy, "context", 0, "Account ACCT-482913. Closed.").Spans.Count);
    }

    [Fact]
    public void AValueAfterACueWordIsTrimmed()
    {
        var policy = new Phileas.Policy.Policy
        {
            Identifiers = new Identifiers
            {
                CustomIdentifiers = [new Identifier { Pattern = @"\d{6}\.?", CueWords = ["account"] }]
            }
        };
        Assert.Equal("482913",
            Assert.Single(new FilterService().Filter(policy, "context", 0, "account 482913. Closed").Spans).Text);
    }

    [Theory]
    [InlineData("\"John Smith Jr.\"", true, "John Smith Jr")]
    [InlineData("\"John Smith Jr.\"", false, "John Smith Jr.")]
    [InlineData("null", true, null)]
    public void APhEyeValueIsTrimmed(string reported, bool remove, string? expected)
    {
        const string text = "Call John Smith Jr. today";
        var config = new FilterConfiguration.Builder().WithWindowSize(5)
            .WithPostFilters(new PostFilters { RemoveTrailingPeriods = remove }).Build();
        using var filter = new PhEyeFilter(config,
            new PhEyeConfiguration { Endpoint = "http://localhost:8080", Labels = ["PERSON"] }, false, [],
            new HttpClient(new Handler($"[{{\"start\":5,\"end\":19,\"label\":\"PERSON\",\"text\":{reported},\"score\":0.9}}]")));

        var span = Assert.Single(filter.Filter(new Phileas.Policy.Policy(), "context", 0, text).Spans);

        Assert.Equal(expected, span.Text);
        Assert.Equal(expected ?? "John Smith Jr.", text[span.CharacterStart..span.CharacterEnd]);
    }

    private sealed class Handler(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StringContent(json, Encoding.UTF8, "application/json") });
    }
}
