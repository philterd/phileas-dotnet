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
using System.Text.RegularExpressions;
using Phileas.Model;

namespace Phileas.Filters.Rules.Regex;

/// <summary>
///     Base for a filter whose values count only after a cue word. Mirrors the Java <c>CueWordFilter</c>.
/// </summary>
public abstract class CueWordFilter : RegexFilter
{
    // The types a value found by a cue word gives way to when one covers the whole value. Each is validated by its
    // format, so it is the better reading. One inside the value does not outrank it, which would leave part of the
    // value in the text. Java's list also has MBI and NPI, which this library does not detect yet (#218).
    internal static readonly IReadOnlySet<FilterType> OutrankedBy =
        new HashSet<FilterType> { FilterType.Ssn, FilterType.PhoneNumber, FilterType.Date };

    // What joins two values of a list: spaces, a comma or semicolon, "and", "or", or "&". Whitespace is Java's \s.
    private static readonly System.Text.RegularExpressions.Regex ListSeparator = new(
        @"\A[ \t\n\v\f\r]*(?:[,;][ \t\n\v\f\r]*)?(?:(?:and|or)[ \t\n\v\f\r]+|&[ \t\n\v\f\r]*)?\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexDefaults.MatchTimeout);

    private readonly CueWords _cueWords;

    /// <summary>Initializes the filter with its default cue words and the policy's.</summary>
    /// <param name="filterType">The entity type handled by this filter.</param>
    /// <param name="configuration">Runtime filter configuration.</param>
    /// <param name="defaults">The filter's default cue words.</param>
    /// <param name="cueWords">The policy's cue words, or <see langword="null" />.</param>
    /// <param name="defaultCueWords">Whether the default cue words are used along with the policy's.</param>
    /// <exception cref="ArgumentException">The default cue words are off and the policy has none.</exception>
    private protected CueWordFilter(FilterType filterType, FilterConfiguration configuration,
        IEnumerable<string> defaults, IReadOnlyList<string?>? cueWords, bool defaultCueWords)
        : base(filterType, configuration)
    {
        if (!defaultCueWords && cueWords?.Any(cueWord => !string.IsNullOrWhiteSpace(cueWord)) != true)
            throw new ArgumentException("The " + filterType.GetFilterTypeName() + " filter sets defaultCueWords to "
                                        + "false with no cueWords, so no value could follow a cue word.");

        _cueWords = new CueWords(defaults, cueWords, defaultCueWords);
    }

    /// <inheritdoc />
    public override Filtered Filter(Phileas.Policy.Policy policy, string context, int piece, string input)
    {
        var spans = FindSpans(policy, Analyzer!, input, context, piece);

        foreach (var span in spans.Where(IsFoundByCueWord))
        {
            span.OutrankedBy = OutrankedBy;
            span.Cue = _cueWords.Nearest(input, span.CharacterStart, WindowSize);
        }

        // The policy's patterns may overlap one another.
        spans = OneShapePerList(Span.DropOverlappingSpans(spans).OrderBy(span => span.CharacterStart), input)
            .Where(span => !span.Ignored).ToList();
        return new Filtered(context, piece, PostFilter(spans, input));
    }

    private protected override bool Accepts(string input, int characterStart, int characterEnd,
        FilterPattern filterPattern) => _cueWords.Precede(input, characterStart, WindowSize);

    // A value left as it is still says what kind of value its cue word names.
    private protected override bool FindsUnchangedValues => true;

    /// <summary>Whether a span was found by a cue word rather than by a check of its own.</summary>
    private protected virtual bool IsFoundByCueWord(Span span) => true;

    // The policy's patterns, which replace the default, or the default.
    private protected static IEnumerable<FilterPattern> ValuePatterns(FilterConfiguration configuration,
        string defaultPattern, IReadOnlyList<string?>? patterns) =>
        (patterns == null || patterns.Count == 0 ? [defaultPattern] : patterns).Select(pattern =>
            new FilterPattern.Builder()
                .WithPattern(new System.Text.RegularExpressions.Regex(pattern ?? "", RegexOptions.None,
                    TimeSpan.FromMilliseconds(configuration.RegexTimeoutMs)))
                .WithInitialConfidence(0.90)
                .Build());

    // Drops a value joined in a list to the value kept before it, after the same cue word, when the two differ in
    // shape: a cue word names one kind of value, so in "Member ID ABC12345 and 778-899" the second is another kind. A
    // value after other words, such as a label of its own, is kept. See philterd/phileas#657.
    private static IList<Span> OneShapePerList(IEnumerable<Span> spans, string input)
    {
        var previous = new Dictionary<Cue, Span>();
        var kept = new List<Span>();

        foreach (var span in spans)
        {
            if (span.Cue is { } cue)
            {
                if (previous.TryGetValue(cue, out var before)
                    && Shape(before.Text) != Shape(span.Text)
                    && JoinsAList(input[before.CharacterEnd..span.CharacterStart]))
                    continue;

                previous[cue] = span;
            }

            kept.Add(span);
        }

        return kept;
    }

    // A gap that takes too long to check is not a separator, so the value after it is still found.
    private static bool JoinsAList(string gap)
    {
        try
        {
            return ListSeparator.IsMatch(gap);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    // A value's shape: each run of letters as A, each run of digits as 9, and other characters as they are, so
    // "MR4471902" is "A9" and "AB-1234" is "A-9".
    private static string Shape(string value)
    {
        var shape = new StringBuilder();
        foreach (var rune in value.EnumerateRunes())
        {
            var kind = Rune.IsLetter(rune) ? 'A' : Rune.IsDigit(rune) ? '9' : '\0';
            if (kind == '\0')
                shape.Append(rune);
            else if (shape.Length == 0 || shape[^1] != kind)
                shape.Append(kind);
        }

        return shape.ToString();
    }
}
