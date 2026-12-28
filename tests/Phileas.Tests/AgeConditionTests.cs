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
using Phileas.Services;
using Xunit;

namespace Phileas.Tests;

// #212: an unquoted number compared with token is the age in years, never text. The cases are those of Phileas for
// Java's AgeTokenConditionTest, except where Java detects a different span: it includes an age over 125 before
// "months" or "days", and leaves the unit out of "aged 95 years".
public class AgeConditionTests
{
    private const string SafeHarbor = "{\"condition\":\"token > 89\",\"strategy\":\"STATIC_REPLACE\",\"staticReplacement\":\"90 or older\"}";

    private static string Filter(string strategies, string text) => new FilterService().Filter(
        PolicySerializer.DeserializeFromJson("{\"identifiers\":{\"age\":{\"ageFilterStrategies\":[" + strategies + "]}}}"),
        "ctx", 0, text).FilteredText;

    private static string Replace(string condition, string replacement) =>
        $"{{\"condition\":\"{condition}\",\"strategy\":\"STATIC_REPLACE\",\"staticReplacement\":\"{replacement}\"}}";

    private static string Rejection(string filter, string condition) => Assert.Single(
        Assert.Throws<PolicyValidationException>(() => PolicySerializer.DeserializeFromJson(
            $"{{\"identifiers\":{{\"{filter}\":{{\"{filter}FilterStrategies\":[{{\"strategy\":\"REDACT\",\"condition\":\"{condition}\"}}]}}}}}}")).Errors);

    // The table in the issue.
    [Theory]
    [InlineData("93 years old", true)]
    [InlineData("100 years old", true)]
    [InlineData("72 years old", false)]
    [InlineData("Age: 9", false)]
    public void ANumberIsNotComparedAsText(string token, bool expected) =>
        Assert.Equal(expected, ConditionEvaluator.Evaluate("token > 89", "ctx", token, 0.9, null));

    [Theory]
    [InlineData("She is 93 years old.", "She is 90 or older.")]
    [InlineData("She is 72 years old.", "She is 72 years old.")]
    [InlineData("a 93-year-old woman", "a 90 or older woman")]
    [InlineData("Patient is 93yo.", "Patient is 90 or older.")]
    [InlineData("Patient is 93 y/o.", "Patient is 90 or older.")]
    [InlineData("Age: 95", "90 or older")]
    [InlineData("He died aged 93.", "He died 90 or older.")]
    [InlineData("She died at the age of 91.", "She died at the 90 or older.")]
    [InlineData("Age: 89", "Age: 89")]
    [InlineData("Age: 90", "90 or older")]
    [InlineData("Age: 89.5", "90 or older")]
    [InlineData("She is ninety-three years old.", "She is 90 or older.")]
    [InlineData("She is eighty-nine years old.", "She is eighty-nine years old.")]
    [InlineData("He is one hundred and two years old.", "He is 90 or older.")]
    [InlineData("The infant, aged 18 months, was seen.", "The infant, aged 18 months, was seen.")]
    [InlineData("The infant is age 100 days today.", "The infant is age 100 days today.")]
    [InlineData("The sisters, aged 39 and 95, left.", "The sisters, 90 or older, left.")]
    [InlineData("Patients ages 95, 41 enrolled.", "Patients 90 or older enrolled.")]
    [InlineData("Eligible age 18-95.", "Eligible 90 or older.")]
    [InlineData("between the ages of 95 and 41", "between the 90 or older")]
    [InlineData("The sisters, aged 39 and 41, left.", "The sisters, aged 39 and 41, left.")]
    [InlineData("aged 30 to 40 months", "aged 30 to 40 months")]
    [InlineData("Infants aged 6 to 130 months were seen.", "Infants aged 6 to 130 months were seen.")]
    [InlineData("She is 100 years old.", "She is 90 or older.")]
    [InlineData("The infant, aged 95\nmonths, was seen.", "The infant, aged 95\nmonths, was seen.")]
    public void AgesOver89AreReplacedAndYoungerAgesAreKept(string text, string expected) =>
        Assert.Equal(expected, Filter(SafeHarbor, text));

    [Theory]
    [InlineData("token < 1", "[INFANT]", "Was age 6 years, now age 6 months.", "Was age [AGE], now [INFANT] months.")]
    [InlineData("token < 2", "[INFANT]", "aged 18 years, aged 18 months", "aged [AGE], [INFANT] months")]
    [InlineData("token > 89", "90 or older", "aged 95 years and aged 95 days", "aged 90 or older and [AGE] days")]
    public void EachKeywordAgeReadsTheUnitAfterItself(string condition, string replacement, string text, string expected) =>
        Assert.Equal(expected,
            Filter(Replace(condition, replacement) + ",{\"strategy\":\"STATIC_REPLACE\",\"staticReplacement\":\"[AGE]\"}", text));

    [Theory]
    [InlineData("token < 18", "aged 15 and 40", "[AGE]")]
    [InlineData("token < 18", "aged 20 and 40", "aged 20 and 40")]
    [InlineData("token >= 40", "aged 15 and 40", "[AGE]")]
    [InlineData("token <= 15", "aged 15 and 40", "[AGE]")]
    [InlineData("token == 40", "ages 15, 40", "[AGE]")]
    [InlineData("token != 15", "ages 15, 40", "[AGE]")]
    [InlineData("token != 15", "ages 15, 15", "ages 15, 15")]
    [InlineData("token < 1", "aged 6 to 18 months", "[AGE] months")]
    [InlineData("token < 1", "aged 13 to 18 months", "aged 13 to 18 months")]
    public void ARunSatisfiesAComparisonWhenAnyOfItsAgesDoes(string condition, string text, string expected) =>
        Assert.Equal(expected, Filter(Replace(condition, "[AGE]"), text));

