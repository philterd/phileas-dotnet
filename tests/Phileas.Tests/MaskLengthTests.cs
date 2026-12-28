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
using System.Text.Json;
using Phileas.Policy;
using Phileas.Services;
using Xunit;

namespace Phileas.Tests;

// #350: the policy schema allows maskLength as a string or an integer. Every value is invented.
public class MaskLengthTests
{
    private static Phileas.Policy.Policy Load(string filter, string maskLength, bool validate = true) =>
        PolicySerializer.DeserializeFromJson("{\"identifiers\":{\"" + filter + "\":{\"" + filter
            + "FilterStrategies\":[{\"strategy\":\"MASK\",\"maskCharacter\":\"#\",\"maskLength\":" + maskLength
            + "}]}}}", validate);

    private static string Filter(Phileas.Policy.Policy policy, string input) =>
        new FilterService().Filter(policy, "ctx", 0, input).FilteredText;

    [Theory]
    [InlineData("ssn", "078-05-1120", "4", "####")]
    [InlineData("zipCode", "90210", "4", "####")]
    [InlineData("date", "05/12/2024", "4", "####")]
    [InlineData("ssn", "078-05-1120", "4.0", "####")]
    [InlineData("ssn", "078-05-1120", "15", "###############")] // longer than the value
    [InlineData("zipCode", "90210", "15", "###############")]
    [InlineData("date", "05/12/2024", "15", "###############")]
    [InlineData("ssn", "078-05-1120", "0", "#####")] // below 1 is 5, as in Phileas for Java
    [InlineData("ssn", "078-05-1120", "-1", "#####")]
    [InlineData("ssn", "078-05-1120", "\"same\"", "###########")]
    [InlineData("ssn", "078-05-1120", "\"SAME\"", "###########")]
    public void ALengthMasks(string filter, string value, string maskLength, string expected)
    {
        Assert.Equal(expected, Filter(Load(filter, maskLength), value));

        if (!maskLength.Contains('"') && !maskLength.Contains('.'))
            Assert.Equal(expected, Filter(Load(filter, "\"" + maskLength + "\""), value));
    }

    // Arabic writes a negative number with a mark before the minus sign.
    [Fact]
    public void TheCultureDoesNotChangeTheLength()
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("ar-SA");
            Assert.Equal("#####", Filter(Load("ssn", "-1"), "078-05-1120"));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Theory]
    [InlineData("ssn")]
    [InlineData("zipCode")]
    [InlineData("date")]
    public void ANumberIsStillValidOnceSerialized(string filter)
    {
        var json = PolicySerializer.SerializeToJson(Load(filter, "4"));

        Assert.Empty(PolicySchema.GetValidationErrors(json));
        Assert.Contains("\"maskLength\":\"4\"", json.Replace(" ", ""));
    }

    [Theory]
    [InlineData("4.5")]
    [InlineData("true")]
    public void AnotherTypeIsRefused(string maskLength)
    {
        Assert.Throws<PolicyValidationException>(() => Load("ssn", maskLength));
        Assert.ThrowsAny<Exception>(() => Load("ssn", maskLength, validate: false));
    }

    [Fact]
    public void APolicyCompiledFromPhiSqlMasks() => Assert.Equal("SSN ####", Filter(
        Phileas.Policy.Policy.FromPhiSQL("REDACT SSN WITH MASK(mask_char='#', mask_length=4);"), "SSN 078-05-1120"));
}
