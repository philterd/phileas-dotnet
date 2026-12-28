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
using Xunit;

namespace Phileas.Tests;

/// <summary>
///     The stateAbbreviation identifier is removed (#227, philterd/phisql#93). A policy that still sets it is refused,
///     with or without schema validation, as in Phileas for Java, rather than loading without it.
/// </summary>
public class StateAbbreviationRemovalTests
{
    [Theory]
    [InlineData("{\"identifiers\":{\"stateAbbreviation\":{}}}", true)]
    [InlineData("{\"identifiers\":{\"stateAbbreviation\":{}}}", false)]
    [InlineData("{\"identifiers\":{\"stateAbbreviation\":{\"enabled\":false}}}", false)]
    [InlineData("{\"identifiers\":{\"StateAbbreviation\":{}}}", false)]
    [InlineData("{\"identifiers\":{\"emailAddress\":{},\"stateAbbreviation\":{\"stateAbbreviationFilterStrategies\":[{\"strategy\":\"REDACT\"}]}}}", true)]
    public void APolicyThatSetsItIsRefusedWithTheMigration(string json, bool validate)
    {
        var e = Assert.Throws<PolicyValidationException>(() => PolicySerializer.DeserializeFromJson(json, validate));

        var error = Assert.Single(e.Errors);
        Assert.StartsWith("/identifiers/stateAbbreviation: the stateAbbreviation filter has been removed", error);
        Assert.Contains("use the state filter", error);
        Assert.Contains("custom identifier", error);
    }

    [Fact]
    public void ANullValueIsNotRefused()
    {
        // As in Java, an explicit null sets nothing.
        var policy = PolicySerializer.DeserializeFromJson("{\"identifiers\":{\"stateAbbreviation\":null}}",
            validate: false);

        Assert.False(policy.Identifiers.HasStateAbbreviation);
    }

    [Fact]
    public void APolicyWithoutItSerializesWithoutTheKey()
    {
        var json = PolicySerializer.SerializeToJson(PolicySerializer.DeserializeFromJson("{\"identifiers\":{\"ssn\":{}}}"));

        Assert.DoesNotContain("stateAbbreviation", json, StringComparison.OrdinalIgnoreCase);
    }
}
