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

using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Phileas.Model;
using Phileas.Policy;

namespace Phileas.Filters.Strategies.Rules;

/// <summary>
///     Runtime filter strategy for date expression detection. Supports all standard replacement strategies plus
///     <see cref="AbstractFilterStrategy.ShiftDate" />, which shifts the detected date by configured days, months,
///     and/or years while preserving the original date format.
/// </summary>
public class DateFilterStrategy : StandardFilterStrategy
{
    /// <summary>
    ///     The key of the context value that holds a context's random shift, in days. A detected token cannot
    ///     contain a NUL character, so the key cannot be a token. The same key as Phileas for Java.
    /// </summary>
    internal const string ContextShiftKey = "\0date-shift";

    /// <summary>The fewest days a random shift moves a date.</summary>
    internal const int MinRandomShiftDays = 30;

    /// <summary>The invariant culture with September abbreviated <c>Sept</c> rather than <c>Sep</c> (#184).</summary>
    private static readonly CultureInfo SeptCulture = CreateSeptCulture();

    /// <summary>Gets or sets the number of days to add, or subtract if negative, when shifting.</summary>
    public int ShiftDays { get; set; } = 0;

    /// <summary>Gets or sets the number of months to add, or subtract if negative, when shifting.</summary>
    public int ShiftMonths { get; set; } = 0;

    /// <summary>Gets or sets the number of years to add, or subtract if negative, when shifting.</summary>
    public int ShiftYears { get; set; } = 0;

    /// <summary>Gets or sets whether to shift by a random amount rather than the configured offsets.</summary>
    public bool ShiftRandom { get; set; } = false;

    /// <summary>Gets or sets whether a shifted date may land in the future.</summary>
    public bool FutureDates { get; set; } = false;

    /// <inheritdoc />
    public override Replacement GetReplacement(string context, string token, string[] window, double confidence,
        string? classification, FilterPattern? filterPattern, Crypto? crypto, Fpe? fpe)
    {
        // Both names reach here: SHIFT is what the policy schema and the PhiSQL compiler emit, and
        // SHIFT_DATE is what this port has always accepted.
        if (Is(ShiftDate) || Is(AbstractFilterStrategy.Shift))
        {
            var shifted = ShiftDateValue(context, token, filterPattern);

            // A detected date that cannot be parsed is still PHI, so it is redacted rather than
            // returned as it was. Returning the token left the value in the document, which is the
            // one outcome a date strategy must never produce. Matches the Java filter.
            return shifted == null
                ? new Replacement(GetRedactedToken(token, classification, FilterType.Date), string.Empty)
                : new Replacement(shifted, string.Empty, shifted != token);
        }

        if (Is(AbstractFilterStrategy.TruncateToYear))
        {
            var truncated = TruncateToYearValue(token, filterPattern, classification);
            return new Replacement(truncated, string.Empty, truncated != token);
        }

        if (Is(AbstractFilterStrategy.Relative))
        {
            var relative = RelativeValue(token, filterPattern, classification, FutureDates);
            return new Replacement(relative, string.Empty, relative != token);
        }

        // A name this build does not implement is a policy error rather than a reason to redact:
        // silently substituting redaction gave the policy author a destroyed date instead of the
        // year or the interval they asked for, with nothing to tell them. Mirrors the identifier
        // validators, which have always raised on a name they do not recognise.
        if (!IsKnownStrategy(Strategy))
            throw new ArgumentException(
                $"Unsupported date filter strategy '{Strategy}'. The date filter accepts: "
                + string.Join(", ", KnownStrategies) + ".");

        return GetStandardReplacement(context, token, window, confidence, classification, filterPattern, crypto, fpe,
            FilterType.Date);
    }