    [Theory]
    [InlineData(">", true, false, false)]
    [InlineData(">=", true, true, false)]
    [InlineData("<", false, false, true)]
    [InlineData("<=", false, true, true)]
    [InlineData("==", false, true, false)]
    [InlineData("!=", true, false, true)]
    public void EveryOperatorComparesTheAge(string op, bool with89, bool with90, bool with91)
    {
        bool With(int number) => ConditionEvaluator.Evaluate($"token {op} {number}", "ctx", "90 years old", 0.9, null);

        Assert.Equal((with89, with90, with91), (With(89), With(90), With(91)));
        // An age that cannot be read satisfies none of them.
        Assert.False(ConditionEvaluator.Evaluate($"token {op} 89", "ctx", "age .", 0.9, null));
    }

    [Theory]
    [InlineData("token == \"93 years old\"", true)]
    [InlineData("token == \"93\"", false)]
    [InlineData("token startswith \"9\"", true)]
    [InlineData("token > 89 and context == \"ctx\"", true)]
    [InlineData("token > 89 and context == \"other\"", false)]
    [InlineData("token > 89 and token < 93", false)]
    public void QuotedValuesAreTextAndClausesCombine(string condition, bool expected) =>
        Assert.Equal(expected, ConditionEvaluator.Evaluate(condition, "ctx", "93 years old", 0.9, null));

    [Theory]
    [InlineData("47 years old", "she is 47 years old today", 47)]
    [InlineData("3.5 years old", "the child is 3.5 years old", 3.5)]
    [InlineData("47yo", "a 47yo male", 47)]
    [InlineData("61 y/o", "a 61 y/o female", 61)]
    [InlineData("22-year-old", "a 22-year-old student", 22)]
    [InlineData("69 years", "he was 69 years", 69)]
    [InlineData("Age: 47", "Age 47 Sex F", 47)]
    [InlineData("Age:47", "Age47 Sex F", 47)]
    [InlineData("aged 39", "sisters aged 39 and 41", 39)]
    [InlineData("age of 39", "at the age of 39 she", 39)]
    [InlineData("Age: 47", "Age 47 years", 47)]
    [InlineData("thirty-five years old", "he is thirty-five years old", 35)]
    [InlineData("thirty-five-year-old", "a thirty-five-year-old man", 35)]
    [InlineData("aged forty-two", "she died aged forty-two", 42)]
    [InlineData("Age: thirty-five", "Age thirty-five Sex M", 35)]
    [InlineData("one hundred years old", "she is one hundred years old", 100)]
    [InlineData("a hundred years old", "she is a hundred years old", 100)]
    [InlineData("one hundred and two years old", "he is one hundred and two years old", 102)]
    [InlineData("five yo", "a five yo boy", 5)]
    [InlineData("zero years old", "it is zero years old", 0)]
    [InlineData("aged 18", "the infant aged 18 months was", 1.5)]
    [InlineData("aged 18", "the infant aged 18 mos was", 1.5)]
    [InlineData("Age: 6", "Age 6 mo Sex F", 0.5)]
    [InlineData("age 2", "a baby age 2 weeks today", 0.0383561643835616)]
    [InlineData("aged 3", "aged 3 wks", 0.0575342465753425)]
    [InlineData("age 730", "age 730 days", 2)]
    [InlineData("aged eighteen", "aged eighteen months", 1.5)]
    [InlineData("aged 18", "aged 18 years", 18)]
    [InlineData("aged 18", "aged 18", 18)]
    [InlineData("18 years", "18 years months", 18)]
    [InlineData("aged 1095", "aged 1095 months", 91.25)]
    [InlineData("aged 1100", "aged 1100 days", 3.0136986301369864)]
    public void TheAgeIsReadInYears(string token, string window, double expected) =>
        Assert.Equal(expected, AgeInYears.Every(token, window.Split(' '))[0], 1e-9);

    [Fact]
    public void EveryAgeInARunIsRead()
    {
        Assert.Equal([39.0, 41.0, 44.0], AgeInYears.Every("ages of 39, 41, and 44", null));
        Assert.Equal([1.5, 2.0], AgeInYears.Every("aged 18 to 24", ["aged", "18", "to", "24", "months"]));
        Assert.Empty(AgeInYears.Every("age .", null));
    }

    [Theory]
    [InlineData("ssn", "token > 89")]
    [InlineData("zipCode", "token == 90210")]
    [InlineData("date", "confidence > 0.5 and token != 5")]
    public void ANumberIsRefusedOnOtherFilters(string filter, string condition) => Assert.Equal(
        $"/identifiers/{filter}/{filter}FilterStrategies/0: the condition compares 'token' with a number, which applies only "
        + "to the age filter; to compare the token's text, write the value in double quotes", Rejection(filter, condition));

    [Theory]
    [InlineData("startswith")]
    [InlineData("is")]
    [InlineData("is not")]
    public void ANumberTakesOnlyComparisonOperators(string op) =>
        Assert.Contains($"uses '{op}' on 'token' with a number", Rejection("age", $"token {op} 9"));

    [Fact]
    public void ANumberIsRefusedInAPolicyBuiltInCode()
    {
        var policy = new Policy.Policy { Identifiers = new Identifiers { Ssn = new Policy.Filters.Ssn
            { Strategies = [new Policy.Filters.Strategies.SsnFilterStrategy { Condition = "token > 89" }] } } };

        Assert.Throws<PolicyValidationException>(() => new FilterService().Filter(policy, "ctx", 0, "SSN 078-05-1120"));
    }
}
