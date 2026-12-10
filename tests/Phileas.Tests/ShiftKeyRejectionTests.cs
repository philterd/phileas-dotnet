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

public class ShiftKeyRejectionTests
{
    // Ignoring shiftKey shifted every date by zero days, which left the dates in the output.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void APolicyWithShiftKeyIsRefusedWhenItLoads(bool validate)
    {
        const string json = """
            { "identifiers": { "ssn": {}, "date": { "dateFilterStrategies": [{ "id": "dates", "strategy": "SHIFT",
              "shiftKey": { "filter": "ssn", "key": "secret-key", "minDays": 1, "maxDays": 365,
                            "whenMissing": "REDACT", "whenAmbiguous": "REDACT" } }] } } }
            """;

        var exception = Assert.Throws<PolicyValidationException>(
            () => PolicySerializer.DeserializeFromJson(json, validate));

        Assert.StartsWith("/identifiers/date/dateFilterStrategies/0 (id \"dates\"): shiftKey is not supported",
            Assert.Single(exception.Errors));
        Assert.DoesNotContain("secret-key", exception.Message);
    }

    [Fact]
    public void AShiftWithoutShiftKeyStillLoads()
    {
        PolicySerializer.DeserializeFromJson(
            """{ "identifiers": { "date": { "dateFilterStrategies": [{ "strategy": "SHIFT", "shiftDays": 3 }] } } }""");
    }
}
