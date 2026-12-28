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
using Phileas.Filters;
using Phileas.Filters.Rules.Dictionary;
using Phileas.Model;
using Phileas.Policy;
using Phileas.Services;
using Xunit;

namespace Phileas.Tests.Dictionary;

// A custom dictionary's classification was dropped by the fuzzy filter, and missing from every dictionary span.
// See #352.
public class DictionaryClassificationTests
{
    private static TextFilterResult Filter(string text, object identifiers) =>
        new FilterService().Filter(
            PolicySerializer.DeserializeFromJson(JsonSerializer.Serialize(new { identifiers })), "context", 0, text);

    private static TextFilterResult FilterWithStrategy(string text, bool fuzzy, object strategy) => Filter(text, new
    {
        dictionaries = new[]
        {
            new
            {
                classification = "conditions", terms = new[] { "asthma" }, fuzzy, sensitivity = "medium",
                customFilterStrategies = new[] { strategy }
            }
        }
    });

    // The exact term, and with fuzzy also a near match.
    [Theory]
    [InlineData("asthma", false)]
    [InlineData("asthma", true)]
    [InlineData("astma", true)]
    public void AStrategySeesTheClassification(string value, bool fuzzy)
    {
        Assert.Equal("has {{{REDACTED-custom-dictionary}}} now", FilterWithStrategy($"has {value} now", fuzzy,
            new { strategy = "REDACT", condition = "type == \"conditions\"" }).FilteredText);
        Assert.Equal($"has {value} now", FilterWithStrategy($"has {value} now", fuzzy,
            new { strategy = "REDACT", condition = "type == \"medications\"" }).FilteredText);
        Assert.Equal($"has {value} now", FilterWithStrategy($"has {value} now", fuzzy,
            new { strategy = "REDACT", condition = "type != \"conditions\"" }).FilteredText);
        Assert.Equal("has <conditions> now", FilterWithStrategy($"has {value} now", fuzzy,
            new { strategy = "REDACT", redactionFormat = "<%l>" }).FilteredText);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EachDictionarysSpansHaveItsOwnClassification(bool fuzzy)
    {
        var result = Filter("asthma metformin Quorlan", new
        {
            dictionaries = new object[]
            {
                new { classification = "conditions", terms = new[] { "asthma" }, fuzzy },
                new { classification = "medications", terms = new[] { "metformin" }, fuzzy },
                new { terms = new[] { "Quorlan" }, fuzzy }
            }
        });

        Assert.Equal(["conditions", "medications", null],
            result.Spans.OrderBy(span => span.CharacterStart).Select(span => span.Classification));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ANameOrLocationSpanHasNoClassification(bool fuzzy)
    {
        var span = Assert.Single(Filter("saw Johnson", new { surname = new { fuzzy } }).Spans);

        Assert.Equal(FilterType.Surname, span.FilterType);
        Assert.Null(span.Classification);
    }

    [Fact]
    public void TheFuzzyFilterCanBeBuiltWithoutAClassification()
    {
        var policy = PolicySerializer.DeserializeFromJson("""{"identifiers":{"dictionaries":[{"terms":["asthma"]}]}}""");
        var configuration = new FilterConfiguration.Builder()
            .WithStrategies([new Phileas.Filters.Strategies.Rules.CustomDictionaryFilterStrategy()]).Build();
        var filter = new FuzzyDictionaryFilter(FilterType.CustomDictionary, configuration, SensitivityLevel.Medium,
            ["asthma"], false);

        Assert.Null(Assert.Single(filter.Filter(policy, "context", 0, "has asthma").Spans).Classification);
    }
}
