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

using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json.Serialization;
using Phileas.Filters.Conditions;
using Phileas.Policy.Filters.Strategies;

namespace Phileas.Policy;

/// <summary>
///     Checks every strategy condition in a policy, so a condition that does not parse is rejected when the policy
///     is loaded rather than evaluated. See philterd/phileas-dotnet#143.
/// </summary>
public static class PolicyConditions
{
    // Reflection metadata per model type, read once: looking it up on every visit made a check of a policy with
    // every filter configured cost about 0.45 ms, paid on every Filter call.
    private static readonly ConcurrentDictionary<Type, (PropertyInfo Property, string Name)[]> Properties = new();

    /// <summary>
    ///     Returns one entry per strategy whose condition does not parse, as <c>location: reason</c>. The location is
    ///     the strategy's JSON path, followed by its <c>id</c> when it has one. The condition itself is never
    ///     included, since it can hold a value from the data being redacted.
    /// </summary>
    public static IReadOnlyList<string> GetErrors(Policy policy)
    {
        var errors = new List<string>();
        Walk<AbstractFilterStrategy>(policy, "", (strategy, path, _) =>
        {
            if (string.IsNullOrWhiteSpace(strategy.Condition) || GetError(strategy) is not { } reason) return;

            var id = string.IsNullOrEmpty(strategy.Id) ? "" : $" (id \"{strategy.Id}\")";
            errors.Add($"{path}{id}: the condition {reason}");
        });
        return errors;
    }

    /// <summary>Throws <see cref="PolicyValidationException" /> when any strategy condition does not parse.</summary>
    public static void Validate(Policy policy)
    {
        var errors = GetErrors(policy);
        if (errors.Count > 0)
            throw new PolicyValidationException(errors,
                "The policy has strategy conditions that do not parse, so they cannot be applied");
    }

    /// <summary>
    ///     Calls <paramref name="visit" /> with every strategy, or other <typeparamref name="T" />, under a policy object, its JSON path, and whether its
    ///     filter is enabled.
    /// </summary>
    internal static void Walk<T>(object? value, string path, Action<T, string, bool> visit, bool enabled = true)
        where T : class
    {
        switch (value)
        {
            case null or string:
                return;
            case T found:
                visit(found, path, enabled);
                return;
            case IDictionary:
                return;
            case IEnumerable items:
                var index = 0;
                foreach (var item in items)
                    Walk(item, $"{path}/{index++}", visit, enabled);
                return;
        }

        enabled = enabled && value is not Filters.AbstractPolicyFilter { Enabled: false };
        foreach (var (property, name) in Properties.GetOrAdd(value.GetType(), PropertiesOf))
            Walk(property.GetValue(value), $"{path}/{name}", visit, enabled);
    }

    private static string? GetError(AbstractFilterStrategy strategy)
    {
        if (ConditionParser.GetError(strategy.Condition!) is { } reason) return reason;

        var clauses = ConditionParser.Parse(strategy.Condition!);

        // Only an age is a number. Any other token would be compared as text, where "100" comes before "89".
        if (strategy is not AgeFilterStrategy && clauses.Any(c => c is { Field: "token", Number: not null }))
            return "compares 'token' with a number, which applies only to the age filter; to compare the token's text, "
                   + "write the value in double quotes";

        // Only a date can be a birth date or a death date.
        return strategy is not DateFilterStrategy
               && clauses.FirstOrDefault(c => c.DateClass != null) is { } clause
            ? $"uses 'token {clause.Operator}' with the class \"{clause.DateClass}\", which applies only to the date "
              + $"filter; to compare the token's text, use '{(clause.Operator == "is" ? "==" : "!=")}'"
            : null;
    }

    // Only the policy model holds strategies, so a type outside its namespace has nothing to walk. Value-typed
    // and string properties cannot hold a strategy either.
    private static (PropertyInfo, string)[] PropertiesOf(Type type)
    {
        if (type.Namespace == null || !type.Namespace.StartsWith("Phileas.Policy", StringComparison.Ordinal))
            return Array.Empty<(PropertyInfo, string)>();

        return type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.GetIndexParameters().Length == 0
                               && !property.PropertyType.IsValueType && property.PropertyType != typeof(string))
            .Select(property => (property,
                property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? property.Name))
            .ToArray();
    }
}
