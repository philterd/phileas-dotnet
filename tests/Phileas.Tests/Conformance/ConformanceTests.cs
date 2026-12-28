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
using Xunit;
using Xunit.Abstractions;

namespace Phileas.Tests.Conformance;

/// <summary>
///     Runs the phileas-conformance corpus, which Phileas for Java also runs, and compares the result with
///     Resources/conformance-baseline.json. Skipped unless it is asked for. See CONTRIBUTING.md.
/// </summary>
[Collection("Pdf")]
public class ConformanceTests
{
    private readonly ITestOutputHelper _output;

    public ConformanceTests(ITestOutputHelper output) => _output = output;

    [ConformanceFact]
    public async Task TheCorpusMatchesTheBaseline()
    {
        var root = await ConformanceCorpus.FindAsync();
        var version = (await File.ReadAllTextAsync(Path.Combine(root, "VERSION"))).Trim();
        var baseline = ConformanceBaseline.Read();
        baseline.CheckVersion(version);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var failures = new SortedDictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var path in Directory.GetFiles(Path.Combine(root, "cases"), "*.json", SearchOption.AllDirectories))
        {
            using var file = JsonDocument.Parse(await File.ReadAllTextAsync(path));
            foreach (var testCase in file.RootElement.GetProperty("cases").EnumerateArray())
            {
                var id = testCase.GetProperty("id").GetString()!;
                Assert.True(seen.Add(id), id + " appears twice in the corpus.");
                var policy = (testCase.TryGetProperty("policy", out var own) ? own : file.RootElement.GetProperty("policy"))
                    .GetString()!;
                var problems = ConformanceCase.Run(root, await File.ReadAllTextAsync(Path.Combine(root, policy)), testCase);
                if (problems.Count > 0)
                    failures.Add(id, problems);
            }
        }

        Assert.NotEmpty(seen);
        var known = failures.Where(f => baseline.KnownFailures.ContainsKey(f.Key)).ToList();
        _output.WriteLine($"Conformance: corpus {version} at {root}: {seen.Count} cases ran, " +
                          $"{seen.Count - failures.Count} passed, {baseline.KnownFailures.Count} are in the baseline.");
        foreach (var (id, problems) in known)
            _output.WriteLine($"  known failure: {id} ({baseline.KnownFailures[id]})\n      {string.Join("\n      ", problems)}");

        var errors = baseline.Compare(seen, failures);
        Assert.True(errors.Count == 0, $"{errors.Count} conformance problem(s):\n  {string.Join("\n  ", errors)}");
    }

    private sealed class ConformanceFactAttribute : FactAttribute
    {
        public ConformanceFactAttribute()
        {
            if (!ConformanceCorpus.IsRequested)
                Skip = "Runs only with PHILEAS_CONFORMANCE=1 or PHILEAS_CONFORMANCE_DIR set.";
        }
    }
}
