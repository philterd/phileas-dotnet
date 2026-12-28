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

// #162: forms the conformance corpus found that Phileas for Java handles differently.
public class ConformanceFixesTests
{
    private static string Found(Identifiers identifiers, string text) => string.Join("|",
        new FilterService().Filter(new Phileas.Policy.Policy { Identifiers = identifiers }, "context", 0, text)
            .Spans.Select(s => s.Text));

    [Theory]
    [InlineData("on 2205-02-31 ok", "2205-02-31")]
    [InlineData("on 1875/01/15 ok", "1875/01/15")]
    [InlineData("on 1875-01-15T09:30:00Z ok", "1875-01-15")]
    [InlineData("on 1990-01-15 ok", "1990-01-15")]
    [InlineData("case 4521-03-12-7788 ok", "")]
    [InlineData("on 1990/12/45 ok", "1990/12/45")]
    [InlineData("on 1875-13-15 ok", "1875-13-15")]
    [InlineData("on 1875-1-5 ok", "")]
    public void AYearFirstDateCanHaveAnyYear(string text, string expected) =>
        Assert.Equal(expected, Found(new Identifiers { Date = new Date() }, text));

    [Theory]
    [InlineData("on 02-35-19@12:00 ok", "02-35-19")]
    [InlineData("on 01/15/1890 ok", "01/15/1890")]
    [InlineData("on 25.12.1890 ok", "25.12.1890")]
    [InlineData("on 02-35/19 ok", "")]
    [InlineData("on 02-35-19-7788 ok", "")]
    [InlineData("on 02-35-19x ok", "")]
    [InlineData("at 40.50.60.70 ok", "")]
    [InlineData("on 123-45-6789 ok", "")]
    public void ANumericDateCanHaveAnyYearOrAnImpossibleDay(string text, string expected) =>
        Assert.Equal(expected, Found(new Identifiers { Date = new Date() }, text));

    [Theory]
    [InlineData("SHIFT", "on 02-35-19 ok", "on {{{REDACTED-date}}} ok")]
    [InlineData("SHIFT", "on 25/12/1890 ok", "on 4/1/1891 ok")]
    [InlineData("TRUNCATE_TO_YEAR", "on 01/15/1890 ok", "on 1890 ok")]
    public void ADateStrategyHandlesTheNewForms(string strategy, string text, string expected)
    {
        var policy = PolicySerializer.DeserializeFromJson(
            """{"identifiers":{"date":{"dateFilterStrategies":[{"strategy":"NAME","shiftDays":10}]}}}""".Replace("NAME", strategy));
        Assert.Equal(expected, new FilterService().Filter(policy, "context", 0, text).FilteredText);
    }

    [Fact]
    public void OnlyValidDatesStillDropsAnImpossibleDate()
    {
        var identifiers = new Identifiers { Date = new Date { OnlyValidDates = true } };
        Assert.Equal("", Found(identifiers, "on 2205-02-31 ok"));
        Assert.Equal("1875-01-15", Found(identifiers, "on 1875-01-15 ok"));
    }

    [Theory]
    [InlineData("the page is 192.0.2.1:80/folder/page.html.", "192.0.2.1:80/folder/page.html")]
    [InlineData("the page is 192.0.2.1/folder, then", "192.0.2.1/folder")]
    [InlineData("the page is http://192.0.2.1:80/page", "http://192.0.2.1:80/page")]
    [InlineData("the host is 192.0.2.1.", "192.0.2.1")]
    [InlineData("version 1.2.3 is out", "")]
    public void AUrlHostCanBeAnIpv4AddressWithNoScheme(string text, string expected)
    {
        Assert.Equal(expected, Found(new Identifiers { Url = new Url() }, text));
        Assert.Equal(expected, Found(new Identifiers { Url = new Url { RequireHttpWwwPrefix = false } }, text));
    }

    [Theory]
    [InlineData("pat@example.com", true, true)]
    [InlineData("pat@mail.my-host.example.co.uk", true, true)]
    [InlineData("pat@a.example", true, true)]
    [InlineData("pat@example..com", false, false)]
    [InlineData("pat@.example.com", false, false)]
    [InlineData("pat@-example.com", false, true)]
    [InlineData("pat@example-.com", false, true)]
    public void AnEmailDomainHasValidLabels(string address, bool strict, bool lenient)
    {
        Assert.Equal(strict ? address : "", Found(new Identifiers { EmailAddress = new EmailAddress() }, $"mail {address} ok"));
        Assert.Equal(lenient ? address : "",
            Found(new Identifiers { EmailAddress = new EmailAddress { OnlyStrictMatches = false } }, $"mail {address} ok"));
    }

    [Theory]
    [InlineData("a@", "b-", 50_000)]
    [InlineData("a@", "b.", 50_000)]
    [InlineData("a@b", ".c-", 50_000)]
    [InlineData("", "192.0.2.1/", 50_000)]
    [InlineData("", "1.", 5_000)] // Fewer, since it holds an address in every four, and many spans are slow (#307).
    public void ALongRunTakesLittleTime(string start, string repeated, int count)
    {
        var text = start + string.Concat(Enumerable.Repeat(repeated, count)) + "!";
        var timer = System.Diagnostics.Stopwatch.StartNew();
        Found(start.Contains('@')
            ? new Identifiers { EmailAddress = new EmailAddress() }
            : new Identifiers { Url = new Url() }, text);
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(10), timer.Elapsed.ToString());
    }
}
