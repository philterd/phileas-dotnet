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

using Phileas.Filters.Conditions;
using Phileas.Model;
using PhileasPolicy = Phileas.Policy.Policy;

namespace Phileas.Filters.Rules.Regex.RegexFilters;

/// <summary>
///     Regex-based filter that detects passport numbers in plain text. All but a nine-digit number need a passport
///     cue word before them, as in Phileas for Java. Unlike Java, it also finds other countries' numbers after one.
/// </summary>
public class PassportNumberFilter : RegexFilter
{
    /// <summary>
    ///     The cue words, which also raise a match's confidence; Phileas for Java's list. The joined forms are
    ///     keys in JSON, CSV, and logs.
    /// </summary>
    private static readonly HashSet<string> ContextualTerms = new()
    {
        "passport", "passports", "passport-number", "passport-no.", "passport_number", "passport_no",
        "passportnumber", "passportno"
    };

    // As in Java's CueWords.
    private const int MaxLabelLength = 1000;

    private static readonly CueWords PassportCueWords = new(ContextualTerms, null, true);

    // Older US passport books: a two-digit prefix, then four to eight letters and digits.
    private static readonly FilterPattern UsPrefix = Pattern(
        @"\b(?:0[1-9]|1[0-7]|2[01]|[345689]0)[A-Za-z0-9]{4,8}\b", 0.90, "US");

    // The US passport book issued since 2021, and the US passport card.
    private static readonly FilterPattern UsNextGeneration = Pattern(@"\b[A-Za-z][0-9]{8}\b", 0.90, "US");

    // US passport book number. Ambiguous with a bare SSN or driver's license number, so a lower confidence; it
    // edges out the driver's license nine-digit shape.
    private static readonly FilterPattern UsNumeric = Pattern(@"\b[0-9]{9}\b", 0.55, "US");

    // Other countries' numbers: six to nine capital letters and digits with at least one digit (ICAO Doc 9303), or
    // one or two letters and up to nine digits. See philterd/phileas-dotnet#274.
    private static readonly FilterPattern OtherCountries = Pattern(
        @"\b(?![0-9]{9}\b)(?:(?=[A-Z]*[0-9])[A-Z0-9]{6,9}|[A-Z]{1,2}[0-9]{8,9})\b", 0.75, null);

    private static readonly Analyzer PassportAnalyzer =
        new(ContextualTerms, UsPrefix, UsNextGeneration, UsNumeric, OtherCountries);

    /// <summary>
    ///     Initializes a new <see cref="PassportNumberFilter" /> with the given configuration.
    /// </summary>
    /// <param name="configuration">Runtime filter configuration.</param>
    public PassportNumberFilter(FilterConfiguration configuration) : base(FilterType.PassportNumber, configuration)
    {
    }

    /// <inheritdoc />
    public override Filtered Filter(PhileasPolicy policy, string context, int piece, string input)
    {
        var spans = FindSpans(policy, PassportAnalyzer, input, context, piece);
        spans = PostFilter(spans, input);
        spans = Span.DropOverlappingSpans(spans);
        return new Filtered(context, piece, spans);
    }

    // A US number that is the whole input, such as a CSV field, has no text around it to hold a cue word.
    private protected override bool Accepts(string input, int characterStart, int characterEnd,
        FilterPattern filterPattern) =>
        filterPattern == UsNumeric
        || (filterPattern != OtherCountries && IsWholeInput(input, characterStart, characterEnd))
        || (!FollowsLongRun(input, characterStart)
            && PassportCueWords.Precede(input, characterStart, WindowSize));

    // Whether the text joined to a value is too long to be a label. Without this, each value of a long
    // comma-separated list would read the list again.
    private static bool FollowsLongRun(string input, int position)
    {
        var start = position;
        while (start > 0 && !ConditionWindow.IsWhitespace(input[start - 1]))
            if (position - --start > MaxLabelLength)
                return true;

        return false;
    }

    private static bool IsWholeInput(string input, int start, int end) =>
        IsBlank(input.AsSpan(0, start)) && IsBlank(input.AsSpan(end));

    private static bool IsBlank(ReadOnlySpan<char> text)
    {
        foreach (var c in text)
            if (!ConditionWindow.IsWhitespace(c))
                return false;

        return true;
    }

    private static FilterPattern Pattern(string pattern, double confidence, string? classification)
    {
        var builder = new FilterPattern.Builder().WithPattern(pattern).WithInitialConfidence(confidence);
        return (classification == null ? builder : builder.WithClassification(classification)).Build();
    }
}
