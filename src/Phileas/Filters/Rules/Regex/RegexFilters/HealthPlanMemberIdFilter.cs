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

namespace Phileas.Filters.Rules.Regex.RegexFilters;

/// <summary>
///     Detects health plan member IDs, which count only after a cue word such as <c>Member ID</c>. Mirrors the Java
///     <c>HealthPlanMemberIdFilter</c>.
/// </summary>
public class HealthPlanMemberIdFilter : CueWordFilter
{
    // 6 to 20 letters, digits, and hyphens, with at least one digit.
    private const string DefaultPattern =
        "(?<![A-Za-z0-9-])(?=[A-Za-z0-9-]{0,19}[0-9])[A-Za-z0-9-]{6,20}(?![A-Za-z0-9-])";

    private static readonly string[] CueWordDefaults =
    [
        "member ID", "member #", "member number", "subscriber ID", "subscriber #", "subscriber number",
        "beneficiary ID", "Medicaid ID", "insurance ID"
    ];

    /// <summary>Creates a health plan member ID filter.</summary>
    /// <param name="configuration">Runtime filter configuration.</param>
    /// <param name="patterns">Patterns that replace the default, or <see langword="null" />.</param>
    /// <param name="cueWords">The policy's cue words, or <see langword="null" />.</param>
    /// <param name="defaultCueWords">Whether the default cue words are used along with the policy's.</param>
    /// <exception cref="ArgumentException">A pattern is invalid, or no value could follow a cue word.</exception>
    public HealthPlanMemberIdFilter(FilterConfiguration configuration, IReadOnlyList<string?>? patterns = null,
        IReadOnlyList<string?>? cueWords = null, bool defaultCueWords = true)
        : base(FilterType.HealthPlanMemberId, configuration, CueWordDefaults, cueWords, defaultCueWords)
    {
        Analyzer = new Analyzer(ValuePatterns(configuration, DefaultPattern, patterns).ToArray());
    }
}
