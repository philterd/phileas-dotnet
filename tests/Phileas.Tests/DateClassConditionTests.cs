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

using Phileas.Filters.Conditions;
using Phileas.Policy;
using Phileas.Policy.Filters;
using Phileas.Services;
using Xunit;

namespace Phileas.Tests;

/// <summary>
///     <c>token is "birthdate"</c>, <c>"deathdate"</c> and <c>"birthdate or deathdate"</c>, decided from the words
///     around a date as Phileas for Java does. See philterd/phileas-dotnet#137.
/// </summary>
public class DateClassConditionTests
{
    private static string DatePolicy(string condition, int windowSize = 0) =>
        "{\"identifiers\": {\"date\": {\"windowSize\": " + windowSize + ", \"dateFilterStrategies\": [" +
        "{\"strategy\": \"TRUNCATE_TO_YEAR\", \"condition\": " + System.Text.Json.JsonSerializer.Serialize(condition) +
        "}, {\"strategy\": \"STATIC_REPLACE\", \"staticReplacement\": \"OTHER\"}]}}}";

    private static string Filter(string condition, string text, int windowSize = 0) =>
        new FilterService().Filter(PolicySerializer.DeserializeFromJson(DatePolicy(condition, windowSize)), "ctx", 0, text)
            .FilteredText;

    // DateFilterStrategyTest.evaluateCondition1 to 7 in Phileas for Java.
    [Theory]
    [InlineData("token is \"birthdate\"", "dob 10-05-2005", true)]
    [InlineData("token is \"birthdate\"", "document filed 10-05-2005 on", false)]
    [InlineData("token is \"deathdate\"", "died on 10-05-2005", true)]
    [InlineData("token is not \"deathdate\"", "died on 10-05-2005", false)]
    [InlineData("token is not \"birthdate\"", "born on 10-05-2005", false)]
    [InlineData("token is not \"birthdate or deathdate\"", "born on 10-05-2005", false)]
    [InlineData("token is not \"birthdate or deathdate\"", "died on 10-05-2005", false)]
    [InlineData("token is \"birthdate or deathdate\"", "died on 10-05-2005", true)]
    [InlineData("token is \"birthdate or deathdate\"", "filed on 10-05-2005", false)]
    [InlineData("TOKEN IS \"BirthDate\"", "born on 10-05-2005", true)]
    public void TheJavaPortsCasesGiveTheSameResult(string condition, string window, bool expected)
    {
        Assert.Equal(expected,
            ConditionEvaluator.Evaluate(condition, "ctx", "10-05-2005", 1.0, null, window.Split(' ')));
    }

    [Theory]
    [InlineData("Born on 04/12/1961 in Dover.", "Born on 1961 in Dover.")]
    [InlineData("DOB: 04/12/1961", "DOB: 1961")]
    [InlineData("04/12/1961 is the date of birth.", "1961 is the date of birth.")] // after the date
    [InlineData("The hearing is on 04/12/2021.", "The hearing is on OTHER.")]
    [InlineData("Died on 04/12/2021.", "Died on OTHER.")]
    [InlineData("Saved the Adobe file on 03/02/2020.", "Saved the Adobe file on 2020.")] // "dob", as in Java
    public void ABirthDateTakesItsStrategyAndOtherDatesFallThrough(string text, string expected)
    {
        Assert.Equal(expected, Filter("token is \"birthdate\"", text));
    }

    [Theory]
    [InlineData("She passed\naway 04/12/2021")]
    [InlineData("She passed\taway 04/12/2021")]
    [InlineData("She passed\r\naway 04/12/2021")]
    public void ACuePhraseSplitByAnyWhitespaceIsFound(string text)
    {
        Assert.EndsWith("2021", Filter("token is \"deathdate\"", text));
    }

    [Fact]
    public void ACueCountsOnlyWithinTheWindow()
    {
        Assert.Equal("born one two 2005", Filter("token is \"birthdate\"", "born one two 10-05-2005", 3));
        Assert.Equal("born one two three OTHER", Filter("token is \"birthdate\"", "born one two three 10-05-2005", 3));
        // The default is five words on each side.
        Assert.Equal("born a b c d 2005", Filter("token is \"birthdate\"", "born a b c d 10-05-2005"));
        Assert.Equal("born a b c d e OTHER", Filter("token is \"birthdate\"", "born a b c d e 10-05-2005"));
    }

    [Fact]
    public void ADateNearBothCuesIsInBothClasses()
    {
        const string text = "Born 04/12/1961 died in surgery.";
        Assert.Equal("Born 1961 died in surgery.", Filter("token is \"birthdate\"", text));
        Assert.Equal("Born 1961 died in surgery.", Filter("token is \"deathdate\"", text));
    }

    [Fact]
    public void AClassCanBeCombinedWithAnotherComparison()
    {
        Assert.Equal("Born 1961", Filter("token is \"birthdate\" and context == \"ctx\"", "Born 04/12/1961"));
        Assert.Equal("Born OTHER", Filter("token is \"birthdate\" and context == \"x\"", "Born 04/12/1961"));
    }

    [Theory]
    [InlineData("token is \"birthdate\"", "use '=='")]
    [InlineData("token is not \"deathdate\"", "use '!='")]
    public void ADateClassOnAnotherFilterIsRejectedAtLoad(string condition, string alternative)
    {
        var json = "{\"identifiers\": {\"ssn\": {\"ssnFilterStrategies\": [{\"strategy\": \"REDACT\", \"condition\": "
                   + System.Text.Json.JsonSerializer.Serialize(condition) + "}]}}}";
        var error = Assert.Single(
            Assert.Throws<PolicyValidationException>(() => PolicySerializer.DeserializeFromJson(json)).Errors);
        Assert.StartsWith("/identifiers/ssn/ssnFilterStrategies/0:", error);
        Assert.Contains("applies only to the date filter", error);
        Assert.Contains(alternative, error);
    }

    // Phileas for Java refuses these too.
    [Theory]
    [InlineData("token is birthdate", "without quotes")]
    [InlineData("token is birthdate or deathdate", "without quotes")]
    [InlineData("token is \" birthdate \"", "write \"birthdate\"")]
    [InlineData("token is \"birthdate  or  deathdate\"", "write \"birthdate or deathdate\"")]
    [InlineData("token is \"BIRTHDATE_OR_DEATHDATE\"", "write \"birthdate or deathdate\"")]
    public void AClassWrittenAnotherWayIsRejectedAtLoad(string condition, string reason)
    {
        var e = Assert.Throws<PolicyValidationException>(
            () => PolicySerializer.DeserializeFromJson(DatePolicy(condition)));
        Assert.Contains(reason, Assert.Single(e.Errors));
    }

    [Fact]
    public void AClassWithoutTheSurroundingWordsIsAnErrorRatherThanFalse()
    {
        Assert.Throws<InvalidConditionException>(() =>
            ConditionEvaluator.Evaluate("token is \"birthdate\"", "ctx", "10-05-2005", 1.0, null));
    }
}
