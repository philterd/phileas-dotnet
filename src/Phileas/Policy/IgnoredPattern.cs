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
using System.Text.RegularExpressions;

namespace Phileas.Policy;

/// <summary>
///     Specifies a named regular-expression pattern; a detected value that matches it as a whole is not redacted.
/// </summary>
public class IgnoredPattern
{
    /// <summary>Gets or sets a human-readable name for this pattern.</summary>
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    /// <summary>
    ///     Gets or sets the regular expression string. The whole of a detected value must match it, as in
    ///     Phileas for Java, so <c>court</c> ignores only <c>court</c>, and <c>.*court.*</c> any value containing it.
    ///     <para>
    ///         Matching is case-sensitive, as the Java filter's <c>Pattern.compile</c> is. Write
    ///         <c>(?i)</c> at the start of the pattern for a case-insensitive match. The redaction
    ///         policy schema defines only <c>name</c> and <c>pattern</c> here and is
    ///         additionalProperties:false, so the <c>caseSensitive</c> this port used to accept made a
    ///         policy fail validation.
    ///     </para>
    /// </summary>
    [JsonPropertyName("pattern")]
    public string? Pattern { get; set; }

    /// <summary>Whether the whole of a value matches the pattern.</summary>
    /// <exception cref="RegexMatchTimeoutException">The match took longer than <paramref name="timeout" />.</exception>
    internal bool Matches(string value, TimeSpan timeout)
    {
        if (Pattern == null) return false;

        try
        {
            return Regex.IsMatch(value, @"\A(?:" + Pattern + @")\z", RegexOptions.None, timeout);
        }
        catch (RegexParseException)
        {
            // A comment at the end of a (?x) pattern runs to the end of its line, so the group closes on the next.
            return Regex.IsMatch(value, @"\A(?:" + Pattern + "\n" + @")\z", RegexOptions.None, timeout);
        }
    }
}
