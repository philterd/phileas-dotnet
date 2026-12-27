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

using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Phileas.Policy;
using Phileas.Services;
using Xunit;
using PolicySchema = Phileas.Policy.PolicySchema;

namespace Phileas.Tests;

/// <summary>A policy that sets something the schema defines but this library does not read is refused (#340).</summary>
public class UnsupportedSettingsTests
{
    public static TheoryData<string, string> Policies => new()
    {
        { "/tabular", """{"tabular":{"sheets":[{"columns":[{"header":"Name","action":"redact","strategies":[{"strategy":"REDACT"}]}]}]}}""" },
        { "/config/csv", """{"config":{"csv":{"delimiter":";"}}}""" },
        { "/config/excel", """{"config":{"excel":{}}}""" },
        { "/config/word", """{"config":{"word":{"comments":"remove"}}}""" },
        { "/config/review/leftoverCheck", """{"config":{"review":{"leftoverCheck":{"mode":"always"}}}}""" },
        { "/config/review/leftoverCheck", """{"config":{"review":{"leftoverCheck":{"mode":"onRequest"}}}}""" },
        { "/identifiers/deaNumber", """{"identifiers":{"deaNumber":{}}}""" },
        { "/identifiers/deviceIdentifier", """{"identifiers":{"deviceIdentifier":{}}}""" },
        { "/identifiers/healthPlanMemberId", """{"identifiers":{"healthPlanMemberId":{}}}""" },
        { "/identifiers/mbi", """{"identifiers":{"mbi":{}}}""" },
        { "/identifiers/medicalRecordNumber", """{"identifiers":{"medicalRecordNumber":{}}}""" },
        { "/identifiers/npi", """{"identifiers":{"ssn":{},"npi":{}}}""" }
    };

    [Theory]
    [MemberData(nameof(Policies))]
    public void APolicyThatSetsOneIsRefusedWhenItLoads(string location, string json)
    {
        // Valid against the schema, so only this check stops it.
        Assert.Empty(PolicySchema.GetValidationErrors(json));

        foreach (var validate in new[] { true, false })
        {
            var e = Assert.Throws<PolicyValidationException>(() => PolicySerializer.DeserializeFromJson(json, validate));

            Assert.StartsWith($"{location}: {location.Split('/')[^1]} is not supported", Assert.Single(e.Errors));
        }
    }

    [Fact]
    public void EveryLocationIsTested()
        => Assert.Equal(UnsupportedSettings.Locations.Order(),
            Policies.Select(row => (string)row[0]).Distinct().Order());

    [Fact]
    public void EachSettingIsReportedAndItsValueIsNot()
    {
        var e = Assert.Throws<PolicyValidationException>(() => PolicySerializer.DeserializeFromJson(
            """{"Identifiers":{"NPI":{"ignored":["invented-value"]}},"tabular":{}}""", validate: false));

        Assert.Equal(["/tabular", "/identifiers/npi"], e.Errors.Select(error => error.Split(':')[0]));
        Assert.DoesNotContain("invented-value", e.Message);
    }

    [Theory]
    [InlineData("""{"config":{"review":{"leftoverCheck":{"mode":"off"}}}}""", true)]
    [InlineData("""{"config":{"review":{"leftoverCheck":{}}}}""", true)]
    [InlineData("""{"identifiers":{"npi":null},"tabular":null}""", false)]
    public void APolicyThatAsksForNothingStillLoads(string json, bool validate)
        => PolicySerializer.DeserializeFromJson(json, validate);

    [Fact]
    public void ANameThatIsNotASettingIsNotRefused()
    {
        var policy = PolicySerializer.DeserializeFromJson(
            """{"metadata":{"tabular":"x"},"identifiers":{"identifiers":[{"classification":"npi","pattern":"\\bNPI-[0-9]+\\b"}]}}""");

        Assert.Equal("{{{REDACTED-identifier}}} signed",
            new FilterService().Filter(policy, "ctx", 0, "NPI-12 signed").FilteredText);
    }

    [Fact]
    public void APhiSqlPolicyThatSetsOneIsRefused()
    {
        var e = Assert.Throws<PolicyValidationException>(
            () => Phileas.Policy.Policy.FromPhiSQL("POLICY p; REDACT NPI WITH REDACT;"));

        Assert.StartsWith("/identifiers/npi:", Assert.Single(e.Errors));
    }

    // Fails when a Philterd.PhiSql upgrade adds a setting that is neither read nor refused.
    [Fact]
    public void EverySchemaSettingIsReadOrRefused()
    {
        using var schema = JsonDocument.Parse(PolicySchema.GetSchema());
        var walk = new SchemaWalk(schema.RootElement);

        walk.Visit("", schema.RootElement, typeof(Phileas.Policy.Policy), 0);

        Assert.True(walk.Read > 1000, $"Only {walk.Read} settings were compared, so the comparison missed most of the schema.");
        Assert.Equal(UnsupportedSettings.Locations.Order(), walk.Unread.Order());
    }

    /// <summary>Compares the properties the schema defines with those of the classes a policy is bound to.</summary>
    private sealed class SchemaWalk(JsonElement root)
    {
        public int Read { get; private set; }

        public List<string> Unread { get; } = [];

        public void Visit(string path, JsonElement schema, Type type, int depth)
        {
            Assert.True(depth < 20, $"The schema is nested too deeply at {path}.");
            schema = Resolve(schema);
            type = Nullable.GetUnderlyingType(type) ?? type;

            if (schema.ValueKind != JsonValueKind.Object)
                return;

            if (type.IsGenericType)
            {
                // A list or a dictionary: compare what it holds.
                foreach (var keyword in new[] { "items", "additionalProperties" })
                    if (schema.TryGetProperty(keyword, out var held))
                        Visit(path + "/*", held, type.GetGenericArguments()[^1], depth + 1);
                return;
            }

            if (type.Assembly != typeof(Phileas.Policy.Policy).Assembly)
                return;

            var bound = type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Where(p => p.GetCustomAttribute<JsonIgnoreAttribute>() is null or { Condition: not JsonIgnoreCondition.Always })
                .GroupBy(p => p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? p.Name, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().PropertyType, StringComparer.OrdinalIgnoreCase);

            foreach (var (name, value) in Properties(schema))
            {
                if (!bound.TryGetValue(name, out var propertyType))
                {
                    Unread.Add($"{path}/{name}");
                    continue;
                }

                Read++;
                Visit($"{path}/{name}", value, propertyType, depth + 1);
            }
        }

        private Dictionary<string, JsonElement> Properties(JsonElement schema)
        {
            var found = new Dictionary<string, JsonElement>();
            Collect(schema);
            return found;

            void Collect(JsonElement part)
            {
                part = Resolve(part);
                if (part.ValueKind != JsonValueKind.Object)
                    return;

                if (part.TryGetProperty("properties", out var properties))
                    foreach (var property in properties.EnumerateObject())
                        if (property.Value.ValueKind != JsonValueKind.False)
                            found.TryAdd(property.Name, property.Value);

                foreach (var keyword in new[] { "allOf", "anyOf", "oneOf" })
                    if (part.TryGetProperty(keyword, out var parts))
                        foreach (var each in parts.EnumerateArray())
                            Collect(each);
            }
        }

        private JsonElement Resolve(JsonElement schema)
        {
            while (schema.ValueKind == JsonValueKind.Object && schema.TryGetProperty("$ref", out var reference))
                schema = reference.GetString()!.Split('/')[1..].Aggregate(root, (at, name) => at.GetProperty(name));

            return schema;
        }
    }
}
