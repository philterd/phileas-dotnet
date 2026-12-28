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

// #239: a directional after the street type is part of the address, and any other word that starts with N, S, E, or W is
// left whole.
public class StreetAddressDirectionalTests
{
    private static string Address(string text) =>
        Assert.Single(new FilterService().Filter(
            new Phileas.Policy.Policy { Identifiers = new Identifiers { StreetAddress = new StreetAddress() } },
            "context", 0, text).Spans).Text;

    [Theory]
    [InlineData("120 Main Street North")]
    [InlineData("905 Lakeshore Blvd West, Apt 1204")]
    [InlineData("77 King St Northeast")]
    [InlineData("300 Pine Road NW")]
    [InlineData("12 Cedar Lane N")]
    [InlineData("12 Cedar Lane Nw")]
    [InlineData("12 Oak Street Southwest Suite 3")]
    [InlineData("12 N Street NW")]
    [InlineData("12 Northeast Oak Street")]
    public void ADirectionalIsPartOfTheAddress(string address)
    {
        Assert.Equal(address, Address(address));
        Assert.Equal(address, Address("Send it to " + address + ", please."));
    }

    [Theory]
    [InlineData("'12 Oak Street N'")]
    [InlineData("\u201812 Oak Street N\u2019")]
    [InlineData("12 Oak Street N-Apt 4")]
    [InlineData("12 Oak Street N/Apt 4")]
    [InlineData("12 Oak Street N/S")]
    [InlineData("12 Oak Street N&Main")]
    [InlineData("12 Oak Street N.")]
    public void ADirectionalBeforePunctuationIsPartOfTheAddress(string text)
    {
        Assert.Equal("12 Oak Street N", Address(text));
    }

    [Theory]
    [InlineData("The office at 42 Elm Street serves the area.", "42 Elm Street")]
    [InlineData("Mail it to 15 Oak Avenue Springfield.", "15 Oak Avenue")]
    [InlineData("We met at 8 Birch Road Wednesday.", "8 Birch Road")]
    [InlineData("12 Oak Street Easton", "12 Oak Street")]
    [InlineData("12 Oak Street Nebraska", "12 Oak Street")]
    [InlineData("12 Oak Street E-mail: jo@example.com", "12 Oak Street")]
    [InlineData("12 Oak Street e-mailed us", "12 Oak Street")]
    [InlineData("12 Oak Street N/A", "12 Oak Street")]
    [InlineData("12 Oak Street w/ parking", "12 Oak Street")]
    [InlineData("12 Oak Street S&P index", "12 Oak Street")]
    public void AnyOtherWordIsLeftWhole(string text, string expected)
    {
        Assert.Equal(expected, Address(text));
    }
}
