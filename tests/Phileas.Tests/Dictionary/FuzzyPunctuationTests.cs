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
using Phileas.Policy;
using Phileas.Services;
using Xunit;

namespace Phileas.Tests.Dictionary;

// #345: punctuation beside a word is not compared with the term, and is not part of a fuzzy match, as in Phileas for Java.
public class FuzzyPunctuationTests
{
    private static Phileas.Model.TextFilterResult Filter(string text, string sensitivity, object strategy, params string[] terms) =>
        new FilterService().Filter(PolicySerializer.DeserializeFromJson(JsonSerializer.Serialize(new
        {
            hmac = new { key = "test-key" },
            identifiers = new
            {
                dictionaries = new[]
                {
                    new { terms, fuzzy = true, sensitivity, customFilterStrategies = new[] { strategy } }
                }
            }
        })), "context", 0, text);

    private static readonly object Mask = new { strategy = "MASK" };

    [Theory]
    [InlineData("From Washingtom today", "From ********** today")]
    [InlineData("From Washingtom, today", "From **********, today")]
    [InlineData("From Washingtom.", "From **********.")]
    [InlineData("From (\"Washingtom\")!", "From (\"**********\")!")]
    [InlineData("From Washingtom's desk", "From Washingtom's desk")]
    public void PunctuationStaysInTheOutput(string text, string expected)
    {
        Assert.Equal(expected, Filter(text, "medium", Mask, "Washington").FilteredText);
        Assert.Equal(expected, Filter(text, "auto", Mask, "Washington").FilteredText);
    }

    [Theory]
    [InlineData("medium", "Washingtom", "HMAC_SHA256_REPLACE")]
    [InlineData("low", "Washingtom", "HMAC_SHA256_REPLACE")]
    [InlineData("low", "Woshingtom", "HMAC_SHA256_REPLACE")]
    [InlineData("low", "Washingtom", "HASH_SHA256_REPLACE")]
    public void AMisspellingHasOneTokenWhateverFollowsIt(string sensitivity, string word, string name)
    {
        var strategy = new { strategy = name };
        var tokens = new[] { "", ",", ".", ")", ";\n" }.Select(mark =>
        {
            var span = Assert.Single(Filter($"From {word}{mark} today", sensitivity, strategy, "Washington").Spans);
            Assert.Equal((word, 5, 15), (span.Text, span.CharacterStart, span.CharacterEnd));
            return span.Replacement;
        });

        Assert.Single(tokens.Distinct());
    }

    [Theory]
    [InlineData("medium", "From Washingtom, today", 0.7)]
    [InlineData("low", "From Washingtom, today", 0.5)]
    public void TheConfidenceIsStillTheLevels(string sensitivity, string text, double confidence)
    {
        Assert.Equal(confidence, Assert.Single(Filter(text, sensitivity, Mask, "Washington").Spans).Confidence);
    }

    [Fact]
    public void ATermKeepsItsOwnPunctuation()
    {
        Assert.Equal("(Acmo) Corp", Assert.Single(Filter("at (Acmo) Corp, today", "medium", Mask, "(Acme) Corp").Spans).Text);
    }

    [Fact]
    public void ABlankTermIsHarmless()
    {
        foreach (var sensitivity in new[] { "auto", "high", "medium", "low" })
            Assert.Equal("From **********, today",
                Filter("From Washington, today", sensitivity, Mask, "", " ", "Washington").FilteredText);
    }
}
