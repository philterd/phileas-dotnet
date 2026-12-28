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

// #173 and #341: a bundled city or first name that is also a common word, such as "Call" or "Will", is reported only where
// it is used as one, as in Phileas for Java. The sentences include those of its DictionaryCases.
public class CityAndFirstNameCommonWordsTests
{
    private static string Found(string text, string filter, object options) => string.Join(',', new FilterService()
        .Filter(PolicySerializer.DeserializeFromJson(JsonSerializer.Serialize(
            new { identifiers = new Dictionary<string, object> { [filter] = options } })), "context", 0, text)
        .Spans.OrderBy(span => span.CharacterStart).Select(span => span.Text));

    [Theory]
    [InlineData("Call the clinic with questions.", "")]
    [InlineData("Driver license on file.", "")]
    [InlineData("She lives on Oak Street in Austin.", "Austin")]
    [InlineData("The driver was reading the mobile screen.", "")]
    [InlineData("Reading is fun.", "")]
    [InlineData("She works in mobile sales.", "")]
    [InlineData("The Phoenix office is closed.", "")]
    [InlineData("She was born in Phoenix.", "Phoenix")]
    [InlineData("She is from (Hope).", "Hope")]
    [InlineData("Mobile, Alabama is on the form.", "Mobile")]
    [InlineData("Reading, PA is on the form.", "Reading")]
    [InlineData("Reading, PAID in full.", "")]
    [InlineData("12 Main St, Phoenix, AZ 85001", "Phoenix")]
    [InlineData("She flew in from\nPhoenix today.", "Phoenix")]
    [InlineData("austin is not a common word.", "austin")]
    [InlineData("Phoenix", "")]
    public void ACityThatIsACommonWordNeedsALocationContext(string text, string expected)
    {
        Assert.Equal(expected, Found(text, "city", new { }));
        Assert.Equal(expected, Found(text, "city", new { fuzzy = true }));
        Assert.Equal(expected, Found(text, "city", new { fuzzy = true, sensitivity = "off" }));
    }

    [Theory]
    [InlineData("She may pay the bill.", "")]
    [InlineData("I was able to give an ace any amazing ale given the art.", "")]
    [InlineData("Will you sign the form?", "")]
    [InlineData("Grant the request.", "")]
    [InlineData("Hx of CA, MI, PE and DVT.", "")]
    [InlineData("Given ASA 81 mg PO QD.", "")]
    [InlineData("We met Grant yesterday.", "Grant")]
    [InlineData("Dr. Given called.", "Given")]
    [InlineData("Will Zzyzx signed.", "Will")]
    [InlineData("WILL ZZYZX signed the form.", "WILL")]
    [InlineData("WILL SMITH", "WILL,SMITH")]
    [InlineData("The patient WILL return.", "")]
    [InlineData("Name: ZZYZX, WILL", "WILL")]
    [InlineData("Hx of MI CVA.", "")]
    [InlineData("ASA SMITH signed the form.", "ASA,SMITH")]
    [InlineData("Dr. ASA called.", "ASA")]
    [InlineData("Asa Zzyzx signed the form.", "Asa")]
    [InlineData("J. Grant called.", "Grant")]
    [InlineData("Grant T. Zzyzx called.", "Grant")]
    [InlineData("May I leave?", "")]
    [InlineData("He left. Will you?", "")]
    [InlineData("Name: Grant", "Grant")]
    [InlineData("Grant", "Grant")]
    [InlineData("Present:\nGrant\nHope\n", "Grant,Hope")]
    [InlineData("Hello,\n\nWill you sign?", "")]
    [InlineData("We met with\nGrant about it.", "Grant")]
    [InlineData("May O'Zzyzx called.", "May")]
    [InlineData("Grant, Robert", "Grant,Robert")]
    [InlineData("Grant   34   M", "Grant")]
    [InlineData("Seen today. Pt. Grant called.", "Grant")]
    [InlineData("Family members (e.g. Grant) came.", "Grant")]
    [InlineData("He said \"yes.\" Will you go?", "")]
    [InlineData("\u2022 Any pain?", "")]
    [InlineData("WILL O'ZZYZX signed the form.", "WILL")]
    [InlineData("PATIENT: WILL", "WILL")]
    [InlineData("Rose and Mark called. The sun rose above the mark.", "Rose,Mark")]
    [InlineData("John called. He met peter.", "John,peter")]
    [InlineData("Grant called.", "")]
    [InlineData("Grant-funded work ended.", "")]
    [InlineData("Rose called.", "Rose")]
    public void AFirstNameThatIsACommonWordMustBeUsedAsAName(string text, string expected)
    {
        Assert.Equal(expected, Found(text, "firstName", new { }));
        Assert.Equal(expected, Found(text, "firstName", new { fuzzy = true }));
        Assert.Equal(expected, Found(text, "firstName", new { fuzzy = true, sensitivity = "off" }));
    }

    // "Phoenix" is one edit from the city "Phenix", and "will" from the first name "Willa".
    [Theory]
    [InlineData("Phoenix", "city")]
    [InlineData("He said he will.", "firstName")]
    public void AtMediumACommonWordIsNotReportedAsAnotherEntry(string text, string filter)
    {
        Assert.Equal("", Found(text, filter, new { fuzzy = true, sensitivity = "medium" }));
    }

    [Fact]
    public void AMisspelledCityStillNeedsNoContextUnlessItIsCloseToACommonWord()
    {
        Assert.Equal("Austinn", Found("The Austinn office is closed.", "city", new { fuzzy = true }));
        Assert.Equal("", Found("The Phoenxi office is closed.", "city", new { fuzzy = true }));
        Assert.Equal("Phoenxi", Found("She was born in Phoenxi.", "city", new { fuzzy = true }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APolicysTermsNeedNoContext(bool fuzzy)
    {
        var policy = new Phileas.Policy.Policy
        {
            Identifiers = new Identifiers
            {
                City = new City { Terms = ["Mobile"], Fuzzy = fuzzy },
                FirstName = new FirstName { Terms = ["Will"], Fuzzy = fuzzy }
            }
        };

        Assert.Equal("the {{{REDACTED-city}}} team {{{REDACTED-first-name}}} call",
            new FilterService().Filter(policy, "context", 0, "the mobile team will call").FilteredText);
    }
}
