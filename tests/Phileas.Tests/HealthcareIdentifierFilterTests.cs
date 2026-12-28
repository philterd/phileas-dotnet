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

using Phileas.Data;
using Phileas.Filters.Rules.Regex.RegexFilters;
using Phileas.Model;
using Phileas.Policy;
using Phileas.Services;
using Xunit;

namespace Phileas.Tests;

// #218: NPIs, DEA numbers, and MBIs, as in Phileas for Java (philterd/phileas#456). Every number is invented.
public class HealthcareIdentifierFilterTests
{
    private static TextFilterResult Filter(string identifiers, string text) => new FilterService().Filter(
        PolicySerializer.DeserializeFromJson("{\"hmac\":{\"key\":\"test-key\"},\"identifiers\":{" + identifiers + "}}"),
        "context", 0, text);

    private static string Only(string filter, string settings = "") => "\"" + filter + "\":{" + settings + "}";

    private static string Strategy(string filter, string strategy) =>
        Only(filter, "\"" + filter + "FilterStrategies\":[{\"strategy\":\"" + strategy + "\"}]");

    private static string Types(TextFilterResult result) =>
        string.Join("|", result.Spans.Select(span => span.FilterType.GetFilterTypeName() + " " + span.Text));

    [Theory]
    [InlineData("npi", "the npi is 1234567893.", "npi 1234567893")]
    [InlineData("npi", "2234567891 on file", "npi 2234567891")]
    [InlineData("deaNumber", "the dea number is AB1234563.", "dea-number AB1234563")]
    [InlineData("deaNumber", "registration A91234563 on file", "dea-number A91234563")]
    [InlineData("mbi", "the mbi is 1EG4TE5MK73.", "mbi 1EG4TE5MK73")]
    [InlineData("mbi", "the mbi is 1EG4-TE5-MK73.", "mbi 1EG4-TE5-MK73")]
    public void AValidValueIsFound(string filter, string text, string expected) =>
        Assert.Equal(expected, Types(Filter(Only(filter), text)));

    [Theory]
    [InlineData("npi", "1234567897")]
    [InlineData("npi", "3234567899")]
    [InlineData("npi", "1234567890")]
    [InlineData("npi", "123456789")]
    [InlineData("npi", "12345678931")]
    [InlineData("npi", "91234567893")]
    [InlineData("npi", "A1234567893")]
    [InlineData("npi", "1234567893B")]
    [InlineData("npi", "1234567893_")]
    [InlineData("npi", "123-456-7893")]
    [InlineData("deaNumber", "AB1234560")]
    [InlineData("deaNumber", "ab1234563")]
    [InlineData("deaNumber", "A11234563")]
    [InlineData("deaNumber", "9B1234563")]
    [InlineData("deaNumber", "AB123456")]
    [InlineData("deaNumber", "XAB1234563")]
    [InlineData("deaNumber", "AB12345637")]
    [InlineData("deaNumber", "AB-1234563")]
    [InlineData("mbi", "0EG4TE5MK73")]
    [InlineData("mbi", "12G4TE5MK73")]
    [InlineData("mbi", "14G4TE5MK73")]
    [InlineData("mbi", "1EG4-TS5-MK73")]
    [InlineData("mbi", "1SG4TE5MK73")]
    [InlineData("mbi", "1EG4TE5MK7Z")]
    [InlineData("mbi", "1EG4-TE5MK73")]
    [InlineData("mbi", "1EG4TE5-MK73")]
    [InlineData("mbi", "1eg4te5mk73")]
    [InlineData("mbi", "1EG4TE5MK734")]
    [InlineData("mbi", "X1EG4TE5MK73")]
    [InlineData("mbi", "1EG4-TE5-MK73-2")]
    public void ALookAlikeIsNotFound(string filter, string value) =>
        Assert.Empty(Filter(Only(filter), $"the number is {value} today").Spans);

    // Exactly one last digit is right for each number.
    [Theory]
    [InlineData("npi", "219283746")]
    [InlineData("npi", "100000000")]
    [InlineData("deaNumber", "XR918273")]
    [InlineData("deaNumber", "F9000000")]
    public void OnlyOneCheckDigitIsValid(string filter, string start) =>
        Assert.Single(Enumerable.Range(0, 10), digit => Filter(Only(filter), $"id {start}{digit}").Spans.Count == 1);

    [Theory]
    [InlineData("npi", "provider 1234567893")]
    [InlineData("deaNumber", "DEA: AB1234563")]
    [InlineData("mbi", "Medicare 1EG4TE5MK73")]
    public void AContextualTermRaisesTheConfidence(string filter, string text)
    {
        Assert.Equal(0.95, Assert.Single(Filter(Only(filter), text).Spans).Confidence, 3);
        Assert.Equal(0.90, Assert.Single(Filter(Only(filter), "see " + text.Split(' ')[1]).Spans).Confidence, 3);
    }

