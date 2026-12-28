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
using Phileas.Model;
using Phileas.Policy;
using Phileas.Policy.Filters;
using Phileas.Services;
using Phileas.Services.Disambiguation;
using Xunit;

namespace Phileas.Tests;

// #216: health plan member IDs and device identifiers, as in Phileas for Java (philterd/phileas#515).
public class CueWordFilterTests
{
    private const string Member = "\"healthPlanMemberId\":{}";
    private const string Device = "\"deviceIdentifier\":{}";
    private const string Udi = "(01)00812345000016(17)270128(21)SN0042";

    private static TextFilterResult Filter(string identifiers, string text, string top = "") =>
        new FilterService().Filter(PolicySerializer.DeserializeFromJson($"{{{top}\"identifiers\":{{{identifiers}}}}}"),
            "context", 0, text);

    private static string Texts(TextFilterResult result) => string.Join("|", result.Spans.Select(span => span.Text));

    private static string Types(TextFilterResult result) =>
        string.Join("|", result.Spans.Select(span => span.FilterType.GetFilterTypeName() + " " + span.Text));

    [Theory]
    [InlineData("Member ID: XYZ123456789", "XYZ123456789")]
    [InlineData("member id XYZ123456789", "XYZ123456789")]
    [InlineData("MEMBER ID# XYZ123456789", "XYZ123456789")]
    [InlineData("Member #: W1234-5678", "W1234-5678")]
    [InlineData("Member#XYZ123456789", "XYZ123456789")]
    [InlineData("Subscriber Number: 0012345678", "0012345678")]
    [InlineData("(Medicaid ID: MD12345678)", "MD12345678")]
    [InlineData("Insurance ID is XYZ123456789", "XYZ123456789")]
    [InlineData("Beneficiary ID - 98765432A", "98765432A")]
    [InlineData("Member ID: 778899 and 112233", "778899|112233")]
    [InlineData("Member ID AB-1234 and 778899", "AB-1234")]
    [InlineData("Member ID XQZ884512903, plan AB-1234", "XQZ884512903|AB-1234")]
    [InlineData("Member ID MR4471902 band AB-1234", "MR4471902|AB-1234")]
    [InlineData("Member ID MR4471902\u00a0AB-1234", "MR4471902|AB-1234")]
    [InlineData("Member ID 00482913, AB-1234, 00482914", "00482913|00482914")]
    [InlineData("Member ID 00482913; Member ID AB123456.", "00482913|AB123456")]
    public void AMemberIdIsFoundAfterACueWord(string text, string expected)
    {
        var result = Filter(Member, text);

        Assert.Equal(expected, Texts(result));
        Assert.All(result.Spans, span =>
        {
            Assert.Equal("health-plan-member-id", span.FilterType.GetFilterTypeName());
            Assert.Equal(span.Text, text[span.CharacterStart..span.CharacterEnd]);
        });
    }

    [Theory]
    [InlineData("Account XYZ123456789")]
    [InlineData("XYZ123456789 is the member ID")]
    [InlineData("Member ID was written on the form as XYZ123456789")]
    [InlineData("Member ID: ABCDEFGHIJ")]
    [InlineData("Member ID: A1234")]
    [InlineData("Member ID: A123456789012345678901")]
    [InlineData("Membership ID: XYZ123456789")]
    [InlineData("Remember ID XYZ123456789")]
    public void AValueWithNoCueWordBeforeItIsNotAMemberId(string text) => Assert.Empty(Filter(Member, text).Spans);

