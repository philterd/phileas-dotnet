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
using Phileas.Policy;
using Phileas.Services;
using Xunit;

namespace Phileas.Tests;

// #217: medical record numbers, as in Phileas for Java (philterd/phileas#508). What they share with member IDs and serial
// numbers is tested in CueWordFilterTests.
public class MedicalRecordNumberFilterTests
{
    private const string Default = "\"medicalRecordNumber\":{}";

    private static TextFilterResult Filter(string identifiers, string text) => new FilterService().Filter(
        PolicySerializer.DeserializeFromJson("{\"hmac\":{\"key\":\"test-key\"},\"identifiers\":{" + identifiers + "}}"),
        "context", 0, text);

    private static string Strategy(string strategy) =>
        "\"medicalRecordNumber\":{\"medicalRecordNumberFilterStrategies\":[{\"strategy\":\"" + strategy + "\"}]}";

    [Theory]
    [InlineData("MRN 00482913", "00482913")]
    [InlineData("mrn: 00482913", "00482913")]
    [InlineData("MRN on file: 00482913.", "00482913")]
    [InlineData("MR# 7731-0042", "7731-0042")]
    [InlineData("MR#7731-0042", "7731-0042")]
    [InlineData("MR #: A1234567", "A1234567")]
    [InlineData("MRN: A12345678901", "A12345678901")]
    [InlineData("Med Rec # 00482913", "00482913")]
    [InlineData("Med Rec#00482913", "00482913")]
    [InlineData("Medical Record #: 00482913", "00482913")]
    [InlineData("Medical Record No: 00482913", "00482913")]
    [InlineData("Medical Record No. 00482913", "00482913")]
    [InlineData("Medical record number 00482913", "00482913")]
    [InlineData("(Chart #: CH-104422)", "CH-104422")]
    [InlineData("Chart Number: 104422", "104422")]
    [InlineData("MRN 00482913, 00482914", "00482913,00482914")]
    [InlineData("MRN MR4471902 and AB-1234", "MR4471902")]
    public void ANumberIsFoundAfterACueWord(string text, string expected)
    {
        var spans = Filter(Default, text).Spans;

        Assert.Equal(expected, string.Join(",", spans.Select(span => span.Text)));
        Assert.All(spans, span => Assert.Equal("medical-record-number", span.FilterType.GetFilterTypeName()));
    }

    [Theory]
    [InlineData("Account 00482913")]
    [InlineData("Patient ID: 00482913")]
    [InlineData("00482913 is the MRN")]
    [InlineData("MRN was written on the intake form as 00482913")]
    [InlineData("MRN: ABCDEFGH")]
    [InlineData("MRN: A1234")]
    [InlineData("MRN: A123456789012")]
    [InlineData("MRNS 00482913")]
    [InlineData("Chartered 00482913")]
    public void AValueWithNoCueWordBeforeItIsNotFound(string text) => Assert.Empty(Filter(Default, text).Spans);

    // The filter has the highest priority, so only the overlap rule can give a value another type.
    [Theory]
    [InlineData("MRN: 481-72-0596", "ssn 481-72-0596")]
    [InlineData("MRN: 555-555-0123", "phone-number 555-555-0123")]
    [InlineData("MRN: 2026-06-09", "date 2026-06-09")]
    [InlineData("MRN XJ4417203", "medical-record-number XJ4417203")]
    [InlineData("Member ID ABC12345 MRN: 00482913", "health-plan-member-id ABC12345|medical-record-number 00482913")]
    [InlineData("MRN: 00482913 Member ID ABC12345", "medical-record-number 00482913|health-plan-member-id ABC12345")]
    [InlineData("MRN 00482913 S/N: SN-998877", "medical-record-number 00482913|device-identifier SN-998877")]
    public void TheOverlapRuleIsTheMemberIdFilters(string text, string expected)
    {
        var spans = Filter("\"medicalRecordNumber\":{\"priority\":10},\"healthPlanMemberId\":{},\"deviceIdentifier\":{},"
                           + "\"ssn\":{},\"phoneNumber\":{},\"date\":{}", text).Spans;

        Assert.Equal(expected, string.Join("|", spans.Select(span => span.FilterType.GetFilterTypeName() + " " + span.Text)));
    }

