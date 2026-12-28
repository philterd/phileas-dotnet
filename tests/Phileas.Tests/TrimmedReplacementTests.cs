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

using Phileas.Policy;
using Phileas.Services;
using Xunit;

namespace Phileas.Tests;

// #345: a replacement is made from the value after config.postFilters trims its end, as in Phileas for Java.
public class TrimmedReplacementTests
{
    private static Phileas.Model.TextFilterResult Filter(string identifiers, string text, string config = "{}") =>
        new FilterService().Filter(PolicySerializer.DeserializeFromJson(
            $"{{\"hmac\":{{\"key\":\"test-key\"}},\"config\":{config},\"identifiers\":{{{identifiers}}}}}"), "context", 0, text);

    private static string Dictionary(string strategy, string options = "") =>
        $"\"dictionaries\":[{{\"terms\":[\"Acme Inc.\",\"Acme Inc\"]{options},\"customFilterStrategies\":[{strategy}]}}]";

    private static string Age(string strategy) => $"\"age\":{{\"ageFilterStrategies\":[{strategy}]}}";

    [Fact]
    public void AMaskIsAsLongAsTheTrimmedValue()
    {
        const string mask = "{\"strategy\":\"MASK\"}";
        Assert.Equal("at ********. today", Filter(Dictionary(mask), "at Acme Inc. today").FilteredText);
        Assert.Equal("at ********. today",
            Filter(Dictionary(mask, ",\"fuzzy\":true,\"sensitivity\":\"medium\""), "at Acma Inc. today").FilteredText);
        Assert.Equal("He is ****** today", Filter(Age(mask), "He is 45 yrs today").FilteredText);
    }

    [Theory]
    [InlineData("HASH_SHA256_REPLACE")]
    [InlineData("HMAC_SHA256_REPLACE")]
    public void AValueHasOneTokenWithAndWithoutThePeriod(string strategy)
    {
        var json = $"{{\"strategy\":\"{strategy}\"}}";
        Assert.Equal(Assert.Single(Filter(Dictionary(json), "at Acme Inc today").Spans).Replacement,
            Assert.Single(Filter(Dictionary(json), "at Acme Inc. today").Spans).Replacement);
        Assert.Equal(Assert.Single(Filter(Age(json), "He is 45 yrs").Spans).Replacement,
            Assert.Single(Filter(Age(json), "He is 45 yrs.\nok").Spans).Replacement);
    }

    [Fact]
    public void AValueThatIsNotTrimmedKeepsItsPeriod()
    {
        Assert.Equal("at *********", Filter(Dictionary("{\"strategy\":\"MASK\"}", ",\"fuzzy\":true,\"sensitivity\":\"medium\"").Replace(",\"Acme Inc\"", ""), "at Acma Inc.",
            "{\"postFilters\":{\"removeTrailingPeriods\":false}}").FilteredText);
    }

    [Fact]
    public void AConditionStillSeesTheWholeMatch()
    {
        Assert.Equal("at ********. today",
            Filter(Dictionary("{\"strategy\":\"MASK\",\"condition\":\"token == \\\"Acme Inc.\\\"\"}"), "at Acme Inc. today").FilteredText);
    }

    [Fact]
    public void AnEncryptedValueDecryptsToTheTrimmedValue()
    {
        const string key = "000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f";
        var policy = PolicySerializer.DeserializeFromJson(
            $"{{\"fpe\":{{\"key\":\"{key}\",\"tweak\":\"d8e7920afa330a73\"}},\"identifiers\":{{{Dictionary("{\"strategy\":\"FPE_ENCRYPT_REPLACE\"}").Replace("Acme", "Acme 441763")}}}}}");
        var with = Assert.Single(new FilterService().Filter(policy, "context", 0, "at Acme 441763 Inc.").Spans);
        var without = Assert.Single(new FilterService().Filter(policy, "context", 0, "at Acme 441763 Inc").Spans);
        Assert.Equal(without.Replacement, with.Replacement);
        Assert.Equal("Acme 441763 Inc".Length, with.Replacement.Length);
    }
}