    [Theory]
    [InlineData("implanted (01)00812345000016(17)270128(21)SN0042 today", "(01)00812345000016(17)270128(21)SN0042")]
    [InlineData("UDI (01)00812345000016.", "(01)00812345000016")]
    [InlineData("label +H123ABC01C on the box", "+H123ABC01C")]
    [InlineData("S/N (01)00812345000016(17)270128(21)SN0042", "(01)00812345000016(17)270128(21)SN0042")]
    [InlineData("S/N: SN0042", "SN0042")]
    [InlineData("SN 4X2-0091", "4X2-0091")]
    [InlineData("Serial No. 4X2-0091", "4X2-0091")]
    [InlineData("Serial No: 4X2-0091", "4X2-0091")]
    [InlineData("serial number ABC123", "ABC123")]
    [InlineData("Serial #4X2-0091", "4X2-0091")]
    [InlineData("Device ID: PM-77231", "PM-77231")]
    [InlineData("S/N 4X2-0091, 4X2-0092", "4X2-0091|4X2-0092")]
    [InlineData("serial number SN8842X7 and AB-1234", "SN8842X7")]
    public void ADeviceIdentifierIsFound(string text, string expected)
    {
        var result = Filter(Device, text);

        Assert.Equal(expected, Texts(result));
        Assert.All(result.Spans, span => Assert.Equal("device-identifier", span.FilterType.GetFilterTypeName()));
    }

    [Theory]
    [InlineData("implanted (01)00812345000017(17)270128(21)SN0042 today")]
    [InlineData("label +H123ABC01D on the box")]
    [InlineData("SNOW 4X2-0091")]
    [InlineData("lot 4X2-0091")]
    [InlineData("S/N: ABCDEF")]
    [InlineData("S/N: A12")]
    public void AWrongCheckOrNoCueWordIsNotADeviceIdentifier(string text) => Assert.Empty(Filter(Device, text).Spans);

    [Fact]
    public void PatternsReplaceTheDefault()
    {
        const string member = "\"healthPlanMemberId\":{\"patterns\":[\"\\\\b[A-Z]{3}[0-9]{9}\\\\b\"]}";
        Assert.Equal("XYZ123456789", Texts(Filter(member, "Member ID: XYZ123456789")));
        Assert.Empty(Filter(member, "Member ID: 12345678").Spans);

        // The UDI checks always apply.
        const string device = "\"deviceIdentifier\":{\"patterns\":[\"\\\\b[0-9]{8}\\\\b\"]}";
        Assert.Empty(Filter(device, "S/N: SN0042").Spans);
        Assert.Equal("12345678", Texts(Filter(device, "S/N: 12345678")));
        Assert.Equal(Udi, Texts(Filter(device, "implanted " + Udi)));
    }

    [Theory]
    [InlineData("true", "XYZ123456789")]
    [InlineData("false", "")]
    public void CueWordsAddToOrReplaceTheDefaults(string defaults, string afterADefault)
    {
        var member = $"\"healthPlanMemberId\":{{\"cueWords\":[\"Plan ID\"],\"defaultCueWords\":{defaults}}}";
        Assert.Equal("XYZ123456789", Texts(Filter(member, "Plan ID: XYZ123456789")));
        Assert.Equal(afterADefault, Texts(Filter(member, "Member ID: XYZ123456789")));
    }

    [Theory]
    [InlineData(5, 0)]
    [InlineData(8, 1)]
    public void WindowSizeIsHowFarTheCueWordCanBe(int windowSize, int found) =>
        Assert.Equal(found, Filter($"\"healthPlanMemberId\":{{\"windowSize\":{windowSize}}}",
            "Member ID was written on the form as XYZ123456789").Spans.Count);

