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

namespace Phileas.Model;

/// <summary>
///     Where a cue word that a value was found after lies in the text, by character offsets. Mirrors the
///     Java <c>Cue</c>.
/// </summary>
/// <param name="Start">The offset of the cue word's first character.</param>
/// <param name="End">The offset after the cue word's last character, including punctuation that follows it.</param>
public readonly record struct Cue(int Start, int End)
{
    /// <summary>
    ///     Whether this cue word is nearer a value after both than another: it ends later, or, ending at the
    ///     same place, it starts earlier, so the longer of two cue words ending together is the nearer.
    /// </summary>
    /// <param name="other">The other cue word.</param>
    /// <returns><see langword="true" /> if this cue word is nearer.</returns>
    public bool IsNearerThan(Cue other) => End > other.End || (End == other.End && Start < other.Start);

    /// <summary>This cue word moved a given distance, as its span is when its offsets are made relative to other text.</summary>
    /// <param name="shift">The distance to move it.</param>
    /// <returns>The moved cue word.</returns>
    public Cue Shift(int shift) => new(Start + shift, End + shift);
}
