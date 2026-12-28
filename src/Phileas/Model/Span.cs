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

namespace Phileas.Model;

/// <summary>
///     Represents a detected entity within a piece of text, including its character offsets,
///     filter type, replacement value, and associated metadata.
/// </summary>
public class Span
{
    /// <summary>Gets or sets the zero-based index of the first character of the detected entity.</summary>
    [JsonPropertyName("characterStart")]
    public int CharacterStart { get; set; }

    /// <summary>Gets or sets the zero-based exclusive index of the last character of the detected entity.</summary>
    [JsonPropertyName("characterEnd")]
    public int CharacterEnd { get; set; }

    /// <summary>Gets or sets the type of filter that produced this span.</summary>
    [JsonPropertyName("filterType")]
    public FilterType FilterType { get; set; }

    /// <summary>Gets or sets the context identifier associated with this span.</summary>
    [JsonPropertyName("context")]
    public string Context { get; set; } = string.Empty;

    /// <summary>Gets or sets an optional classification label for the detected entity (e.g. "PERSON").</summary>
    [JsonPropertyName("classification")]
    public string? Classification { get; set; }

    /// <summary>Gets or sets the confidence score of the detection, in the range [0, 1].</summary>
    [JsonPropertyName("confidence")]
    public double Confidence { get; set; }

    /// <summary>Gets or sets the original text of the detected entity.</summary>
    [JsonPropertyName("text")]
    public string Text { get; set; } = string.Empty;