    /// <summary>The strategy names a date filter accepts, in the order they are documented.</summary>
    private static readonly string[] KnownStrategies =
    {
        Redact, RandomReplace, StaticReplace, CryptoReplace, FpeEncryptReplace, HashSha256Replace,
        HmacSha256Replace, Last4, Mask, Abbreviate, MapReplace, Same, Truncate,
        AbstractFilterStrategy.TruncateToYear, AbstractFilterStrategy.Shift, ShiftDate,
        AbstractFilterStrategy.Relative
    };

    /// <summary>Whether the configured strategy is <paramref name="name" />, ignoring case.</summary>
    private bool Is(string name)
    {
        return string.Equals(Strategy, name, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsKnownStrategy(string? strategy)
    {
        return string.IsNullOrEmpty(strategy)
               || KnownStrategies.Any(k => string.Equals(k, strategy, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    ///     Parses a detected date, preferring the format recorded on the pattern that matched it.
    ///     <para>
    ///         The format is what says which of the leading numbers is the day, so without it
    ///         <c>15/01/1990</c> is read month first, fails, and the date is lost. The month-name
    ///         patterns carry no format and fall back to the invariant culture, which reads them.
    ///     </para>
    /// </summary>
    /// <param name="token">The detected text.</param>
    /// <param name="filterPattern">The pattern that produced the match, or <see langword="null" />.</param>
    /// <param name="date">The parsed date.</param>
    /// <param name="format">
    ///     The format the date was parsed with, or <see langword="null" /> when the invariant culture
    ///     read it. Writing the date back with this format reproduces the original ordering,
    ///     separators and padding.
    /// </param>
    /// <returns><see langword="true" /> when the token parsed as a date.</returns>
    private static bool TryParseToken(string token, FilterPattern? filterPattern, out DateTime date,
        out string? format)
    {
        // Java writes the year as 'u' and .NET as 'y'; DateSpanValidator makes the same substitution.
        format = string.IsNullOrEmpty(filterPattern?.Format) ? null : filterPattern.Format.Replace('u', 'y');

        if (format != null && DateTime.TryParseExact(token, format, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out date))
            return true;

        format = null;
        if (DateTime.TryParse(token, CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
            return true;

        // The invariant culture does not read an ordinal day, as in 27th March, 1965 (#178).
        var withoutOrdinal = Regex.Replace(token, @"^(\d{1,2})(?:st|nd|rd|th)\b", "$1", RegexOptions.IgnoreCase,
            RegexDefaults.MatchTimeout);
        if (DateTime.TryParse(withoutOrdinal, CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
            return true;

        // The invariant culture does not read Sept either (#184).
        return DateTime.TryParse(withoutOrdinal, SeptCulture, DateTimeStyles.None, out date);
    }

    private static CultureInfo CreateSeptCulture()
    {
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        var abbreviatedMonths = (string[])culture.DateTimeFormat.AbbreviatedMonthNames.Clone();
        abbreviatedMonths[8] = "Sept";
        culture.DateTimeFormat.AbbreviatedMonthNames = abbreviatedMonths;
        culture.DateTimeFormat.AbbreviatedMonthGenitiveNames = abbreviatedMonths;
        return CultureInfo.ReadOnly(culture);
    }

    /// <summary>The English ordinal suffix for a day of the month: 1st, 2nd, 3rd, 4th, 11th, 21st.</summary>
    private static string OrdinalSuffix(int day)
    {
        if (day is >= 11 and <= 13) return "th";
        return (day % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" };
    }

    /// <summary>Replaces a parsed date with its year; an unparseable token falls back to redaction.</summary>
    private string TruncateToYearValue(string token, FilterPattern? filterPattern, string? classification)
    {
        return TryParseToken(token, filterPattern, out var date, out _)
            ? date.Year.ToString(CultureInfo.InvariantCulture)
            : GetRedactedToken(token, classification, FilterType.Date);
    }

    /// <summary>
    ///     Replaces a parsed date with a readable interval from today, matching the Java filter's
    ///     phrasing: <c>3 months ago</c>, or <c>2 years 1 months ago</c> once a year has passed. A date
    ///     ahead of today is phrased <c>in N months</c> when <c>futureDates</c> is on, and redacted when
    ///     it is off. An unparseable token falls back to redaction.
    /// </summary>
    private string RelativeValue(string token, FilterPattern? filterPattern, string? classification,
        bool futureDates)
    {
        if (!TryParseToken(token, filterPattern, out var date, out _))
            return GetRedactedToken(token, classification, FilterType.Date);

        var (years, months, days) = PeriodBetween(date.Date, DateTime.Today);

        if (years >= 0 && months >= 0 && days >= 0)
        {
            // Java rounds up to the next month from the fifteenth day onward.
            var wholeMonths = days >= 15 ? months + 1 : months;
            return years == 0
                ? $"{wholeMonths} months ago"
                : $"{years} years {wholeMonths} months ago";
        }

        if (!futureDates)
            return GetRedactedToken(token, classification, FilterType.Date);

        // The day rounding is not applied here, matching the Java filter: the remaining days of a
        // future period are negative, so its "fifteenth day" test never fires.
        var futureMonths = Math.Abs(months);
        var futureYears = Math.Abs(years);
        return futureYears == 0
            ? $"in {futureMonths} months"
            : $"in {futureYears} years {futureMonths} months";
    }

    /// <summary>
    ///     Decomposes the span between two dates into years, months and days, as Java's
    ///     <c>Period.between</c> does. All three carry the sign of the span.
    /// </summary>
    private static (int Years, int Months, int Days) PeriodBetween(DateTime from, DateTime to)
    {
        var years = to.Year - from.Year;
        var months = to.Month - from.Month;
        var days = to.Day - from.Day;

        if (from <= to)
        {
            if (days < 0)
            {
                months--;
                days += DateTime.DaysInMonth(to.AddMonths(-1).Year, to.AddMonths(-1).Month);
            }

            if (months < 0)
            {
                years--;
                months += 12;
            }
        }
        else
        {
            if (days > 0)
            {
                months++;
                days -= DateTime.DaysInMonth(from.AddMonths(-1).Year, from.AddMonths(-1).Month);
            }

            if (months > 0)
            {
                years++;
                months -= 12;
            }
        }

        return (years, months, days);
    }

    /// <summary>
    ///     The number of days a random shift moves <paramref name="date" />. With the CONTEXT replacement
    ///     scope the shift is drawn for the first date the context sees and kept in the context, so every
    ///     date in the context moves by the same number of days and keeps its order and the days between it
    ///     and the others. It is kept in days rather than months and years: adding a month moves January 30
    ///     and January 31 both to the end of February. With the DOCUMENT scope the same holds for the dates of
    ///     one document, whichever strategy shifts them. A strategy used on its own has neither, so each date gets
    ///     its own shift.
    /// </summary>
    private int RandomShiftDays(string context, DateTime date)
    {
        if (HasContextScope)
        {
            var days = ContextService!.ComputeValueIfAbsent(context, ContextShiftKey, FilterType.Date,
                () => DrawRandomShiftDays(date).ToString(CultureInfo.InvariantCulture));
            return int.Parse(days, NumberStyles.Integer, CultureInfo.InvariantCulture);
        }

        return Document?.GetOrDrawDateShiftDays(() => DrawRandomShiftDays(date)) ?? DrawRandomShiftDays(date);
    }

    /// <summary>
    ///     Draws a shift of one to twenty-nine days and one to eleven months forward and one or two years
    ///     back, and returns it in days. A draw that moves the date by fewer than
    ///     <see cref="MinRandomShiftDays" /> days is drawn again: the amounts can nearly cancel, and 29 days
    ///     and 11 months forward and a year back from February 28, 2021 leave it unchanged. Drawn with a
    ///     cryptographic generator, as Phileas for Java's <c>SecureRandom</c>, since the shift is what hides the
    ///     real dates.
    /// </summary>
    private static int DrawRandomShiftDays(DateTime date)
    {
        int days;
        do
        {
            var shifted = date.AddDays(RandomNumberGenerator.GetInt32(1, 30))
                .AddMonths(RandomNumberGenerator.GetInt32(1, 12))
                .AddYears(-RandomNumberGenerator.GetInt32(1, 3));
            days = (shifted - date).Days;
        } while (Math.Abs(days) < MinRandomShiftDays);

        return days;
    }

    /// <summary>
    ///     Shifts a detected date, preserving how it was written. Returns <see langword="null" /> when
    ///     the token cannot be parsed, which the caller turns into a redaction.
    /// </summary>
    private string? ShiftDateValue(string context, string token, FilterPattern? filterPattern)
    {
        if (!TryParseToken(token, filterPattern, out var date, out var format))
            return null;

        var original = date;
        var randomDays = ShiftRandom ? RandomShiftDays(context, original) : 0;

        // direction is 1 to apply the shift and -1 to apply it backwards.
        DateTime Shifted(int direction) => ShiftRandom
            ? original.AddDays(direction * randomDays)
            : original.AddDays(direction * ShiftDays).AddMonths(direction * ShiftMonths)
                .AddYears(direction * ShiftYears);

        date = Shifted(1);

        // A date that was in the past must stay there unless the policy allows otherwise, so the shift
        // is applied in the opposite direction rather than dropped: the magnitude the policy asked for
        // is preserved either way.
        if (!FutureDates && date > DateTime.Today && original <= DateTime.Today)
            date = Shifted(-1);

        // Written back with the format it was read with, so the ordering, separators and padding of
        // the original are reproduced exactly. Every numeric pattern carries a format, so the branches
        // below are the no-format path: the month-name patterns, and a caller that supplies no pattern.
        if (format != null)
            return date.ToString(format, CultureInfo.InvariantCulture);

        // Year-first numeric format: YYYY-MM-DD, YYYY/MM/DD, YYYY.MM.DD. Checked first because the
        // month-first pattern below would otherwise have to be read to see that it cannot match.
        var yearFirstMatch = Regex.Match(token, @"^\d{4}([\/\-\.])(\d{2})\1(\d{2})$", RegexOptions.None,
            RegexDefaults.MatchTimeout);
        if (yearFirstMatch.Success)
        {
            var sep = yearFirstMatch.Groups[1].Value;
            return $"{date.Year:D4}{sep}{date.Month:D2}{sep}{date.Day:D2}";
        }

        // Numeric format: M/D/YYYY, M-D-YYYY, M.D.YYYY
        var numericMatch = Regex.Match(token, @"^(\d{1,2})([\/\-\.])(\d{1,2})\2(\d{2,4})$", RegexOptions.None,
            RegexDefaults.MatchTimeout);
        if (numericMatch.Success)
        {
            var sep = numericMatch.Groups[2].Value;
            var yearStr = numericMatch.Groups[4].Value.Length == 2
                ? date.Year.ToString(CultureInfo.InvariantCulture)[2..]
                : date.Year.ToString(CultureInfo.InvariantCulture);
            return $"{date.Month}{sep}{date.Day}{sep}{yearStr}";
        }

        // Full month name, day, year: "January 15, 1990"
        if (Regex.IsMatch(token,
                @"^(January|February|March|April|May|June|July|August|September|October|November|December)\s+\d{1,2},?\s+\d{4}$",
                RegexOptions.IgnoreCase, RegexDefaults.MatchTimeout))
        {
            var comma = token.Contains(',') ? "," : "";
            return $"{date.ToString("MMMM", CultureInfo.InvariantCulture)} {date.Day}{comma} {date.Year}";
        }

        // Day, month name, year: "15 January 1990", "15 Jan 1990", "15-Jan-1990", "15/Jan/1990", and with an
        // ordinal day or a comma before the year, "27th March, 1965" (#178).
        var dayFirstNamedMatch = Regex.Match(token,
            @"^(?<day>\d{1,2})(?<ordinal>st|nd|rd|th)?(?<sep>\s*[\-\/.]\s*|\s+)"
            + @"(?<month>January|February|March|April|May|June|July|August|September|October|November|December"
            + @"|Jan|Feb|Mar|Apr|Jun|Jul|Aug|Sep|Sept|Oct|Nov|Dec)(?<dot>\.?)(?<beforeYear>\k<sep>|, )\d{4}$",
            RegexOptions.IgnoreCase, RegexDefaults.MatchTimeout);
        if (dayFirstNamedMatch.Success)
        {
            var sep = dayFirstNamedMatch.Groups["sep"].Value;
            // "May" is both the full name and the abbreviation, so either branch prints the same text.
            var abbreviated = dayFirstNamedMatch.Groups["month"].Value.Length <= 3;
            var monthName = date.ToString(abbreviated ? "MMM" : "MMMM", CultureInfo.InvariantCulture);

            // Use a custom CultureInfo if September has been abbreviated as Sept
            if (dayFirstNamedMatch.Groups["month"].Value.ToLower() == "sept")
            {
                monthName = date.ToString("MMM", SeptCulture);
            }

            var dayText = dayFirstNamedMatch.Groups["day"].Value.Length == 2
                ? date.Day.ToString("D2", CultureInfo.InvariantCulture)
                : date.Day.ToString(CultureInfo.InvariantCulture);
            // An ordinal is recomputed for the new day, so 1st shifted ten days reads 11th, not 11st, and an
            // ordinal day is never zero-padded: 27th shifted ten days reads 6th, not 06th.
            var ordinal = dayFirstNamedMatch.Groups["ordinal"].Value;
            if (ordinal.Length > 0)
            {
                var suffix = OrdinalSuffix(date.Day);
                dayText = date.Day.ToString(CultureInfo.InvariantCulture)
                          + (char.IsUpper(ordinal[0]) ? suffix.ToUpperInvariant() : suffix);
            }

            return $"{dayText}{sep}{monthName}{dayFirstNamedMatch.Groups["dot"].Value}"
                   + $"{dayFirstNamedMatch.Groups["beforeYear"].Value}{date.Year}";
        }

        // Abbreviated month, day, year: "Jan. 5, 2023" or "Jan 5, 2023"
        if (Regex.IsMatch(token,
                @"^(Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec)[.\s]\s*\d{1,2},?\s*\d{4}$",
                RegexOptions.IgnoreCase, RegexDefaults.MatchTimeout))
        {
            var dotAfterMonth = Regex.IsMatch(token, @"^[A-Za-z]{3}\.", RegexOptions.None, RegexDefaults.MatchTimeout);
            var comma = token.Contains(',') ? "," : "";
            var monthAbbr = date.ToString("MMM", CultureInfo.InvariantCulture);
            return $"{monthAbbr}{(dotAfterMonth ? ". " : " ")}{date.Day}{comma} {date.Year}";
        }

        // Abbreviated month, day, year where September is abbreviated to Sept
        if (Regex.IsMatch(token,
                @"^(Sept)[.\s]\s*\d{1,2},?\s*\d{4}$",
                RegexOptions.IgnoreCase, RegexDefaults.MatchTimeout))
        {
            var dotAfterMonth = Regex.IsMatch(token, @"^[A-Za-z]{4}\.", RegexOptions.None, RegexDefaults.MatchTimeout);
            var comma = token.Contains(',') ? "," : "";
            var monthAbbr = date.ToString("MMM", SeptCulture);
            return $"{monthAbbr}{(dotAfterMonth ? ". " : " ")}{date.Day}{comma} {date.Year}";
        }

        // Default fallback
        return date.ToString("MM/dd/yyyy", CultureInfo.InvariantCulture);
    }
}