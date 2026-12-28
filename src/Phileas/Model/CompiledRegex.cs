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

using System.Runtime;
using System.Text.RegularExpressions;

namespace Phileas.Model;

/// <summary>Runs matches of patterns that may be built with <see cref="RegexOptions.Compiled" />.</summary>
internal static class CompiledRegex
{
    private const int MaxAttempts = 3;

    /// <summary>
    ///     Runs <paramref name="match" />, and runs it again if a compiled <paramref name="regex" /> times out while code
    ///     was being compiled. .NET compiles such a pattern during its first matches, and that time counts against the
    ///     match budget, so on a busy machine a pattern could time out before it had searched anything.
    /// </summary>
    /// <exception cref="RegexMatchTimeoutException">The match took longer than its budget.</exception>
    public static T Run<T>(Regex regex, Func<Regex, T> match)
    {
        for (var attempt = 1;; attempt++)
        {
            // Counted for the whole process: a thread can also wait while another compiles the same pattern.
            var compiled = JitInfo.GetCompiledMethodCount();
            try
            {
                return match(regex);
            }
            catch (RegexMatchTimeoutException) when (attempt < MaxAttempts
                                                     && regex.Options.HasFlag(RegexOptions.Compiled)
                                                     && JitInfo.GetCompiledMethodCount() != compiled)
            {
            }
        }
    }
}
