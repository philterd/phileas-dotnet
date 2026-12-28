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

using System.Text.Json;

namespace Phileas.Tests.Conformance;

/// <summary>The corpus cases this library does not pass yet, and the rules for comparing a run with them.</summary>
internal sealed class ConformanceBaseline
{
    private static readonly string[] Reasons = { "not-implemented", "divergent-behavior", "wontfix" };

    private ConformanceBaseline(string corpusVersion, IReadOnlyDictionary<string, string> knownFailures)
    {
        CorpusVersion = corpusVersion;
        KnownFailures = knownFailures;
    }

    public string CorpusVersion { get; }

    /// <summary>Each listed case's id, with its issue, or its reason when it has none.</summary>
    public IReadOnlyDictionary<string, string> KnownFailures { get; }

    public static ConformanceBaseline Read() =>
        Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Resources", "conformance-baseline.json")));

    public static ConformanceBaseline Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var known = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in document.RootElement.GetProperty("known_failures").EnumerateArray())
        {
            var id = entry.GetProperty("id").GetString()!;
            var reason = entry.TryGetProperty("reason", out var r) ? r.GetString() : null;
            var issue = entry.TryGetProperty("issue", out var i) ? i.GetString() : null;
            if (!Reasons.Contains(reason))
                throw new InvalidDataException($"{id}: unknown baseline reason '{reason}'.");
            if (reason != "wontfix" && string.IsNullOrWhiteSpace(issue))
                throw new InvalidDataException($"{id}: a {reason} baseline entry needs an issue.");
            if (!known.TryAdd(id, issue ?? reason!))
                throw new InvalidDataException($"{id} is listed twice in the baseline.");
        }

        return new ConformanceBaseline(document.RootElement.GetProperty("corpus_version").GetString()!, known);
    }

    /// <summary>Throws when the corpus is not the version the baseline was made for.</summary>
    public void CheckVersion(string corpusVersion)
    {
        if (corpusVersion != CorpusVersion)
            throw new InvalidDataException(
                $"The corpus is version {corpusVersion}, but conformance-baseline.json records {CorpusVersion}. " +
                "Update corpus_version with the pin.");
    }

    /// <summary>Returns what fails the build: nothing when the run matches the baseline.</summary>
    /// <param name="seen">The id of every case that ran.</param>
    /// <param name="failures">The cases that failed, each with what did not match.</param>
    public IReadOnlyList<string> Compare(IReadOnlySet<string> seen,
        IReadOnlyDictionary<string, IReadOnlyList<string>> failures)
    {
        var problems = new List<string>();
        foreach (var (id, details) in failures.Where(f => !KnownFailures.ContainsKey(f.Key)))
            problems.Add($"FAILS, not in the baseline: {id}\n      {string.Join("\n      ", details)}");
        foreach (var (id, issue) in KnownFailures)
            if (!seen.Contains(id))
                problems.Add($"In the baseline but not in the corpus (remove it): {id}");
            else if (!failures.ContainsKey(id))
                problems.Add($"PASSES but is in the baseline (remove it, and update {issue}): {id}");
        return problems;
    }
}
