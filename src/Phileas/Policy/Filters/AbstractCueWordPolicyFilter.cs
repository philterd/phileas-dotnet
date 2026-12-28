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

using System.Text.Json.Serialization;

namespace Phileas.Policy.Filters;

/// <summary>
///     Base policy configuration for a filter whose values count only after a cue word, such as a member ID after
///     <c>Member ID</c>. Mirrors the Java <c>AbstractCueWordFilter</c>.
/// </summary>
public abstract class AbstractCueWordPolicyFilter : AbstractPolicyFilter
{
    /// <summary>
    ///     Gets or sets regular expressions for the value. When set, they replace the filter's default pattern.
    /// </summary>
    [JsonPropertyName("patterns")]
    public List<string?>? Patterns { get; set; }

    /// <summary>
    ///     Gets or sets cue words, added to the filter's default cue words unless <see cref="DefaultCueWords" /> is
    ///     <see langword="false" />. A cue word matches case-insensitively as a whole word, a multi-word cue word as a
    ///     phrase, within <see cref="AbstractPolicyFilter.WindowSize" /> tokens before the value.
    /// </summary>
    [JsonPropertyName("cueWords")]
    public List<string?>? CueWords { get; set; }

    /// <summary>
    ///     Gets or sets whether the filter's default cue words are used along with <see cref="CueWords" />. Defaults to
    ///     <see langword="true" />. <see langword="false" /> needs at least one cue word.
    /// </summary>
    [JsonPropertyName("defaultCueWords")]
    public bool DefaultCueWords { get; set; } = true;
}
