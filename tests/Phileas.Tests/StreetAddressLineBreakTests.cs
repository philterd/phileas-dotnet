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

using Phileas.Policy;
using Phileas.Policy.Filters;
using Phileas.Services;
using Xunit;

namespace Phileas.Tests;

// #185: a street address is on one line, except for a unit alone on the next, as in Phileas for Java.
public class StreetAddressLineBreakTests
{
    private static IList<Phileas.Model.Span> Spans(string text, Identifiers identifiers) =>
        new FilterService().Filter(new Phileas.Policy.Policy { Identifiers = identifiers }, "context", 0, text).Spans;

    [Theory]
    [InlineData("Address: 214 Juniper Court, Cedar Falls, IA 50613\n\nDear Dr. Rivera,", "214 Juniper Court")]
    [InlineData("214 Juniper Court\nCedar Falls, IA 50613", "214 Juniper Court")]
    [InlineData("123-125 Oak Ave, Apt 4B\r\nCedar Falls, IA 50613", "123-125 Oak Ave, Apt 4B")]
    [InlineData("123 N Main St NW\nSpringfield, IL 62704", "123 N Main St NW")]
    [InlineData("123 Main St, Apt 4B", "123 Main St, Apt 4B")]
    [InlineData("12 Pine Rd\nRoom 5 is booked", "12 Pine Rd")]
    [InlineData("12 Pine Rd\nSteve", "12 Pine Rd")]
    [InlineData("12 Pine Rd\nApt 4B, Springfield", "12 Pine Rd")]
    [InlineData("12 Pine Rd\n\nApt 4B", "12 Pine Rd")]
    [InlineData("123 Main St\nApt 4B\nCedar Falls, IA 50613", "123 Main St\nApt 4B")]
    [InlineData("123 Main St\r\nApt 4B\r\nCedar Falls, IA 50613", "123 Main St\r\nApt 4B")]
    [InlineData("123 Main St,\nApt 4B", "123 Main St,\nApt 4B")]
    [InlineData("12 Pine Rd \n\tSuite 100 \nSpringfield, IL 62704", "12 Pine Rd \n\tSuite 100")]
    [InlineData("12 Pine Rd\n#5", "12 Pine Rd\n#5")]
    [InlineData("at 123\u00a0Main\u00a0St,\u00a0Apt\u00a04B today", "123\u00a0Main\u00a0St,\u00a0Apt\u00a04B")]
    [InlineData("at 123\tMain  St today", "123\tMain  St")]
    [InlineData("P.O. Box 12\nBoston", "P.O. Box 12")]
    [InlineData("123 Main St\vApt 4B\vBoston", "123 Main St\vApt 4B")]
    [InlineData("123 Main St\u2028Apt 4B\u2028Boston", "123 Main St\u2028Apt 4B")]
    public void AnAddressIsOnOneLine(string text, string expected) =>
        Assert.Equal(expected, Assert.Single(Spans(text, new Identifiers { StreetAddress = new StreetAddress() })).Text);

    [Theory]
    [InlineData("Cedar Falls, IA 50613\nDear Dr. Rivera,")]
    [InlineData("Cedar Falls, IA 50613\r\nDear Dr. Rivera,")]
    [InlineData("P.O. Box\n12")]
    [InlineData("Post Office\nBox 789")]
    [InlineData("214 Juniper\nCourt")]
    public void TextOnTwoLinesIsNotAnAddress(string text) =>
        Assert.Empty(Spans(text, new Identifiers { StreetAddress = new StreetAddress() }));

    // #345: the space after "yrs." is taken only before "old", so it does not keep the period from being trimmed.
    [Theory]
    [InlineData("He is 45 yrs. ok", "45 yrs")]
    [InlineData("He is 45 yrs. old", "45 yrs. old")]
    [InlineData("He is 45 yrs today", "45 yrs")]
    [InlineData("a 45yrs-old man", "45yrs-old")]
    [InlineData("a 45 years  old man", "45 years  old")]
    public void AnAgeDoesNotTakeTheSpaceAfterIt(string text, string expected) =>
        Assert.Equal(expected, Assert.Single(Spans(text, new Identifiers { Age = new Age() })).Text);
}
