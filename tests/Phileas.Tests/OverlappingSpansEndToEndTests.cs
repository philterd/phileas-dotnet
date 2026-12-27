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
using Phileas.Policy.Filters.Strategies;
using Phileas.Services;
using Xunit;
using PhileasPolicy = Phileas.Policy.Policy;

namespace Phileas.Tests;

// When spans from different filters overlap in part, one was dropped and the rest of its text was left in the
// output. See #189 (philterd/phileas#495).
public class OverlappingSpansEndToEndTests
{
    private static PhileasPolicy CreatePolicy()
    {
        return new PhileasPolicy
        {
            Name = "test",
            Identifiers = new Identifiers
            {
                Ssn = new Ssn(),
                PhoneNumber = new PhoneNumber(),
                Date = new Date(),
                ZipCode = new ZipCode(),
                Age = new Age(),
                Currency = new Currency()
            }
        };
    }

    private static string Filter(PhileasPolicy policy, string input)
    {
        return new FilterService().Filter(policy, "ctx", 0, input).FilteredText;
    }

    [Theory]
    [InlineData("Call 555-0187 USD today.", "Call {{{REDACTED-phone-number}}} {{{REDACTED-currency}}} today.")]
    [InlineData("Call 555-0187 CAD stable.", "Call {{{REDACTED-phone-number}}} {{{REDACTED-currency}}} stable.")]
    [InlineData("DOB 1/2/20 CAD stable.", "DOB {{{REDACTED-date}}} {{{REDACTED-currency}}} stable.")]
    [InlineData("DOB 1/2/20 USD today.", "DOB {{{REDACTED-date}}} {{{REDACTED-currency}}} today.")]
    public void TextCoveredByAPartlyOverlappingSpan_IsNotLeftInTheOutput(string input, string expected)
    {
        Assert.Equal(expected, Filter(CreatePolicy(), input));
    }

    [Fact]
    public void ASpanInsideAnotherSpan_IsStillDropped()
    {
        Assert.Equal("Zip {{{REDACTED-currency}}} paid.", Filter(CreatePolicy(), "Zip 90210 USD paid."));
    }

    [Fact]
    public void SpansFromTheSameFilter_StillResolveToOne()
    {
        Assert.Equal("Age: {{{REDACTED-age}}}", Filter(CreatePolicy(), "Age: 69 years"));
    }

    [Fact]
    public void ASpanLeftUnchanged_DoesNotHideTheSpanItOverlaps()
    {
        var policy = CreatePolicy();
        policy.Identifiers.Currency = new Currency
        {
            Strategies = new List<CurrencyFilterStrategy> { new() { Strategy = AbstractFilterStrategy.Same } }
        };

        Assert.Equal("Call {{{REDACTED-phone-number}}} USD today.", Filter(policy, "Call 555-0187 USD today."));
    }

    [Theory]
    [InlineData("Call 555-0187 USD today.", "Call {{{REDACTED-phone-number}}} US* today.")]
    [InlineData("DOB 1/2/20 CAD stable.", "DOB {{{REDACTED-date}}} CA* stable.")]
    public void ATrimmedSpan_IsReplacedFromTheTextItCovers(string input, string expected)
    {
        // Made from the whole match, the replacement would put back the start of the other span: 0187**** and 20 C**.
        var policy = CreatePolicy();
        policy.Identifiers.Currency = new Currency
        {
            Strategies = new List<CurrencyFilterStrategy> { new() { Strategy = AbstractFilterStrategy.Truncate } }
        };

        Assert.Equal(expected, Filter(policy, input));
    }

    [Fact]
    public void AnIgnoredSpan_DoesNotHideTheSpanItOverlaps()
    {
        var policy = CreatePolicy();
        policy.Identifiers.Currency = new Currency { Ignored = new List<string> { "0187 USD" } };

        Assert.Equal("Call {{{REDACTED-phone-number}}} USD today.", Filter(policy, "Call 555-0187 USD today."));
    }

    [Fact]
    public void ATrimmedSpan_UsesTheStrategyItsFullMatchChose()
    {
        // The condition holds for "0187 USD" and not for "USD". Made from the full match, the replacement would put
        // back the end of the phone number.
        var policy = CreatePolicy();
        policy.Identifiers.Currency = new Currency
        {
            Strategies = new List<CurrencyFilterStrategy>
            {
                new() { Strategy = AbstractFilterStrategy.Truncate, Condition = "token startswith \"0\"" }
            }
        };

        Assert.Equal("Call {{{REDACTED-phone-number}}} US* today.", Filter(policy, "Call 555-0187 USD today."));
    }

    [Fact]
    public void ATrimmedDate_UsesTheStrategyItsDateClassChose()
    {
        // TRUNCATE rather than REDACT shows that the deathdate strategy was chosen again for "/2/1990". Only the
        // window for date classes reads a cue across a line break.
        var policy = new PhileasPolicy
        {
            Name = "test",
            Identifiers = new Identifiers
            {
                CustomIdentifiers = new List<Identifier> { new() { Pattern = "Ref: 1" } },
                Date = new Date
                {
                    Strategies = new List<DateFilterStrategy>
                    {
                        new() { Strategy = AbstractFilterStrategy.Truncate, Condition = "token is \"deathdate\"" },
                        new() { Strategy = AbstractFilterStrategy.Redact }
                    }
                }
            }
        };

        Assert.Equal("Passed\naway {{{REDACTED-identifier}}}/2/1***",
            Filter(policy, "Passed\naway Ref: 1/2/1990"));
    }

    [Theory]
    [InlineData("0187 usd")]
    [InlineData("usd")]
    public void ATrimmedSpan_IsIgnoredByItsTextOrItsFullMatch(string term)
    {
        var policy = CreatePolicy();
        policy.Ignored.Add(new Ignored { Terms = new List<string> { term } });

        Assert.Equal("Call {{{REDACTED-phone-number}}} USD today.", Filter(policy, "Call 555-0187 USD today."));
    }

    [Theory]
    [InlineData("^[0-9]{4} USD$")]
    [InlineData("^USD$")]
    public void ATrimmedSpan_IsIgnoredByAPatternForItsTextOrItsFullMatch(string pattern)
    {
        var policy = CreatePolicy();
        policy.IgnoredPatterns.Add(new IgnoredPattern { Pattern = pattern });

        Assert.Equal("Call {{{REDACTED-phone-number}}} USD today.", Filter(policy, "Call 555-0187 USD today."));
    }
}
