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

using System.Diagnostics;
using System.Text.Json;
using Phileas.Filters.Rules.Dictionary;
using Phileas.Policy;
using Phileas.Policy.Filters;
using Phileas.Services;
using Xunit;

namespace Phileas.Tests.Dictionary;

// A bundled county or surname that is also a common word, such as "Cook" or "Brown", is reported only where it is used
// as one, as in Phileas for Java (philterd/phileas#702 and philterd/phileas#703).
public class CountyAndSurnameCommonWordsTests
{
    private static string Found(string text, string filter, object options) => string.Join(',', new FilterService()
        .Filter(PolicySerializer.DeserializeFromJson(JsonSerializer.Serialize(
            new { identifiers = new Dictionary<string, object> { [filter] = options } })), "context", 0, text)
        .Spans.OrderBy(span => span.CharacterStart).Select(span => span.Text));

    [Theory]
    [InlineData("The judge heard it.", "")]
    [InlineData("The next day we had coffee by the bay with the cook.", "")]
    [InlineData("Lake levels are down.", "")]
    [InlineData("She lives in Cook County.", "Cook")]
    [InlineData("Bay, Florida is on the form.", "Bay")]
    [InlineData("Bay, FL is on the form.", "Bay")]
    [InlineData("Bay, FLOOR 2 is on the form.", "")]
    [InlineData("She lives in Cook.", "Cook")]
    [InlineData("She lives in cook.", "")]
    [InlineData("COOK COUNTY JAIL", "COOK")]
    [InlineData("The Cook Parish clerk called.", "Cook")]
    [InlineData("Cook, Lake, and Will counties are open.", "Cook,Lake,Will")]
    [InlineData("Cook Co., Illinois is on the form.", "Cook")]
    [InlineData("Bell Co. sent a bill.", "")]
    [InlineData("The County of Orange is on the form.", "Orange")]
    [InlineData("The counties of Cook and Lake are open.", "Cook,Lake")]
    [InlineData("County: Orange", "Orange")]
    [InlineData("County Name:\u00a0Orange", "Orange")]
    [InlineData("Counties:\nLake\nBay\n", "Lake,Bay")]
    [InlineData("Joliet\tCook\t60601", "Cook")]
    [InlineData("Joliet | Cook | 60601", "Cook")]
    [InlineData("lake", "")]
    [InlineData("Cook has a new courthouse.", "")]
    [InlineData("cochise is not a common word.", "cochise")]
    public void ACountyThatIsACommonWordNeedsALocationContext(string text, string expected)
    {
        Assert.Equal(expected, Found(text, "county", new { }));
        Assert.Equal(expected, Found(text, "county", new { fuzzy = true }));
        Assert.Equal(expected, Found(text, "county", new { fuzzy = true, sensitivity = "off" }));
    }

    [Theory]
    [InlineData("The brown fence is young.", "")]
    [InlineData("The price is long.", "")]
    [InlineData("Price is not a factor.", "")]
    [InlineData("Mr. Brown is here.", "Brown")]
    [InlineData("We met Linda Brown.", "Brown")]
    [InlineData("Brown, Linda is on the form.", "Brown")]
    [InlineData("LINDA BROWN signed the form.", "BROWN")]
    [InlineData("The benefits are LONG.", "")]
    [InlineData("BROWN, LINDA", "BROWN")]
    [InlineData("SURNAME: BROWN", "BROWN")]
    [InlineData("Brown Linda is on the form.", "Brown")]
    [InlineData("J. Brown called.", "Brown")]
    [InlineData("Brown 1234", "Brown")]
    [InlineData("Price: to be decided.", "")]
    [InlineData("She left. Long lines formed.", "")]
    [InlineData("She left.\n\nLong lines formed.", "")]
    [InlineData("Brown", "Brown")]
    [InlineData("Present:\nBrown\nYoung\n", "Brown,Young")]
    [InlineData("Smith called. The smith and the miller left.", "Smith")]
    [InlineData("Martin called. He met martin.", "Martin,martin")]
    [InlineData("Brown called.", "")]
    [InlineData("Green-lit projects ended.", "")]
    public void ASurnameThatIsACommonWordMustBeUsedAsAName(string text, string expected)
    {
        Assert.Equal(expected, Found(text, "surname", new { }));
        Assert.Equal(expected, Found(text, "surname", new { fuzzy = true }));
        Assert.Equal(expected, Found(text, "surname", new { fuzzy = true, sensitivity = "off" }));
    }

    [Theory]
    [InlineData("The Orenge was ripe.", "")]
    [InlineData("She lives in Orenge.", "Orenge")]
    [InlineData("Orenge County", "Orenge")]
    [InlineData("The Cochize was open.", "Cochize")]
    public void AMisspellingOfACommonWordNeedsTheContextToo(string text, string expected)
    {
        Assert.Equal(expected, Found(text, "county", new { fuzzy = true }));
    }

    [Fact]
    public void AtMediumACommonWordIsNotReportedAsAnotherEntry()
    {
        Assert.Equal("", Found("the bee flew", "county", new { fuzzy = true, sensitivity = "medium" }));
        Assert.Equal("", Found("The price, (long) was", "surname", new { fuzzy = true, sensitivity = "medium" }));
    }

    [Fact]
    public void APolicysTermsNeedNoContext()
    {
        foreach (var fuzzy in new[] { false, true })
        {
            var policy = new Phileas.Policy.Policy
            {
                Identifiers = new Identifiers
                {
                    County = new County { Terms = ["Cook"], Fuzzy = fuzzy },
                    Surname = new Surname { Terms = ["Brown"], Fuzzy = fuzzy }
                }
            };

            Assert.Equal("the {{{REDACTED-county}}} has a {{{REDACTED-surname}}} coat",
                new FilterService().Filter(policy, "context", 0, "the cook has a brown coat").FilteredText);
        }
    }

    [Fact]
    public void LongTextTakesLittleTime()
    {
        var text = "Counties of " + string.Concat(Enumerable.Repeat("Cook, ", 5_000)) + new string(' ', 5_000)
                   + string.Concat(Enumerable.Repeat("Cook and ", 5_000));
        var timer = Stopwatch.StartNew();

        for (var i = text.IndexOf("Cook", StringComparison.Ordinal); i >= 0; i = text.IndexOf("Cook", i + 1, StringComparison.Ordinal))
            CountyCommonWords.InLocationContext(text, i, i + 4);

        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(20), timer.Elapsed.ToString());
    }
}
