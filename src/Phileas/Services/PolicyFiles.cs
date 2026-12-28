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

using System.Text;
using Phileas.Policy;

namespace Phileas.Services;

/// <summary>Reads the lists of terms a policy names by file: one term per line, trimmed, blank lines skipped.</summary>
internal static class PolicyFiles
{
    // Invalid bytes are refused rather than replaced, since a term read wrongly would never be detected.
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    ///     Reads terms to detect. A file that cannot be read is an error, since skipping it would leave its
    ///     terms in the output.
    /// </summary>
    /// <param name="setting">Where the policy names the files, for the message.</param>
    /// <param name="files">The files.</param>
    /// <exception cref="PolicyValidationException">A file is missing or cannot be read.</exception>
    public static List<string> ReadTerms(string setting, IEnumerable<string> files)
    {
        var terms = new List<string>();
        foreach (var file in files)
            try
            {
                terms.AddRange(ReadLines(file, StrictUtf8));
            }
            catch (Exception ex) when (IsReadFailure(ex))
            {
                throw new PolicyValidationException([$"{setting}: '{file}': {ex.Message}"],
                    "The policy names a file that cannot be read");
            }

        return terms;
    }

    /// <summary>
    ///     Reads terms to ignore. A file that cannot be read is skipped, as in Phileas for Java, so its terms are
    ///     still redacted.
    /// </summary>
    public static List<string> ReadIgnoredTerms(IEnumerable<string> files)
    {
        var terms = new List<string>();
        foreach (var file in files)
            try
            {
                terms.AddRange(ReadLines(file, Encoding.UTF8));
            }
            catch (Exception ex) when (IsReadFailure(ex))
            {
                // Its terms are redacted, which is the safe direction to fail.
            }

        return terms;
    }

    private static IEnumerable<string> ReadLines(string file, Encoding encoding) =>
        File.ReadAllLines(file, encoding).Select(line => line.Trim()).Where(line => line.Length > 0);

    // ArgumentException covers an empty path and bytes that are not valid UTF-8.
    private static bool IsReadFailure(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;
}