    // The example in docs/supported-identifiers.md.
    [Theory]
    [InlineData("Patient ID: 00482913", "00482913")]
    [InlineData("MRN MR-104422", "MR-104422")]
    [InlineData("MRN A1234567", "")]
    public void PatternsAndCueWordsAreReadFromThePolicy(string text, string expected)
    {
        const string filter = "\"medicalRecordNumber\":{\"patterns\":[\"\\\\b[0-9]{8}\\\\b\",\"\\\\bMR-[0-9]{6}\\\\b\"],\"cueWords\":[\"patient ID\"]}";
        Assert.Equal(expected, string.Join(",", Filter(filter, text).Spans.Select(span => span.Text)));
    }

    [Theory]
    [InlineData("Patient ID: 00482913", 1)]
    [InlineData("MRN: 00482913", 0)]
    public void TheDefaultCueWordsCanBeTurnedOff(string text, int found) =>
        Assert.Equal(found, Filter("\"medicalRecordNumber\":{\"cueWords\":[\"patient ID\"],\"defaultCueWords\":false}", text).Spans.Count);

    [Theory]
    [InlineData("MRN was written on the intake form as 00482913", 8, 1)]
    [InlineData("MRN on file 00482913", 2, 0)]
    public void WindowSizeIsHowFarTheCueWordCanBe(string text, int windowSize, int found) =>
        Assert.Equal(found, Filter("\"medicalRecordNumber\":{\"windowSize\":" + windowSize + "}", text).Spans.Count);

    [Theory]
    [InlineData("\"defaultCueWords\":false", "/defaultCueWords: ")]
    [InlineData("\"patterns\":[\"[A-Z\"]", "/patterns/0: ")]
    public void SettingsThatCannotWorkAreRefusedWhenThePolicyLoads(string settings, string location)
    {
        var e = Assert.Throws<PolicyValidationException>(() => PolicySerializer.DeserializeFromJson(
            "{\"identifiers\":{\"medicalRecordNumber\":{" + settings + "}}}", validate: false));

        Assert.StartsWith("/identifiers/medicalRecordNumber" + location, Assert.Single(e.Errors));
    }

    [Theory]
    [InlineData("REDACT", "MRN: {{{REDACTED-medical-record-number}}}.")]
    [InlineData("LAST_4", "MRN: 2913.")]
    [InlineData("MASK", "MRN: ********.")]
    public void StrategiesApply(string strategy, string expected) =>
        Assert.Equal(expected, Filter(Strategy(strategy), "MRN: 00482913.").FilteredText);

    [Fact]
    public void RandomReplaceReplacesTheValue() =>
        Assert.DoesNotContain("00482913", Filter(Strategy("RANDOM_REPLACE"), "MRN: 00482913.").FilteredText);

    [Fact]
    public void AKeyedHashIgnoresCaseSpacesAndHyphens()
    {
        string Hash(string text) => Assert.Single(Filter(Strategy("HMAC_SHA256_REPLACE"), text).Spans).Replacement;
        Assert.Equal(Hash("MRN ab-104422"), Hash("MRN AB104422"));
    }

    [Theory]
    [InlineData("MRN: 00482913", "MRN: 2913")]
    [InlineData("Patient ID: 00482913", "Patient ID: 2913")]
    public void APolicyCompiledFromPhiSqlWorks(string text, string expected)
    {
        var json = new Philterd.PhiSql.Compiler().Compile(
            "POLICY notes; REDACT MEDICAL_RECORD_NUMBER WITH LAST_4 OPTIONS (cueWords = ['patient ID']);").ToJsonString();

        Assert.Equal(expected, new FilterService().Filter(PolicySerializer.DeserializeFromJson(json), "context", 0, text).FilteredText);
    }

    // Serialized and loaded again, a policy still passes schema validation and keeps its settings.
    [Fact]
    public void APolicyBuiltInCodeRoundTrips()
    {
        var policy = new Phileas.Policy.Policy
        {
            Identifiers = new Identifiers
                { MedicalRecordNumber = new() { CueWords = ["patient ID"], DefaultCueWords = false, Patterns = ["[0-9]{8}"] } }
        };

        var filter = PolicySerializer.DeserializeFromJson(PolicySerializer.SerializeToJson(policy)).Identifiers.MedicalRecordNumber!;

        Assert.Equal(["patient ID"], filter.CueWords!);
        Assert.Equal(["[0-9]{8}"], filter.Patterns!);
        Assert.False(filter.DefaultCueWords);
    }

    [Fact]
    public void ADisabledFilterFindsNothing() =>
        Assert.Empty(Filter("\"medicalRecordNumber\":{\"enabled\":false}", "MRN: 00482913").Spans);
}