    [Theory]
    [InlineData("healthPlanMemberId", "\"defaultCueWords\":false", "/defaultCueWords: ")]
    [InlineData("deviceIdentifier", "\"defaultCueWords\":false,\"cueWords\":[]", "/defaultCueWords: ")]
    [InlineData("deviceIdentifier", "\"defaultCueWords\":false,\"cueWords\":[\" \"]", "/defaultCueWords: ")]
    [InlineData("healthPlanMemberId", "\"patterns\":[\"[0-9]{6}\",\"SECRET(\"]", "/patterns/1: ")]
    [InlineData("deviceIdentifier", "\"patterns\":[\"SECRET\\\\h+\"]", "/patterns/0: ")]
    [InlineData("deviceIdentifier", "\"patterns\":[\"SECRET[a-z&&[^aeiou]]\"]", "/patterns/0: ")]
    [InlineData("deviceIdentifier", "\"patterns\":[\"SECRET[a[bc]]\"]", "/patterns/0: ")]
    public void SettingsThatCannotWorkAreRefusedWhenThePolicyLoads(string filter, string settings, string location)
    {
        var json = $"{{\"identifiers\":{{\"{filter}\":{{{settings}}}}}}}";

        var e = Assert.Throws<PolicyValidationException>(() => PolicySerializer.DeserializeFromJson(json, validate: false));

        Assert.StartsWith("/identifiers/" + filter + location, Assert.Single(e.Errors));
        Assert.DoesNotContain("SECRET", e.Message);
    }

    [Fact]
    public void AnEscapedBracketInAClassIsAccepted() =>
        Assert.Equal("[12345678", Texts(Filter("\"healthPlanMemberId\":{\"patterns\":[\"[\\\\[&][0-9]{8}\"]}", "Member ID [12345678")));

    [Fact]
    public void APolicyBuiltInCodeIsRefusedWhenItIsUsed() =>
        Assert.Throws<PolicyValidationException>(() => new FilterService().Filter(
            new Phileas.Policy.Policy
                { Identifiers = new Identifiers { DeviceIdentifier = new DeviceIdentifier { DefaultCueWords = false } } },
            "context", 0, "text"));

    // A validated value that covers the whole cue word value wins, whatever the priority; one inside it does not.
    [Theory]
    [InlineData("\"ssn\":{}", "Member ID 481-72-0596", "ssn 481-72-0596")]
    [InlineData("\"phoneNumber\":{}", "Member ID XJ4417203", "health-plan-member-id XJ4417203")]
    [InlineData("\"date\":{}", "Member ID 2026-06-09", "date 2026-06-09")]
    [InlineData("\"zipCode\":{}", "Member ID 90210-0110", "health-plan-member-id 90210-0110")]
    public void AValidatedTypeWinsOnlyWhenItCoversTheValue(string other, string text, string expected)
    {
        const string member = "\"healthPlanMemberId\":{\"priority\":10}";
        Assert.Equal(expected, Types(Filter(member + "," + other, text)));
    }

    [Theory]
    [InlineData(10, 0)]
    [InlineData(0, 10)]
    public void TheNearestCueWordDecidesBetweenTwoFilters(int memberPriority, int devicePriority)
    {
        var both = $"\"healthPlanMemberId\":{{\"priority\":{memberPriority}}},\"deviceIdentifier\":{{\"priority\":{devicePriority}}}";
        Assert.Equal("health-plan-member-id ABC12345|device-identifier SN-998877",
            Types(Filter(both, "Member ID ABC12345 Serial No: SN-998877")));
    }

    [Fact]
    public void AUdiGivesWayToNothing() =>
        Assert.Equal("device-identifier " + Udi, Types(Filter(Device + ",\"date\":{},\"phoneNumber\":{}", "S/N " + Udi)));

    [Fact]
    public void AValueThatGivesWayDoesNotTakePartInDisambiguation()
    {
        var policy = PolicySerializer.DeserializeFromJson($"{{\"identifiers\":{{{Member},\"ssn\":{{}}}}}}");
        var seen = new Recorder();
        new FilterService(false, seen).Filter(policy, "context", 0, "Member ID 481-72-0596");
        Assert.Equal([FilterType.Ssn], seen.Types);
    }

