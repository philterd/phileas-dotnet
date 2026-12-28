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

using System.Text.Json;
using Phileas.Policy;
using Phileas.Policy.Filters;
using Phileas.Services;
using Xunit;

namespace Phileas.Tests.Dictionary;

// The name and location filters detect a policy's own terms in place of the bundled list, as in Phileas for Java
// (philterd/phileas#345). See #342.
public class PolicyTermsTests
{
    // Loaded without schema validation: the schema in Philterd.PhiSql 1.7.0 does not define terms here yet (#348).
    private static string Filter(string text, string filter, string options) =>
        new FilterService().Filter(
            PolicySerializer.DeserializeFromJson($$$"""{"identifiers":{"{{{filter}}}":{{{options}}}}}""", validate: false),
            "context", 0, text).FilteredText;

    // The policy key, the span type, a term the policy gives, and one only the bundled list has.
    public static TheoryData<string, string, string, string> Filters => new()
    {
        { "firstName", "first-name", "Thrandia", "Robert" },
        { "surname", "surname", "Quorlan", "Johnson" },
        { "city", "city", "Zzyzxville", "Austin" },
        { "county", "county", "Vexbridge", "Cochise" },
        { "state", "state", "Morvia", "Oregon" },
        { "hospital", "hospital", "Kelbourne Medical Center", "Mayo Clinic" }
    };

    [Theory]
    [MemberData(nameof(Filters))]
    public void TermsReplaceTheBundledList(string filter, string type, string term, string bundled)
    {
        foreach (var fuzzy in new[] { "false", "true" })
        {
            var options = $$"""{"terms":["{{term}}"],"fuzzy":{{fuzzy}}}""";

            Assert.Equal($"{{{{{{REDACTED-{type}}}}}}} and {bundled} were here",
                Filter($"{term} and {bundled} were here", filter, options));
            Assert.Equal($"{{{{{{REDACTED-{type}}}}}}} was here",
                Filter($"{term.ToUpperInvariant()} was here", filter, options));
            Assert.Equal($"{{{{{{REDACTED-{type}}}}}}} was here",
                Filter($"{term.ToLowerInvariant()} was here", filter, options));
        }
    }

    [Theory]
    [MemberData(nameof(Filters))]
    public void NoTermsUsesTheBundledList(string filter, string type, string term, string bundled)
    {
        foreach (var options in new[] { "{}", """{"terms":[]}""", """{"terms":null}""" })
            Assert.Equal($"{term} and {{{{{{REDACTED-{type}}}}}}} here",
                Filter($"{term} and {bundled} here", filter, options));
    }

    [Theory]
    [InlineData("false")]
    [InlineData("true")]
    public void ATermIsPlainTextAndAWholeWord(string fuzzy)
    {
        var options = $$"""{"terms":["Zz.xy"],"fuzzy":{{fuzzy}},"sensitivity":"off"}""";

        Assert.Equal("{{{REDACTED-surname}}} and Zzaxy and Zz.xyz", Filter("Zz.xy and Zzaxy and Zz.xyz", "surname", options));
    }

    [Theory]
    [InlineData("false")]
    [InlineData("true")]
    public void TheWordsOfATermMayBeSeparatedByAnyWhitespace(string fuzzy)
    {
        var options = $$"""{"terms":["Vex  Bridge"],"fuzzy":{{fuzzy}}}""";

        Assert.Equal("at {{{REDACTED-county}}} now", Filter("at Vex\nBridge now", "county", options));
    }

    [Theory]
    [InlineData("Vex Bridge")]
    [InlineData("Vex  Bridge")]
    public void FuzzyFindsANearMatchOfATerm(string term)
    {
        var options = $$"""{"terms":["{{term}}"],"fuzzy":true,"sensitivity":"medium"}""";

        Assert.Equal("at {{{REDACTED-county}}} now", Filter("at Vex Bridgo now", "county", options));
    }

    [Fact]
    public void CapitalizedAppliesToTermsWhenFuzzy()
    {
        const string options = """{"terms":["Quorlan"],"fuzzy":true,"capitalized":true}""";

        Assert.Equal("quorlan and {{{REDACTED-surname}}}", Filter("quorlan and Quorlan", "surname", options));
    }

    [Theory]
    [InlineData("high  blood pressure")]
    [InlineData(" high blood pressure ")]
    public void AFuzzyCustomDictionaryFindsANearMatchOfATermWithExtraSpaces(string term)
    {
        // Built in code, since loading a policy from JSON trims the spaces around a term.
        var policy = new Phileas.Policy.Policy
        {
            Identifiers = new Identifiers
            {
                CustomDictionaries = [new CustomDictionary { Terms = [term], Fuzzy = true, Sensitivity = "medium" }]
            }
        };

        Assert.Equal("has {{{REDACTED-custom-dictionary}}} now",
            new FilterService().Filter(policy, "context", 0, "has high blod pressure now").FilteredText);
    }

    [Theory]
    [MemberData(nameof(Filters))]
    public void TermsAreWrittenBackOnlyWhenSet(string filter, string type, string term, string bundled)
    {
        _ = (type, bundled);
        string RoundTrip(string options) => PolicySerializer.SerializeToJson(PolicySerializer.DeserializeFromJson(
            $$$"""{"identifiers":{"{{{filter}}}":{{{options}}}}}""", validate: false));

        using var with = JsonDocument.Parse(RoundTrip($$"""{"terms":["{{term}}"]}"""));
        Assert.Equal(term, with.RootElement.GetProperty("identifiers").GetProperty(filter).GetProperty("terms")[0].GetString());
        Assert.DoesNotContain("\"terms\"", RoundTrip("{}"));
    }
}
