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

using Phileas.Services;
using Phileas.Services.Anonymization;
using Xunit;

namespace Phileas.Tests.Anonymization;

public class DateAnonymizationServiceTests
{
    private const string Token = "2023-01-15";

    [Fact]
    public void RealisticReplacement()
    {
        var service = new DateAnonymizationService(new InMemoryContextService(), new Random(), AnonymizationMethod.Realistic);
        const string token = Token;
        var replacement = service.Anonymize(token);
        Assert.NotNull(replacement);
        Assert.NotEmpty(replacement);
        Assert.NotEqual(token, replacement);
    }

    [Fact]
    public void UuidReplacement()
    {
        var service = new DateAnonymizationService(new InMemoryContextService(), new Random(), AnonymizationMethod.Uuid);
        var replacement = service.Anonymize(Token);
        Assert.NotEqual(Token, replacement);
        Assert.True(replacement.Length >= 32);
    }

    [Fact]
    public void FromListReplacement()
    {
        var candidates = new List<string> { "AAA", "BBB", "CCC" };
        var service = new DateAnonymizationService(new InMemoryContextService(), new Random(), candidates);
        Assert.Contains(service.Anonymize(Token), candidates);
    }

    [Fact]
    public void ExposesContextService()
    {
        var service = new DateAnonymizationService(new InMemoryContextService());
        Assert.NotNull(service.GetContextService());
    }

    // The cases of Phileas for Java's test (philterd/phileas#509), then every other abbreviation. See #188.
    [Theory]
    [InlineData("Sep 5, 2020", @"^\p{L}+ \d{2}, \d{4}$")]
    [InlineData("Sep. 5, 2020", @"^\p{L}+ \d{2}, \d{4}$")]
    [InlineData("Sept. 5, 2020", @"^\p{L}+ \d{2}, \d{4}$")]
    [InlineData("Jan. 15, 2019", @"^\p{L}+ \d{2}, \d{4}$")]
    [InlineData("Dec. 3rd, 2021", @"^\p{L}+ \d{2}, \d{4}$")]
    [InlineData("5 Sep. 2020", @"^\p{L}+ \d{2}, \d{4}$")]
    [InlineData("April 1, 2019", @"^\p{L}+ \d{2}, \d{4}$")]
    [InlineData("Feb. 5, 2020", @"^\p{L}+ \d{2}, \d{4}$")]
    [InlineData("Mar. 5, 2020", @"^\p{L}+ \d{2}, \d{4}$")]
    [InlineData("Apr. 5, 2020", @"^\p{L}+ \d{2}, \d{4}$")]
    [InlineData("Jun. 5, 2020", @"^\p{L}+ \d{2}, \d{4}$")]
    [InlineData("Jul. 5, 2020", @"^\p{L}+ \d{2}, \d{4}$")]
    [InlineData("Aug. 5, 2020", @"^\p{L}+ \d{2}, \d{4}$")]
    [InlineData("Oct. 5, 2020", @"^\p{L}+ \d{2}, \d{4}$")]
    [InlineData("Nov. 5, 2020", @"^\p{L}+ \d{2}, \d{4}$")]
    [InlineData("11-18-2018", @"^\d{2}-\d{2}-\d{4}$")]
    [InlineData("2018-11-18", @"^\d{4}-\d{2}-\d{2}$")]
    public void RealisticReplacementKeepsTheFormatOfTheDate(string date, string format)
    {
        var service = new DateAnonymizationService(new InMemoryContextService(), new Random(), AnonymizationMethod.Realistic);
        Assert.Matches(format, service.Anonymize(date));
    }
}