    [Theory]
    [InlineData("npi", "1234567893")]
    [InlineData("deaNumber", "AB1234563")]
    [InlineData("mbi", "1EG4TE5MK73")]
    public void TheSharedSettingsApply(string filter, string value)
    {
        Assert.Empty(Filter(Only(filter, "\"enabled\":false"), value).Spans);
        Assert.Empty(Filter(Only(filter, "\"ignored\":[\"" + value + "\"]"), value).Spans);
        Assert.Equal(7, Assert.Single(Filter(Only(filter, "\"priority\":7"), value).Spans).Priority);
    }

    // A value found by a cue word gives way to an NPI or MBI that covers it, whatever the priority.
    [Theory]
    [InlineData("healthPlanMemberId", "Member ID 1234567893", "npi 1234567893")]
    [InlineData("healthPlanMemberId", "Member ID 1EG4TE5MK73", "mbi 1EG4TE5MK73")]
    [InlineData("medicalRecordNumber", "MRN 1234567893", "npi 1234567893")]
    [InlineData("medicalRecordNumber", "MRN 1EG4TE5MK73", "mbi 1EG4TE5MK73")]
    [InlineData("deviceIdentifier", "S/N 1234567893", "npi 1234567893")]
    [InlineData("deviceIdentifier", "S/N 1EG4TE5MK73", "mbi 1EG4TE5MK73")]
    public void ACueWordValueGivesWay(string filter, string text, string expected) => Assert.Equal(expected,
        Types(Filter(Only(filter, "\"priority\":10") + "," + Only("npi") + "," + Only("mbi"), text)));

    // Java's list does not have the DEA number, so the priority decides.
    [Fact]
    public void ACueWordValueDoesNotGiveWayToADeaNumber() => Assert.Equal("medical-record-number AB1234563",
        Types(Filter(Only("medicalRecordNumber", "\"priority\":10") + "," + Only("deaNumber"), "MRN AB1234563")));

    [Theory]
    [InlineData("npi", "1234567893")]
    [InlineData("deaNumber", "AB1234563")]
    [InlineData("mbi", "1EG4TE5MK73")]
    [InlineData("mbi", "1EG4-TE5-MK73")]
    public void ARandomReplacementPassesTheFiltersOwnCheck(string filter, string value)
    {
        for (var i = 0; i < 50; i++)
        {
            var replaced = Filter(Strategy(filter, "RANDOM_REPLACE"), "id " + value).FilteredText[3..];

            Assert.NotEqual(value, replaced);
            Assert.Equal(replaced, Assert.Single(Filter(Only(filter), "id " + replaced).Spans).Text);
            Assert.Equal(value.Contains('-'), replaced.Contains('-'));
        }
    }

    [Theory]
    [InlineData("mbi", "1EG4TE5MK73", "1EG4-TE5-MK73")]
    public void AKeyedHashIgnoresTheGrouping(string filter, string first, string second) =>
        Assert.Equal(Filter(Strategy(filter, "HMAC_SHA256_REPLACE"), first).FilteredText,
            Filter(Strategy(filter, "HMAC_SHA256_REPLACE"), second).FilteredText);

    [Fact]
    public void TheGeneratorsReportTheirPoolSize()
    {
        var data = new DefaultDataGenerator(new Random(1));

        Assert.Equal(200_000_000L, data.Npi().PoolSize());
        Assert.Equal(676_000_000L, data.DeaNumber().PoolSize());
        Assert.Equal(9L * 20 * 30 * 10 * 20 * 30 * 10 * 20 * 20 * 10 * 10, data.Mbi().PoolSize());
    }

    [Fact]
    public void ACheckDigitIsComputed()
    {
        Assert.Equal(3, NpiFilter.CheckDigit("123456789"));
        Assert.Equal(3, DeaNumberFilter.CheckDigit("123456"));
    }

    [Fact]
    public void APolicyCompiledFromPhiSqlWorks()
    {
        var policy = Phileas.Policy.Policy.FromPhiSQL(
            "POLICY p; REDACT NPI WITH LAST_4; REDACT DEA_NUMBER WITH MASK; REDACT MBI WITH REDACT;");

        Assert.Equal("NPI 7893, DEA *********, MBI {{{REDACTED-mbi}}}",
            new FilterService().Filter(policy, "context", 0, "NPI 1234567893, DEA AB1234563, MBI 1EG4-TE5-MK73").FilteredText);
    }
}
