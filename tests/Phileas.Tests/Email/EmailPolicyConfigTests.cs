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

using System.Text.Json.Nodes;
using Phileas.Policy;
using Xunit;

namespace Phileas.Tests.Email;

/// <summary>Reading and writing <c>config.email</c> (philterd/phisql#87, philterd/phisql#94).</summary>
public class EmailPolicyConfigTests
{
    private static Policy.Policy Load(string email, bool validate = true) =>
        PolicySerializer.DeserializeFromJson("{\"identifiers\":{\"ssn\":{}},\"config\":{\"email\":" + email + "}}", validate);

    [Fact]
    public void DefaultsWhenThePolicyHasNoEmailSettings()
    {
        var email = PolicySerializer.DeserializeFromJson("{\"identifiers\":{\"ssn\":{}}}").Config.Email;

        Assert.True(email.Headers.RemoveTechnical);
        Assert.True(email.Headers.RemoveIdentity);
        Assert.False(email.Headers.RemoveDate);
        Assert.False(email.Headers.RemoveSubject);
        Assert.Equal(EmailAttachments.Remove, email.Attachments);
        Assert.Equal(EmailInlineImages.Remove, email.InlineImages);
    }

    [Fact]
    public void DefaultsEachSettingThePolicyLeavesOut()
    {
        var email = Load("{\"headers\":{\"removeDate\":true},\"attachments\":\"redact\"}").Config.Email;

        Assert.True(email.Headers.RemoveTechnical);
        Assert.True(email.Headers.RemoveIdentity);
        Assert.True(email.Headers.RemoveDate);
        Assert.False(email.Headers.RemoveSubject);
        Assert.Equal(EmailAttachments.Redact, email.Attachments);
        Assert.Equal(EmailInlineImages.Remove, email.InlineImages);
    }

    [Fact]
    public void RoundTripsEverySetting()
    {
        const string json = "{\"headers\":{\"removeTechnical\":false,\"removeIdentity\":false,\"removeDate\":true," +
                            "\"removeSubject\":true},\"attachments\":\"keep\",\"inlineImages\":\"keep\"}";

        var serialized = PolicySerializer.SerializeToJson(Load(json));
        var email = JsonNode.Parse(serialized)!["config"]!["email"]!;

        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(json), email), email.ToJsonString());
        Assert.True(PolicySchema.Validate(serialized), string.Join("\n", PolicySchema.GetValidationErrors(serialized)));

        var again = PolicySerializer.DeserializeFromJson(serialized).Config.Email;
        Assert.False(again.Headers.RemoveTechnical);
        Assert.True(again.Headers.RemoveSubject);
        Assert.Equal(EmailAttachments.Keep, again.Attachments);
        Assert.Equal(EmailInlineImages.Keep, again.InlineImages);
    }

    [Fact]
    public void ASerializedDefaultPolicyStillValidates()
    {
        var serialized = PolicySerializer.SerializeToJson(new Policy.Policy());
        Assert.Equal("remove", JsonNode.Parse(serialized)!["config"]!["email"]!["attachments"]!.GetValue<string>());
        Assert.True(PolicySchema.Validate(serialized), string.Join("\n", PolicySchema.GetValidationErrors(serialized)));
    }

    [Theory]
    [InlineData("{\"attachments\":\"strip\"}", "attachments")]
    [InlineData("{\"attachments\":\"Remove\"}", "attachments")]
    [InlineData("{\"attachments\":true}", "attachments")]
    [InlineData("{\"inlineImages\":\"redact\"}", "inlineImages")]
    [InlineData("{\"headers\":{\"removeTechnical\":\"yes\"}}", "removeTechnical")]
    [InlineData("{\"headers\":{\"removeCc\":true}}", "removeCc")]
    [InlineData("{\"headers\":true}", "headers")]
    [InlineData("{\"attachment\":\"keep\"}", "attachment")]
    [InlineData("\"remove\"", "email")]
    public void RefusesAnEmailSettingTheSchemaDoesNotAllowWhetherOrNotItIsValidated(string email, string named)
    {
        Assert.Throws<PolicyValidationException>(() => Load(email));

        var e = Assert.Throws<PolicyValidationException>(() => Load(email, validate: false));
        Assert.Contains(e.Errors, error => error.Contains(named, StringComparison.Ordinal));
    }

    [Fact]
    public void CompilesConfigureEmailFromPhiSql()
    {
        // The spec's email-release example (philterd/phisql spec/v1.3.0/examples).
        const string phisql = "POLICY email_release;\n"
                              + "REDACT EMAIL_ADDRESS, PHONE_NUMBER WITH REDACT;\n"
                              + "REDACT SSN WITH LAST_4;\n"
                              + "CONFIGURE EMAIL (\n"
                              + "  headers = (removeTechnical = TRUE, removeIdentity = TRUE, removeDate = TRUE, removeSubject = TRUE),\n"
                              + "  attachments = 'redact',\n"
                              + "  inlineImages = 'remove'\n"
                              + ");\n";

        var email = Policy.Policy.FromPhiSQL(phisql).Config.Email;

        Assert.True(email.Headers.RemoveTechnical);
        Assert.True(email.Headers.RemoveIdentity);
        Assert.True(email.Headers.RemoveDate);
        Assert.True(email.Headers.RemoveSubject);
        Assert.Equal(EmailAttachments.Redact, email.Attachments);
        Assert.Equal(EmailInlineImages.Remove, email.InlineImages);
    }
}