    /// <summary>Gets or sets the replacement value that will be substituted for the detected entity.</summary>
    [JsonPropertyName("replacement")]
    public string Replacement { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional cryptographic salt applied to the replacement.</summary>
    [JsonPropertyName("salt")]
    public string Salt { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether this entity was explicitly ignored by the policy.</summary>
    [JsonPropertyName("ignored")]
    public bool Ignored { get; set; }

    /// <summary>Gets or sets a value indicating whether the replacement strategy was applied.</summary>
    [JsonPropertyName("applied")]
    public bool Applied { get; set; }

    /// <summary>Gets or sets the priority of the filter that produced this span.</summary>
    [JsonPropertyName("priority")]
    public int Priority { get; set; }

    /// <summary>Gets or sets the regex pattern name that matched this span. Not serialized.</summary>
    [JsonIgnore]
    public string? Pattern { get; set; }

    /// <summary>Gets or sets the surrounding words (context window) for the matched token. Not serialized.</summary>
    [JsonIgnore]
    public string[]? Window { get; set; }

    /// <summary>
    ///     Gets or sets a value indicating whether this span is always treated as valid regardless of confidence. Not
    ///     serialized.
    /// </summary>
    [JsonIgnore]
    public bool AlwaysValid { get; set; }

    /// <summary>Gets or sets the 1-based page number this span was found on (PDF documents). Not serialized.</summary>
    [JsonIgnore]
    public int PageNumber { get; set; }

    /// <summary>Gets or sets the lower-left X coordinate of the span's bounding box in PDF user space. Not serialized.</summary>
    [JsonIgnore]
    public double LowerLeftX { get; set; }

    /// <summary>Gets or sets the lower-left Y coordinate of the span's bounding box in PDF user space. Not serialized.</summary>
    [JsonIgnore]
    public double LowerLeftY { get; set; }

    /// <summary>Gets or sets the upper-right X coordinate of the span's bounding box in PDF user space. Not serialized.</summary>
    [JsonIgnore]
    public double UpperRightX { get; set; }

    /// <summary>Gets or sets the upper-right Y coordinate of the span's bounding box in PDF user space. Not serialized.</summary>
    [JsonIgnore]
    public double UpperRightY { get; set; }

    /// <summary>
    ///     Gets or sets the direction the span's text runs on the page as displayed (PDF documents), in degrees
    ///     counterclockwise: 0 for upright text, 90 for text running up the page, 180 for upside-down text, and 270 for
    ///     text running down it. Not serialized.
    /// </summary>
    [JsonIgnore]
    public int TextDirection { get; set; }

    /// <summary>
    ///     Gets or sets the redaction-bar color for this span, taken from the strategy that redacted it. When
    ///     <see langword="null" /> the renderer falls back to the policy-wide PDF redaction color. Not serialized.
    /// </summary>
    [JsonIgnore]
    public string? Color { get; set; }

    /// <summary>
    ///     Gets or sets what makes this span's replacement for a token, as the filter that found the span would, or
    ///     <see langword="null" /> when the filter set none. Used when overlap resolution trims the span. Not serialized.
    /// </summary>
    [JsonIgnore]
    public Func<string, Replacement?>? Replacer { get; set; }

    /// <summary>
    ///     Gets or sets what the span's filter matched, when overlap resolution trimmed the span to less than that;
    ///     otherwise <see langword="null" />. Not serialized.
    /// </summary>
    [JsonIgnore]
    public string? MatchedText { get; set; }

    /// <summary>
    ///     Gets or sets the cue word the span's value was found after, or <see langword="null" /> if it was
    ///     not found by a cue word. When overlaps are resolved, a span of another filter found after a
    ///     nearer cue word takes priority over this one. Not serialized.
    /// </summary>
    [JsonIgnore]
    public Cue? Cue { get; set; }

    // What found the cue word, when the filter type does not tell it apart: two custom identifiers share
    // a type, so each sets itself here and their spans are compared by their cue words as spans of
    // different types are. Null uses the span's filter type.
    internal object? CueSource { get; set; }

    // Which of the policy's filters found the span, by its position: two filters can share a type.
    internal int FilterIndex { get; set; }

    // The types this span gives way to when one covers all of it, or null for none. Set on a value found by a cue word.
    internal IReadOnlySet<FilterType>? OutrankedBy { get; set; }

    /// <summary>
    ///     Creates a new <see cref="Span" /> with the specified values.
    /// </summary>
    /// <param name="characterStart">Zero-based start index of the entity in the input text.</param>
    /// <param name="characterEnd">Zero-based exclusive end index of the entity in the input text.</param>
    /// <param name="filterType">The type of filter that detected this entity.</param>
    /// <param name="context">The context identifier.</param>
    /// <param name="confidence">Confidence score in the range [0, 1].</param>
    /// <param name="text">The original matched text.</param>
    /// <param name="replacement">The replacement value.</param>
    /// <param name="salt">Optional cryptographic salt.</param>
    /// <param name="ignored">Whether the entity was explicitly ignored.</param>
    /// <param name="applied">Whether the replacement was applied.</param>
    /// <param name="window">Surrounding context words.</param>
    /// <param name="priority">Priority of the producing filter.</param>
    /// <param name="color">Optional PDF/image redaction-bar color from the redacting strategy.</param>
    /// <returns>A fully initialized <see cref="Span" />.</returns>
    public static Span Make(
        int characterStart,
        int characterEnd,
        FilterType filterType,
        string context,
        double confidence,
        string text,
        string replacement,
        string salt,
        bool ignored,
        bool applied,
        string[]? window,
        int priority,
        string? color = null)
    {
        return new Span
        {
            CharacterStart = characterStart,
            CharacterEnd = characterEnd,
            FilterType = filterType,
            Context = context,
            Confidence = confidence,
            Text = text,
            Replacement = replacement,
            Salt = salt,
            Ignored = ignored,
            Applied = applied,
            Window = window,
            Priority = priority,
            Color = color
        };
    }

    /// <summary>Returns a deep copy of this span.</summary>
    public Span Copy()
    {
        return new Span
        {
            CharacterStart = CharacterStart,
            CharacterEnd = CharacterEnd,
            FilterType = FilterType,
            Context = Context,
            Classification = Classification,
            Confidence = Confidence,
            Text = Text,
            Replacement = Replacement,
            Salt = Salt,
            Ignored = Ignored,
            Applied = Applied,
            Priority = Priority,
            Pattern = Pattern,
            Window = Window,
            AlwaysValid = AlwaysValid,
            PageNumber = PageNumber,
            LowerLeftX = LowerLeftX,
            LowerLeftY = LowerLeftY,
            UpperRightX = UpperRightX,
            UpperRightY = UpperRightY,
            TextDirection = TextDirection,
            Color = Color,
            Replacer = Replacer,
            MatchedText = MatchedText,
            Cue = Cue,
            CueSource = CueSource,
            FilterIndex = FilterIndex,
            OutrankedBy = OutrankedBy
        };
    }

    /// <summary>
    ///     Makes this span's replacement again from its current text, after overlap resolution trimmed it, so the
    ///     replacement holds none of the text another span covers. The replacement is kept if the span was not
    ///     trimmed or its filter set no <see cref="Replacer" />, so the text the span covers is still replaced. The
    ///     filters' replacers choose the strategy by the full match, so a condition on the token still holds. See philterd/phileas#503.
    /// </summary>
    public void ReplaceTrimmedText()
    {
        if (MatchedText != null)
            RemakeReplacement();
    }

    /// <summary>
    ///     Makes this span's replacement again from its current text. The replacement is kept if the filter set no
    ///     <see cref="Replacer" />.
    /// </summary>
    internal void RemakeReplacement()
    {
        if (Replacer == null)
            return;

        var remade = Replacer(Text);

        if (remade is { Applied: true })
        {
            Replacement = remade.Value;
            Salt = remade.Salt;
            Color = remade.Color;
        }
    }

    /// <summary>Returns copies of <paramref name="spans" /> with their character offsets shifted by <paramref name="offset" />.</summary>
    public static IList<Span> ShiftSpans(int offset, IEnumerable<Span> spans)
    {
        var shifted = new List<Span>();
        foreach (var span in spans)
        {
            var copy = span.Copy();
            copy.CharacterStart += offset;
            copy.CharacterEnd += offset;
            copy.Cue = span.Cue?.Shift(offset);
            shifted.Add(copy);
        }

        return shifted;
    }

    /// <summary>
    ///     Determines whether a span with the given character offsets already exists in the provided list.
    /// </summary>
    /// <param name="characterStart">Start offset to check.</param>
    /// <param name="characterEnd">Exclusive end offset to check.</param>
    /// <param name="spans">The list of spans to search.</param>
    /// <returns><see langword="true" /> if a matching span already exists; otherwise <see langword="false" />.</returns>
    public static bool DoesSpanExist(int characterStart, int characterEnd, IList<Span> spans)
    {
        return spans.Any(s => s.CharacterStart == characterStart && s.CharacterEnd == characterEnd);
    }

    /// <summary>
    ///     Removes overlapping spans from the list, keeping the span with the highest confidence
    ///     when two spans cover overlapping character ranges.
    ///     The returned list is ordered by <see cref="CharacterStart" />.
    /// </summary>
    /// <param name="spans">The unfiltered collection of spans, potentially containing overlaps.</param>
    /// <returns>A new list of non-overlapping spans ordered by character position.</returns>
    public static IList<Span> DropOverlappingSpans(IList<Span> spans)
    {
        // Rank by length (longest first), then confidence, then priority, then start position, and
        // greedily keep each span that does not overlap an already-kept span. The end is exclusive, so
        // two spans that abut share no character and are both kept, as in Phileas for Java
        // (philterd/phileas#343); dropping one left its text unredacted.
        var ranked = spans
            .OrderByDescending(s => s.CharacterEnd - s.CharacterStart)
            .ThenByDescending(s => s.Confidence)
            .ThenByDescending(s => s.Priority)
            .ThenBy(s => s.CharacterStart)
            .ToList();

        var result = new List<Span>();

        foreach (var span in ranked)
        {
            var overlaps = result.Any(existing =>
                span.CharacterStart < existing.CharacterEnd &&
                existing.CharacterStart < span.CharacterEnd);

            if (!overlaps)
                result.Add(span);
        }

        return result.OrderBy(s => s.CharacterStart).ToList();
    }

    /// <summary>
    ///     Resolves overlapping spans so that no text covered by a span of one filter is left in the output
    ///     because a span of another filter overlaps part of it. Spans are first resolved as by
    ///     <see cref="DropOverlappingSpans" />. A dropped span that partly overlaps a kept span of another
    ///     filter is then restored: the earlier of the two stays whole and the later is trimmed to the text
    ///     the earlier does not cover. A span that is ignored or not applied changes no text, so it covers
    ///     nothing here, and is kept only where it overlaps no other span. The given list and spans are not
    ///     modified. See philterd/phileas#495.
    /// </summary>
    /// <param name="spans">The spans, potentially containing overlaps.</param>
    /// <param name="input">The text the span offsets refer to.</param>
    /// <returns>A new list of non-overlapping spans ordered by character position.</returns>
    public static IList<Span> ResolveOverlappingSpans(IList<Span> spans, string input)
    {
        spans = DropYieldingSpans(spans);
        var kept = DropOverlappingSpans(spans);

        if (kept.Count == spans.Count)
            return kept;

        var keptSpans = new HashSet<Span>(kept, ReferenceEqualityComparer.Instance);

        // The earlier of two candidates stays whole, so sort by start, and the longer first at the same start.
        var candidates = spans
            .Where(span => ChangesText(span) && (keptSpans.Contains(span) || PartlyOverlapsAnotherFilter(span, kept)))
            .OrderBy(span => span.CharacterStart)
            .ThenByDescending(span => span.CharacterEnd)
            .ToList();

        var resolved = new List<Span>();
        var coveredTo = 0;

        foreach (var candidate in candidates)
        {
            if (candidate.CharacterEnd <= coveredTo)
                continue;

            if (candidate.CharacterStart >= coveredTo)
            {
                resolved.Add(candidate);
                coveredTo = candidate.CharacterEnd;
                continue;
            }

            var trimmed = TrimStart(candidate, coveredTo, input);
            if (trimmed != null)
            {
                resolved.Add(trimmed);
                coveredTo = candidate.CharacterEnd;
            }
        }

        foreach (var span in kept)
        {
            if (!ChangesText(span) && !resolved.Any(other => Overlaps(span, other)))
                resolved.Add(span);
        }

        return resolved.OrderBy(s => s.CharacterStart).ToList();
    }

    // The spans without those covered whole by a span of a type that outranks them, or that overlap a span of another
    // filter found after a nearer cue word, as in Phileas for Java. A span that changes no text does not outrank
    // one of another filter, as in the rest of the resolution. The given list is not modified.
    internal static IList<Span> DropYieldingSpans(IList<Span> spans)
    {
        if (spans.All(span => span.Cue == null && span.OutrankedBy == null))
            return spans;

        return spans.Where(span => !Yields(span, spans)).ToList();
    }

    // Whether a span gives way to another. The nearer cue word decides first, so that two spans do not give way to
    // each other and leave the value in the text.
    private static bool Yields(Span span, IList<Span> spans) =>
        (span.Cue != null || span.OutrankedBy != null) && spans.Any(other =>
            !ReferenceEquals(other, span) && ChangesText(other) && Overlaps(span, other)
            && (HasNearerCue(other, span)
                || (span.OutrankedBy?.Contains(other.FilterType) == true && Covers(other, span)
                                                                         && !HasNearerCue(span, other))));

    private static bool Covers(Span span, Span other) =>
        span.CharacterStart <= other.CharacterStart && span.CharacterEnd >= other.CharacterEnd;

    // Whether a span of another filter was found after a cue word nearer than the given span's.
    private static bool HasNearerCue(Span other, Span span) =>
        span.Cue != null && other.Cue != null
        && !Equals(other.CueSource ?? other.FilterType, span.CueSource ?? span.FilterType)
        && other.Cue.Value.IsNearerThan(span.Cue.Value);

    private static bool ChangesText(Span span)
    {
        return span.Applied && !span.Ignored;
    }

    private static bool Overlaps(Span span1, Span span2)
    {
        return span1.CharacterStart < span2.CharacterEnd && span2.CharacterStart < span1.CharacterEnd;
    }

    // Whether the span overlaps part of a kept span of another filter and lies inside no kept span.
    private static bool PartlyOverlapsAnotherFilter(Span span, IList<Span> kept)
    {
        var partlyOverlaps = false;

        foreach (var other in kept)
        {
            if (ReferenceEquals(span, other) || !Overlaps(span, other))
                continue;

            if (span.CharacterStart >= other.CharacterStart && span.CharacterEnd <= other.CharacterEnd)
                return false;

            if (span.FilterType != other.FilterType)
                partlyOverlaps = true;
        }

        return partlyOverlaps;
    }

    // A copy of the span starting at the first non-whitespace character at or after start, or null if what is
    // left has no letter or digit to redact.
    private static Span? TrimStart(Span span, int start, string input)
    {
        var trimmedStart = start;
        while (trimmedStart < span.CharacterEnd && char.IsWhiteSpace(input[trimmedStart]))
            trimmedStart++;

        var text = input[trimmedStart..span.CharacterEnd];
        if (!text.Any(char.IsLetterOrDigit))
            return null;

        var trimmed = span.Copy();
        trimmed.CharacterStart = trimmedStart;
        trimmed.Text = text;
        trimmed.MatchedText = span.MatchedText ?? span.Text;

        return trimmed;
    }

    /// <summary>
    ///     Determines whether <paramref name="span2" /> directly follows <paramref name="span1" /> in
    ///     <paramref name="text" />, separated only by whitespace or a comma.
    /// </summary>
    public static bool AreSpansAdjacent(Span span1, Span span2, string text)
    {
        if (span1.CharacterStart > span2.CharacterStart) return false;

        if (span1.CharacterEnd == span1.CharacterStart + 1) return true;

        var separators = text[span1.CharacterEnd..(span2.CharacterStart - 1)];
        return separators.All(char.IsWhiteSpace) || separators.Trim() == ",";
    }

    /// <summary>
    ///     Returns the spans in <paramref name="spans" /> that cover the same range as
    ///     <paramref name="span" /> with the same confidence but a different filter type.
    /// </summary>
    public static IList<Span> GetIdenticalSpans(Span span, IList<Span> spans)
    {
        return spans.Where(candidate =>
                candidate.CharacterStart == span.CharacterStart
                && candidate.CharacterEnd == span.CharacterEnd
                && candidate.FilterType != span.FilterType
                && Math.Abs(candidate.Confidence - span.Confidence) == 0)
            .ToList();
    }

    /// <summary>Returns the span that starts at <paramref name="index" />, or <see langword="null" />.</summary>
    public static Span? DoesIndexStartSpan(int index, IList<Span> spans)
    {
        return spans.FirstOrDefault(span => span.CharacterStart == index);
    }

    /// <summary>
    ///     Returns copies of every span except <paramref name="ignoreSpan" /> with their character
    ///     offsets shifted by <paramref name="offset" />.
    /// </summary>
    public static IList<Span> ShiftSpans(int offset, Span ignoreSpan, IEnumerable<Span> spans)
    {
        return ShiftSpans(offset, spans.Where(span => !ReferenceEquals(span, ignoreSpan)));
    }
}