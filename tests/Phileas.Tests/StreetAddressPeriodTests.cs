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

// #297: the period after an abbreviated street type is part of the address, and the period after a full one ends the
// sentence. The sentences include those of Phileas for Java's StreetAddressPeriodTest.
public class StreetAddressPeriodTests
{
    private static void AssertAddress(string text, string expected)
    {
        var policy = new Phileas.Policy.Policy { Identifiers = new Identifiers { StreetAddress = new StreetAddress() } };
        var span = Assert.Single(new FilterService().Filter(policy, "context", 0, text).Spans);
        var start = text.IndexOf(expected, StringComparison.Ordinal);
        Assert.Equal((expected, start, start + expected.Length), (span.Text, span.CharacterStart, span.CharacterEnd));
    }

    [Theory]
    [InlineData("Please use 123 Main Street.", "123 Main Street")]
    [InlineData("Please use 1600 North Elm Road.", "1600 North Elm Road")]
    [InlineData("Please use 77 Lakeview Avenue. Thank you.", "77 Lakeview Avenue")]
    [InlineData("Please use 123 Main Street NW.", "123 Main Street NW")]
    [InlineData("Please use 9 Pine Way.\nThanks", "9 Pine Way")]
    [InlineData("Go to 123 Main Street. East of there.", "123 Main Street")]
    [InlineData("Go to 123 Main Street. Unit tests pass.", "123 Main Street")]
    [InlineData("Go to 123 Main Street. Room for all.", "123 Main Street")]
    [InlineData("Go to 123 Main Street. Steve lives there.", "123 Main Street")]
    [InlineData("Go to 123 Main Street. NW corner.", "123 Main Street")]
    [InlineData("Go to 123 Main Street Nobody is there", "123 Main Street")]
    public void AFullStreetTypeLeavesOutTheSentencesPeriod(string text, string expected) => AssertAddress(text, expected);

    [Theory]
    [InlineData("Please use 4567 Oak Ave.", "4567 Oak Ave.")]
    [InlineData("Please use 291 6th Dr. Thank you.", "291 6th Dr.")]
    [InlineData("Mail it to 4567 Oak Ave. by Friday.", "4567 Oak Ave.")]
    [InlineData("Mail it to 656 S. Inverness St., Denver.", "656 S. Inverness St.")]
    [InlineData("Mail it to 12 Elm Rd. NE by Friday.", "12 Elm Rd. NE")]
    [InlineData("Mail it to 4567 Oak Ave. Nobody is home", "4567 Oak Ave.")]
    public void AnAbbreviatedStreetTypeKeepsItsPeriod(string text, string expected) => AssertAddress(text, expected);

    [Theory]
    [InlineData("Send it to 123 Main Street. Apt 4B", "123 Main Street. Apt 4B")]
    [InlineData("Send it to 123 Main Street. #12", "123 Main Street. #12")]
    [InlineData("Send it to 123 Main Street. Suite 100", "123 Main Street. Suite 100")]
    [InlineData("Ship to:\n123 Main Street.\nApt 4B\nBoston", "123 Main Street.\nApt 4B")]
    [InlineData("Ship to:\n123 Main Street.\r\n#12\nBoston", "123 Main Street.\r\n#12")]
    public void AFullStreetTypeKeepsItsPeriodBeforeAUnit(string text, string expected) => AssertAddress(text, expected);

    [Fact]
    public void LongTextTakesLittleTime()
    {
        var text = string.Concat(Enumerable.Repeat("123 Main Street. Unit tests 4567 Oak Ave. ", 2_000)) + new string(' ', 5_000) + "x";
        var timer = System.Diagnostics.Stopwatch.StartNew();
        var policy = new Phileas.Policy.Policy { Identifiers = new Identifiers { StreetAddress = new StreetAddress() } };

        Assert.NotEmpty(new FilterService().Filter(policy, "context", 0, text).Spans);
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(20), timer.Elapsed.ToString());
    }
}
