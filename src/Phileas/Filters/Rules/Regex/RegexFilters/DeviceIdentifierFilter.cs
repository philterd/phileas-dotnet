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

using System.Text.RegularExpressions;
using Phileas.Model;

namespace Phileas.Filters.Rules.Regex.RegexFilters;

/// <summary>
///     Detects medical device identifiers. A GS1 UDI, such as <c>(01)00812345000016(17)270128(21)SN0042</c>, and a
///     HIBCC UDI, such as <c>+H123ABC01C</c>, are found by their check digit or character. A serial number is found
///     only after a cue word such as <c>S/N</c>. Mirrors the Java <c>DeviceIdentifierFilter</c>.
/// </summary>
public class DeviceIdentifierFilter : CueWordFilter
{
    // 4 to 20 letters, digits, and hyphens, with at least one digit.
    private const string DefaultPattern =
        "(?<![A-Za-z0-9-])(?=[A-Za-z0-9-]{0,19}[0-9])[A-Za-z0-9-]{4,20}(?![A-Za-z0-9-])";

    private static readonly string[] CueWordDefaults =
        ["serial number", "serial no.", "serial #", "S/N", "SN", "device ID"];

    // (01) and a GTIN, then any (11) or (17) date, and (10) lot or (21) serial of 1 to 20 characters.
    private const string Gs1 =
        @"(?<![A-Za-z0-9_)])\(01\)[0-9]{14}" +
        @"(?:\((?:11|17)\)[0-9]{6}|\((?:10|21)\)[A-Za-z0-9](?:[A-Za-z0-9\-./]{0,18}[A-Za-z0-9])?)*";

    // +, a four-character labeler code starting with a letter, the product number, a one-digit unit of measure, and
    // the check character.
    private const string Hibcc =
        @"(?<![A-Za-z0-9+])\+[A-Z][A-Z0-9]{3}[A-Z0-9]{1,18}[0-9][0-9A-Z\-.$/+%](?![A-Za-z0-9])";

    // The HIBCC character set, each character's value its position.
    private const string HibccCharacters = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ-. $/+%";

    private static readonly System.Text.RegularExpressions.Regex WholeGs1 = Whole(Gs1);
    private static readonly System.Text.RegularExpressions.Regex WholeHibcc = Whole(Hibcc);

    private readonly FilterPattern _gs1 = new FilterPattern.Builder().WithPattern(Gs1).WithInitialConfidence(0.90).Build();
    private readonly FilterPattern _hibcc =
        new FilterPattern.Builder().WithPattern(Hibcc).WithInitialConfidence(0.90).Build();

    /// <summary>Creates a device identifier filter.</summary>
    /// <param name="configuration">Runtime filter configuration.</param>
    /// <param name="patterns">Patterns that replace the serial number pattern, or <see langword="null" />.</param>
    /// <param name="cueWords">The policy's cue words, or <see langword="null" />.</param>
    /// <param name="defaultCueWords">Whether the default cue words are used along with the policy's.</param>
    /// <exception cref="ArgumentException">A pattern is invalid, or no serial number could follow a cue word.</exception>
    public DeviceIdentifierFilter(FilterConfiguration configuration, IReadOnlyList<string?>? patterns = null,
        IReadOnlyList<string?>? cueWords = null, bool defaultCueWords = true)
        : base(FilterType.DeviceIdentifier, configuration, CueWordDefaults, cueWords, defaultCueWords)
    {
        Analyzer = new Analyzer(
            new[] { _gs1, _hibcc }.Concat(ValuePatterns(configuration, DefaultPattern, patterns)).ToArray());
    }

    private protected override bool Accepts(string input, int characterStart, int characterEnd,
        FilterPattern filterPattern)
    {
        var value = input[characterStart..characterEnd];
        if (ReferenceEquals(filterPattern, _gs1)) return IsValidGtin(value[4..18]);
        if (ReferenceEquals(filterPattern, _hibcc)) return IsValidHibcc(value);
        return base.Accepts(input, characterStart, characterEnd, filterPattern);
    }

    // A UDI is found by its check digit or character, so it gives way to nothing.
    private protected override bool IsFoundByCueWord(Span span) => !IsUdi(span.Text);

    /// <summary>Whether a value is a GS1 or HIBCC UDI that passes its check.</summary>
    internal static bool IsUdi(string value) =>
        WholeGs1.IsMatch(value) ? IsValidGtin(value[4..18]) : WholeHibcc.IsMatch(value) && IsValidHibcc(value);

    /// <summary>Whether a 14-digit GTIN's last digit is its GS1 mod-10 check digit.</summary>
    internal static bool IsValidGtin(string gtin)
    {
        // From the right, the digits before the check digit are weighted 3, 1, 3, 1, and so on.
        var sum = 0;
        for (var i = 0; i < 13; i++)
            sum += (gtin[i] - '0') * (i % 2 == 0 ? 3 : 1);

        return (10 - sum % 10) % 10 == gtin[13] - '0';
    }

    /// <summary>Whether a HIBCC UDI's last character is the mod-43 check character of everything before it.</summary>
    internal static bool IsValidHibcc(string value) =>
        HibccCharacters[value[..^1].Sum(c => HibccCharacters.IndexOf(c)) % 43] == value[^1];

    private static System.Text.RegularExpressions.Regex Whole(string pattern) =>
        new(@"\A(?:" + pattern + @")\z", RegexOptions.None, RegexDefaults.MatchTimeout);
}
