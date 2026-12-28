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

using Phileas.Model;
using Phileas.Policy;
using Phileas.Services;
using Xunit;

namespace Phileas.Tests;

// #292: a custom identifier's type name is "id", whatever its classification, as in Phileas for Java.
public class IdentifierTypeNameTests
{
    private static TextFilterResult Filter(string options) =>
        new FilterService().Filter(PolicySerializer.DeserializeFromJson(
            $"{{\"hmac\":{{\"key\":\"test-key\"}},\"identifiers\":{{\"identifiers\":[{{\"pattern\":\"ACCT-\\\\d{{3}}\"{options}}}]}}}}"),
            "context", 0, "see ACCT-123 now");

    [Theory]
    [InlineData("")]
    [InlineData(",\"classification\":\"account\"")]
    [InlineData(",\"classification\":\"identifier\"")]
    public void TheTypeIsIdWhateverTheClassification(string options)
    {
        var result = Filter(options);

        Assert.Equal("see {{{REDACTED-id}}} now", result.FilteredText);
        var span = Assert.Single(result.Spans);
        Assert.Equal(FilterType.Identifier, span.FilterType);
        Assert.Equal("id", span.FilterType.GetFilterTypeName());
    }

    [Theory]
    [InlineData("REDACT", "\"redactionFormat\":\"[%t/%l]\"", "see [id/account] now")]
    [InlineData("REDACT", "\"redactionFormat\":\"{{{REDACTED-identifier}}}\"", "see {{{REDACTED-identifier}}} now")]
    [InlineData("HMAC_SHA256_REPLACE", "\"hmacFormat\":\"[%t/%l/%h]\"", "see [id/account/")]
    public void AFormatHasTheTypeAndTheClassification(string strategy, string format, string expected) =>
        Assert.StartsWith(expected, Filter(
            $",\"classification\":\"account\",\"identifierFilterStrategies\":[{{\"strategy\":\"{strategy}\",{format}}}]").FilteredText);
}