    [Theory]
    [InlineData(Member, "healthPlanMemberId", "Member ID abc-12345", "Member ID ABC12345", true)]
    [InlineData(Device, "deviceIdentifier", "S/N abc-12345", "S/N ABC12345", false)]
    public void AKeyedHashIsNormalizedAsInJava(string declared, string key, string first, string second, bool same)
    {
        var filter = declared.Replace("{}", $"{{\"{key}FilterStrategies\":[{{\"strategy\":\"HMAC_SHA256_REPLACE\"}}]}}");
        string Hash(string text) => Assert.Single(Filter(filter, text, "\"hmac\":{\"key\":\"test-key\"},").Spans).Replacement;
        Assert.Equal(same, Hash(first) == Hash(second));
    }

    [Theory]
    [InlineData("MASK", "Member ID ********.")]
    [InlineData("LAST_4", "Member ID 2345.")]
    public void StrategiesApply(string strategy, string expected) =>
        Assert.Equal(expected, Filter("\"healthPlanMemberId\":{\"healthPlanMemberIdFilterStrategies\":[{\"strategy\":\""
                                      + strategy + "\"}]}", "Member ID ABC12345.").FilteredText);

    [Fact]
    public void RandomReplaceReplacesTheValue() =>
        Assert.DoesNotContain("ABC12345", Filter("\"healthPlanMemberId\":{\"healthPlanMemberIdFilterStrategies\":[{\"strategy\":\"RANDOM_REPLACE\"}]}",
            "Member ID ABC12345.").FilteredText);

    // A value left as it is still says which shape the cue word names.
    [Theory]
    [InlineData("\"ignored\":[\"XYZ123456789\"]")]
    [InlineData("\"healthPlanMemberIdFilterStrategies\":[{\"strategy\":\"REDACT\",\"condition\":\"token startswith \\\"A\\\"\"}]")]
    public void AnUnchangedValueStillSetsTheShapeOfItsList(string settings)
    {
        var filter = "\"healthPlanMemberId\":{" + settings + "}";
        Assert.Equal("ABC4445", Texts(Filter(filter, "Member ID XYZ123456789 and AB-12345, ABC4445")));
    }

    // Serialized and loaded again, a policy still passes schema validation and keeps its settings.
    [Fact]
    public void APolicyBuiltInCodeRoundTrips()
    {
        var identifiers = new Identifiers
        {
            DeviceIdentifier = new DeviceIdentifier(),
            HealthPlanMemberId = new HealthPlanMemberId
                { CueWords = ["Plan ID"], DefaultCueWords = false, Patterns = ["[0-9]{8}"] }
        };
        var json = PolicySerializer.SerializeToJson(new Phileas.Policy.Policy { Identifiers = identifiers });

        var member = PolicySerializer.DeserializeFromJson(json).Identifiers.HealthPlanMemberId!;

        Assert.Equal(["Plan ID"], member.CueWords!);
        Assert.Equal(["[0-9]{8}"], member.Patterns!);
        Assert.False(member.DefaultCueWords);
    }

    [Fact]
    public void DisabledFiltersFindNothing() =>
        Assert.Empty(Filter("\"healthPlanMemberId\":{\"enabled\":false},\"deviceIdentifier\":{\"enabled\":false}",
            "Member ID ABC12345 " + Udi).Spans);

    [Fact]
    public void LongTextsAreFast()
    {
        const string both = Member + "," + Device;
        var stopwatch = Stopwatch.StartNew();
        Filter(both, "Member ID 00482913" + new string(' ', 100_000) + "x 00482914");
        Filter(both, string.Concat(Enumerable.Repeat("(10)A", 20_000)));
        Filter(both, "S/N " + new string('-', 100_000));
        Filter(both, "+" + new string('A', 100_000));
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"took {stopwatch.Elapsed}");
    }

    private sealed class Recorder : ISpanDisambiguationService
    {
        public List<FilterType> Types { get; } = [];
        public IList<Span> Disambiguate(string context, IList<Span> spans)
        {
            Types.AddRange(spans.Select(span => span.FilterType));
            return spans;
        }

        public FilterType Disambiguate(string context, IList<FilterType> filterTypes, Span ambiguousSpan) => filterTypes[0];

        public void HashAndInsert(string context, Span span) { }
    }
}
