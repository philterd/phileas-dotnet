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

using Phileas.Model;
using Phileas.Model.Metadata;
using Phileas.Policy;
using Phileas.Services;
using Xunit;

namespace Phileas.Tests;

public class ZipCodeStrategyTests
{
    private static string Json(string strategy)
        => $"{{ \"identifiers\": {{ \"zipCode\": {{ \"zipCodeFilterStrategy\": [{{ \"strategy\": \"{strategy}\" }}] }} }} }}";

    private static string Filter(string strategy, string text)
        => new FilterService().Filter(PolicySerializer.DeserializeFromJson(Json(strategy)), "c", 0, text).FilteredText;

    private static string Replace(string strategy, string token)
        => new Phileas.Filters.Strategies.Rules.ZipCodeFilterStrategy { Strategy = strategy }
            .GetReplacement("c", token, [], 1.0, null, null, null, null).Value;

    [Theory]
    [InlineData("90210")]
    [InlineData("90210-0110")]
    public void ZeroLeadingZeroesTheFirstThreeDigitsAndDropsTheExtension(string zipCode)
    {
        Assert.Equal("ZIP 00010.", Filter("ZERO_LEADING", $"ZIP {zipCode}."));
        Assert.Equal("ZIP 00010.", Filter("zero_leading", $"ZIP {zipCode}."));
    }

    [Theory]
    [InlineData("90210", "902")]
    [InlineData("90210-0110", "902")]
    [InlineData("57601", "576")]
    [InlineData("05901", "000")]
    [InlineData("82190", "000")]
    [InlineData("20250", "000")]
    [InlineData("00001", "000")]
    [InlineData("09865-1234", "000")]
    public void SafeHarborKeepsThePrefixOnlyOfAPopulousArea(string zipCode, string expected)
    {
        Assert.Equal($"ZIP {expected}.", Filter("SAFE_HARBOR", $"ZIP {zipCode}."));
    }

    [Fact]
    public void ATokenTooShortForTheStrategyIsNotLeftInTheOutput()
    {
        Assert.Equal("000", Replace("SAFE_HARBOR", "90"));
        Assert.Equal("{{{REDACTED-zip-code}}}", Replace("ZERO_LEADING", "9021"));
    }

    [Fact]
    public void ThePopulationOfAPrefixIsTheSumOfItsZipCodes()
    {
        var service = new ZipCodeMetadataService();
        var expected = Enumerable.Range(0, 100)
            .Select(suffix => service.GetMetadata($"902{suffix:00}"))
            .Where(zipCode => zipCode.Exists)
            .Sum(zipCode => zipCode.Population);

        Assert.Equal(expected, service.GetPopulationForPrefix("902"));
        Assert.Equal(0, service.GetPopulationForPrefix("000"));
    }

    [Theory]
    [InlineData("ZERO_LEADING")]
    [InlineData("SAFE_HARBOR")]
    public void AnotherFilterCannotUseAZipCodeStrategy(string strategy)
    {
        var json = $"{{ \"identifiers\": {{ \"ssn\": {{ \"ssnFilterStrategies\": [{{ \"strategy\": \"{strategy}\" }}] }} }} }}";

        Assert.Throws<PolicyValidationException>(() => PolicySerializer.DeserializeFromJson(json));
    }
}
