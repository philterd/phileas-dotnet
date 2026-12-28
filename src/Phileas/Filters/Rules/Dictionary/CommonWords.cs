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

namespace Phileas.Filters.Rules.Dictionary;

/// <summary>
///     Common English words, which a fuzzy filter does not take as misspellings of the names in a bundled list, as
///     "Please" is of the city "Pease". Mirrors the Java <c>CommonWords</c>.
/// </summary>
internal static class CommonWords
{
    // Loaded the first time a near match needs it.
    private static readonly Lazy<HashSet<string>> Words = new(() => Load("common-words.txt"));

    /// <summary>The lines of a bundled word list in lowercase, without its comments.</summary>
    public static HashSet<string> Load(string fileName) => AbstractDictionaryFilter.ReadResourceLines(fileName)
        .Where(line => !line.StartsWith('#')).Select(line => line.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);

    /// <summary>Whether a lowercase word, with or without <c>'s</c>, is a common English word.</summary>
    public static bool Contains(string word)
    {
        var key = word.Replace('\u2019', '\'');
        return Words.Value.Contains(key.EndsWith("'s", StringComparison.Ordinal) ? key[..^2] : key);
    }
}
