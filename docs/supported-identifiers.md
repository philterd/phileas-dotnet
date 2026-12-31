# Supported Identifiers

phileas-dotnet ships with a comprehensive set of built-in PII identifier types, including pattern-based detectors, dictionary-backed name/location detectors, configurable custom dictionaries, custom regex identifiers, section detectors, and an AI-powered **PhEye** filter. Each type is enabled by setting the corresponding property on the `Identifiers` object inside a `Policy`.

## Quick Reference

### Pattern-based identifiers

| Property Name | JSON Key | Description |
|---|---|---|
| `Age` | `age` | Age expressions (numeric and spelled-out, e.g. "42 years old", "thirty-five years old") |
| `BankRoutingNumber` | `bankRoutingNumber` | US ABA bank routing numbers |
| `BitcoinAddress` | `bitcoinAddress` | Bitcoin wallet addresses |
| `CanadaSin` | `canadaSin` | Canadian Social Insurance Numbers (`NNN-NNN-NNN`, Luhn-validated) |
| `CreditCard` | `creditCard` | Credit and debit card numbers |
| `Currency` | `currency` | Currency amounts (e.g. "$1,234.56") |
| `Date` | `date` | Calendar dates in common formats |
| `DeaNumber` | `deaNumber` | DEA registration numbers (e.g. "AB1234563", check digit validated) |
| `DeviceIdentifier` | `deviceIdentifier` | Medical device identifiers (GS1 and HIBCC UDIs), and serial numbers after a cue word |
| `DriversLicense` | `driversLicense` | US driver's license numbers |
| `Ein` | `ein` | US Employer Identification Numbers and TINs (`NN-NNNNNNN`) |
| `EmailAddress` | `emailAddress` | Email addresses |
| `HealthPlanMemberId` | `healthPlanMemberId` | Health plan member IDs after a cue word (e.g. "Member ID: XYZ123456789") |
| `IbanCode` | `ibanCode` | International Bank Account Numbers |
| `IpAddress` | `ipAddress` | IPv4 and IPv6 addresses |
| `Itin` | `itin` | US Individual Taxpayer Identification Numbers (`9XX-XX-XXXX`) |
| `MacAddress` | `macAddress` | Network MAC addresses |
| `Mbi` | `mbi` | Medicare Beneficiary Identifiers (`1EG4TE5MK73` or `1EG4-TE5-MK73`) |
| `MedicalRecordNumber` | `medicalRecordNumber` | Medical record numbers after a cue word (e.g. "MRN: 00482913") |
| `Npi` | `npi` | US National Provider Identifiers (ten digits, check digit validated) |
| `PassportNumber` | `passportNumber` | US passport numbers, and other countries' after a cue word |
| `PhoneNumber` | `phoneNumber` | US and international phone numbers |
| `PhoneNumberExtension` | `phoneNumberExtension` | Phone number extensions (e.g. "ext. 123") |
| `Ssn` | `ssn` | US Social Security Numbers (`NNN-NN-NNNN`) |
| `StreetAddress` | `streetAddress` | US street addresses |
| `TrackingNumber` | `trackingNumber` | Shipping/parcel tracking numbers |
| `Url` | `url` | HTTP/HTTPS URLs |
| `Vin` | `vin` | Vehicle Identification Numbers |
| `ZipCode` | `zipCode` | US ZIP codes (5-digit and ZIP+4) |

### Dictionary-backed name & location identifiers

| Property Name | JSON Key | Description |
|---|---|---|
| `FirstName` | `firstName` | Common first names |
| `Surname` | `surname` | Common surnames |
| `City` | `city` | City names |
| `County` | `county` | County names |
| `State` | `state` | US state names |
| `Hospital` | `hospital` | Hospital names |

### Custom & AI identifiers

| Property Name | JSON Key | Description |
|---|---|---|
| `CustomDictionaries` | `dictionaries` | Custom term lists with `classification` and `sensitivity`-based fuzzy matching |
| `CustomIdentifiers` | `identifiers` | Custom regex identifiers |
| `Sections` | `sections` | Spans of text delimited by a start and end pattern |
| `PhEyes` | `pheyes` | AI-powered NER via a remote PhEye service |

---

## Common Configuration

Every identifier type inherits from `AbstractPolicyFilter`:

```csharp
public abstract class AbstractPolicyFilter
{
    public bool Enabled { get; set; } = true;
    public List<string>? Ignored { get; set; }
    public List<string>? IgnoredFiles { get; set; }
    public List<IgnoredPattern>? IgnoredPatterns { get; set; }
    public int WindowSize { get; set; }   // 0 = use the policy/global default
    public int Priority { get; set; }
}
```

| Property | JSON key | Default | Description |
|---|---|---|---|
| `Enabled` | `enabled` | `true` | Whether the filter is active. Set it to `false` and the filter is not built, so it detects nothing and costs nothing. Each entry of a list-valued identifier (`dictionaries`, `identifiers`, `sections`, `pheyes`) carries its own setting. |
| `Id` | `id` | none | Optional label for this filter, so it can be named in logs and diagnostics. Carries no PII and has no effect on detection or redaction. |
| `Ignored` | `ignored` | `null` | Exact values that should not be redacted. |
| `IgnoredFiles` | `ignoredFiles` | `null` | [Files](policies.md#ignored-values) whose lines provide additional ignored terms. |
| `IgnoredPatterns` | `ignoredPatterns` | `null` | Regex [patterns](policies.md#ignored-patterns); a value that matches one as a whole is not redacted. |
| `WindowSize` | `windowSize` | `0` | Context words on each side of a match, searched for [contextual terms](#contextual-terms) and, on the `date` filter, the words that decide a [class](filter-conditions.md#classes), the tokens before a custom identifier's value searched for its [`cueWords`](#custom-regex-identifiers), and used by span disambiguation; `0` uses the default (5). |
| `Priority` | `priority` | `0` | Higher-priority filter spans win when spans overlap. |

In addition, each identifier exposes a `Strategies` list that lets you override the default `REDACT` behaviour. See [Filter Strategies](filter-strategies.md) for all available strategies.

### Contextual terms

An identifier with contextual terms raises a match's confidence by 0.05, capped at 1.0, when one of its contextual terms appears within `windowSize` words before or after the match. The boost is applied once, however many terms appear, and the result is the confidence a strategy `condition` sees and that overlapping spans are compared on.

- Words are split on any whitespace, including line breaks, and never include the match itself.
- A word matches a term case-insensitively once punctuation at either end is trimmed from both, so `SSN:` and `(ssn)` match `ssn`. Punctuation inside a word is kept, so `social-security` is one word.
- A term of several words, such as `american express`, matches those words in a row on one side of the match.
- A word longer than 64 characters ends the search on its side of the match. The text between a match and the nearest whitespace counts as a word, so in a long run with no whitespace, such as a CSV row, only a match within 64 characters of the run's start or end can be boosted.

The terms are fixed per identifier and cannot be configured:

| Identifier | Contextual terms |
|---|---|
| `age` | age, years |
| `bankRoutingNumber` | routing, bank |
| `bitcoinAddress` | bitcoin, wallet, btc, crypto |
| `canadaSin` | sin, social insurance, nas, assurance sociale |
| `creditCard` | credit, card, american express, amex, discover, jcb, diners |
| `currency` | dollars, amount, euros, pounds, yen, rupees, currency, price, cost, fee, balance |
| `date` | date, day, birthdate, dob, d.o.b. |
| `deaNumber` | dea, registration |
| `driversLicense` | license, drivers |
| `ein` | ein, fein, employer, tax |
| `emailAddress` | email, e-mail |
| `ibanCode` | iban, bank |
| `ipAddress` | ipv4, ipv6, ip, ip address |
| `itin` | itin, tin, taxpayer, tax |
| `macAddress` | mac, network |
| `mbi` | mbi, medicare, beneficiary |
| `npi` | npi, provider |
| `passportNumber` | passport, passports, passport-number, passport-no., passport_number, passport_no, passportnumber, passportno |
| `phoneNumber` | phone, telephone, fax, cell, mobile |
| `phoneNumberExtension` | phone, extension, ext |
| `ssn` | ssn, social security, ssid |
| `streetAddress` | address, location |
| `trackingNumber` | tracking, shipment, shipping, mailing, sent, delivered |
| `url` | web, webpage, website, url, uri, address |
| `vin` | vin, car, truck, vehicle, automobile |
| `zipCode` | zip, zipcode, postal |

The dictionary-backed identifiers, custom identifiers, `healthPlanMemberId`, `medicalRecordNumber`, `deviceIdentifier`, sections, and PhEye have no contextual terms.

### Overlapping spans

When spans from different filters overlap in part, the earlier span stays whole and the later span is trimmed to the
text the earlier one does not cover, so none of the text they cover is left in the output. For example,
`Call 555-0187 USD` gives a phone number span for `555-0187` and a currency span for `USD`. The trimmed span's
replacement is made from the text it covers, so with `TRUNCATE` the currency span gives `US*`, not `0187****`. Its strategy
is chosen by conditions on the full match, and the policy's `ignored` terms and `ignoredPatterns` are compared with both
the trimmed text and the full match. A span
that is ignored, or whose strategy is `SAME`, changes no text, so it does not hide a span it overlaps in part. An ignored
span does not hide a span of another filter that is fully inside it either; see
[Global Ignored Values](policies.md#global-ignored-values). When
one span is fully inside another, or the spans come from the same filter, one span is kept: the longest, then the one
with the highest confidence, then the one with the highest priority. There are two exceptions. Of two spans found after a
[cue word](#custom-regex-identifiers), the one whose cue word is nearer the value is kept, even when it is the
shorter span, and of two cue words ending at the same place the longer is the nearer. A `healthPlanMemberId`,
`medicalRecordNumber`, or `deviceIdentifier` value found after a cue word gives way to an SSN, MBI, NPI, phone number, or date that covers it whole; see
[Cue word options](#cue-word-options).

---

## Identifier Details

### Age

Detects age expressions in the forms below.

| Written form | Example |
|---|---|
| A number with its unit | `42 years old`, `42-year-old`, `30 yo`, `3.5 yrs`, `22 y/o`, `thirty-five years old`, `five yo` |
| An `age`, `aged` or `ages` keyword | `age 25`, `aged 65`, `Age: 47`, `Age = 47`, `Age - 47`, `Age:47`, `at the age of 39`, `age of thirty-nine`, `aged forty one` |
| Two or more ages after a keyword | `aged 39 and 41`, `ages 39-41`, `the ages of 39, 41, and 44`, `age between 18 and 65` |

Spelled-out numbers are supported in two forms:

* **Before age units:** Numbers from `zero` through `ninety-nine`, and hundreds prefixed with `one hundred` or `a hundred` (with optional `and`, up to `one hundred and ninety-nine`), e.g., `thirty-five years old`, `five yo`, `twelve yrs`, `one hundred thirty years old`. Compound tens and units may be hyphenated or space-separated (`thirty-five`, `thirty five`). Because the explicit unit identifies the expression as an age, the 125 plausibility ceiling does not apply to unit-based forms. Multi-hundred numbers (e.g., `two hundred`) are not recognized.
* **After single-age keywords:** Numbers from `zero` through `one hundred and twenty-five` following `age`, `age of`, `aged`, or `Age:`, e.g., `age of thirty-nine`, `aged forty one`, `Age: twenty`, `age of one hundred and two`. Keyword matches enforce the 125 plausibility ceiling: numbers above 125 (such as `age of one hundred twenty-six`, `age of one hundred thirty`, or `age of two hundred`) are not detected. Spelled-out multiple-age expressions (e.g., `aged thirty and forty`) are not supported.

A keyword may be separated from its value by `:`, `=` or `-`, with or without surrounding
whitespace, or by whitespace alone, and that whitespace may include a line break, so a label on one
line with its value on the next is detected. `age` and `ages` may also be followed by `of`, as in
`at the age of 39`. A word merely ending in "age" or "ages", such as `coverage: 47` or `images of
39`, is not a keyword.

How many ages a keyword takes depends on the keyword:

| Keyword | Values | Example |
|---|---|---|
| `age`, `age of` | One, or a range joined by `-` or `to` | `age 18-65` |
| `aged` | Any number, joined by `and`, `or`, `to` or `-`, with commas inside a list one of those closes | `aged 3, 5 and 7` |
| `ages`, `ages of` | Any number, joined by `,`, `-`, `and`, `or` or `to` | `Ages: 39, 41` |
| `age`, `aged` or `ages`, then `between` or `from` | As for `aged` | `Age: between 18 and 65` |

`between` and `from` may follow `of` or a separator, as in `the ages of between 18 and 65`.

After `age` or `aged`, a comma alone does not join another age, so `age 45, 3 visits` detects
`age 45` and `aged 39, 2 children` detects `aged 39`. A number joined by a word or `-` is read as
another age, so `aged 30 and 2 children` detects `aged 30 and 2` and `Age 47 to 3 months` detects
`Age 47 to 3`. After `ages`, a comma alone does join, so `ages 39, 2 children` detects
`ages 39, 2`.

A keyword match never stops right before a `-` or `/` followed by a digit, so a date after a
keyword, as in `age 25-03-2024` or `Age: 12/25/2020`, is not detected as an age.

A number following a keyword is read as an age only when it is between 0 and 125 (numeric or spelled-out), so
`Bronze Age 1200`, `form AGE 2024`, and `age of one hundred thirty` are not detected. A zero-padded value, as a fixed-width record writes it
(`AGE 047`), still reads. The bound applies only to the keyword forms: a number
carrying its own unit, as in `1200 years old` or `one hundred thirty years old`, is what makes that form an age and is not
plausibility-checked.

A strategy condition can compare the age in years with a number, as in `token > 89`. See
[Ages](filter-conditions.md#ages).

```csharp
Identifiers = new Identifiers { Age = new Age() }
```

```json
"identifiers": { "age": {} }
```

---

### Bank Routing Number

Detects 9-digit ABA routing numbers. A match must pass the ABA checksum: the digits weighted 3, 7, 1, 3, 7, 1, 3, 7, 1 must sum to a multiple of 10. One nine-digit number in ten passes.

```csharp
Identifiers = new Identifiers { BankRoutingNumber = new BankRoutingNumber() }
```

---

### Bitcoin Address

Detects legacy (P2PKH/P2SH) and SegWit Bitcoin wallet addresses.

```csharp
Identifiers = new Identifiers { BitcoinAddress = new BitcoinAddress() }
```

---

### Canada SIN

Detects Canadian Social Insurance Numbers: nine digits, unformatted (`046454286`) or in three groups of three (`046 454 286`, `046-454-286`). Spans are reported as `canada-sin`.

```csharp
Identifiers = new Identifiers { CanadaSin = new CanadaSin() }
```

Every match must pass the mod-10 Luhn check, so `123 456 789` is not detected. The check digit is part of the number's definition, and the check cannot be turned off. SINs beginning with 9, which are issued to temporary residents, are detected like any other.

#### Separators and boundaries

The separators, boundaries, and intentional exclusions are the [SSN](#ssn) identifier's, which lists them in full. The SSN's range exclusions do not apply: a SIN may begin with any digit, and only the Luhn check rejects a value. Between groups a SIN accepts nothing, one hyphen or hyphen substitute (optionally followed by horizontal whitespace), one horizontal whitespace character, or a hyphen followed by a line break, so a SIN wrapped across two lines is detected. Both separators must be the same kind, so `046454-286` and `046-454 286` are not detected. A match may not begin or end inside a run of ASCII letters, digits, or underscores, and non-ASCII digits are not accepted.

#### Leading digits and business numbers

By default a Luhn-valid value with any leading digit is detected. Set `onlyValidPrefixes` to `true` to drop values beginning with 0 or 8: neither is issued as a personal SIN, and 8 is used for Canada Revenue Agency business numbers. This rule rests on secondary sources rather than an official Government of Canada statement, so it is opt-in.

The nine-digit root of a business number also passes the Luhn check, so in the default mode business numbers are detected as SINs. `onlyValidPrefixes` removes those beginning with 8.

#### Overlap with the SSN identifier

A separated SIN (`NNN-NNN-NNN`) never matches the SSN identifier, whose groups are `NNN-NN-NNNN`. An unformatted nine-digit run can match both. When both filters are enabled, the two spans are resolved by the existing [span disambiguation](span-disambiguation.md) and overlap rules, with no SIN-specific rule. Both start at the same confidence, so a [contextual term](#contextual-terms) decides: `SIN 271835464` is reported as `canada-sin` and `SSN 271835464` as `ssn`. With no term, or a term of each, the confidences tie and, without disambiguation, the filter with the higher `priority` wins; with equal priorities the run is reported as `ssn`.

The JSON key for the filter strategies list is `canadaSinFilterStrategies`:

```json
"canadaSin": {
  "onlyValidPrefixes": true,
  "canadaSinFilterStrategies": [
    { "strategy": "MASK" }
  ]
}
```

`RANDOM_REPLACE` produces a Luhn-valid SIN written in the detected value's format.

---

### Credit Card

Detects credit and debit card numbers. A number may have spaces or hyphens between its digits, in any
grouping, so an American Express number printed `NNNN NNNNNN NNNNN` is recognized as readily as a card
grouped four by four.

With `OnlyValidCreditCardNumbers`, the default, a number is detected when it passes the
[Luhn](https://en.wikipedia.org/wiki/Luhn_algorithm) check and has the leading digits and length of one of
these networks:

| Network | Begins with | Digits |
|---|---|---|
| American Express | 34, 37 | 15 |
| Diners Club | 300 to 305, 3095, 36, 38, 39 | 14 to 19 |
| Discover | 6011, 644 to 649, 65 | 16 to 19 |
| JCB | 35 | 16 to 19 |
| JCB | 1800, 2131 | 15 |
| Maestro | 5018, 5020, 5038, 5893, 6304, 6390, 67 | 12 to 19 |
| Mastercard | 51 to 55, 2221 to 2720 | 16 |
| Mir | 2200 to 2204 | 16 to 19 |
| RuPay | 508, 60, 65, 81, 82 | 16 |
| UnionPay | 62 | 16 to 19 |
| Visa | 4 | 13, 16, 19 |

Some numbers that are not cards pass these checks by chance, such as order, account, or transaction
numbers. The share of random numbers detected ranges from about 0.1% for 12 digits to about 3% for 16.

A security code that follows a card after only a space is sometimes redacted with it. For example,
`4111 1111 1111 1111 003` passes the checks as a 19-digit Visa number, so the whole value is detected, where
`4111 1111 1111 1111 123` is detected as the card alone. A comma or other punctuation between the card and
the code keeps the code out of the span.

With `OnlyValidCreditCardNumbers` set to `false`, any number of 12 to 19 digits is redacted, including order
numbers, account numbers, and timestamps. Digits that follow a card after a space can be redacted with it, in
whole or in part: with `4111 1111 1111 1111 12/27`, the `12` is redacted with the card and the `/27` is left.

Setting `OnlyWordBoundaries` to `false` also costs throughput. The pattern then has to be tried at
every offset inside a run of digits rather than only where one begins, so a document containing long
unbroken digit sequences takes substantially longer to filter: 50,000 contiguous digits takes seconds
rather than milliseconds. The per-pattern regex budget does not bound this, because it limits a
single match rather than the total time spent on a document. The default is unaffected.

```csharp
Identifiers = new Identifiers { CreditCard = new CreditCard() }
```


| Property | JSON key | Default | Description |
|---|---|---|---|
| `OnlyValidCreditCardNumbers` | `onlyValidCreditCardNumbers` | `true` | Keep only numbers that carry a known issuer prefix **and** pass the Luhn checksum. Disabling it keeps every number of 12 to 19 digits. |
| `OnlyWordBoundaries` | `onlyWordBoundaries` | `true` | Require the number to sit on a word boundary. Set to `false` to find a number of 13 to 16 digits embedded in a longer token, at the cost of precision and throughput. Numbers of 12 or 17 to 19 digits are found only at word boundaries either way. |
| `IgnoreWhenInUnixTimestamp` | `ignoreWhenInUnixTimestamp` | `false` | Drop digit runs that are, or begin with, a thirteen-digit Unix timestamp in epoch milliseconds. Relevant mainly with `OnlyValidCreditCardNumbers` set to `false`, where any digit run of the right length is detected. |

---

### Currency

Detects amounts of money written with a currency symbol, an ISO 4217 code, or a currency name.

| Form | Examples |
|---|---|
| Symbol (`$`, `€`, `£`, `¥`, `₹`) before or after the amount | `$1,234.56`, `€99.00`, `$.99`, `1.234,56 €`, `₹1,00,000`, `$3,450.75 USD` |
| ISO code before or after the amount | `EUR 500.00`, `250 GBP`, `500USD`, `235,000 SEK` |
| Currency name after the amount, with an optional nationality | `5,000 euros`, `100 dollars`, `20 pounds sterling`, `235,000 Swedish crowns` |
| Scale letter (`k`, `M`, `B`, `bn`) or word (`thousand`, `million`, `billion`, `trillion`) | `$1.5M`, `EUR 250k`, `$5 million`, `5 million euros`, `USD 5 million` |

Some codes and names are also words or abbreviations, so they are detected only in these forms:

- `USD`, `EUR`, `GBP`, `JPY`, `CAD`, `AUD`, and `INR` are detected in any case, but a code straight after the amount with no space, as in `500USD`, must be uppercase.
- `SEK`, `NOK`, `CZK`, `HUF`, `NZD`, `HKD`, `SGD`, `KRW`, `MXN`, `BRL`, `ZAR`, `BGN`, `ISK`, `UAH`, and `HRK` must be uppercase.
- `CHF`, `RUB`, `TRY`, and `RON` must be uppercase, and the number needs a comma or period with two or three digits after the last one, as in `CHF 3,000` or `250.50 TRY`. `CHF 500` and `CHF 2.5 years` are not detected. A number with a scale letter needs any decimal (`CHF 1.5M`), and one with a scale word needs none (`CHF 5 million`). A code before the amount is not detected when a unit such as `mg` or `days`, or a word in capitals, follows. A code after the amount is not detected when a word in capitals comes directly before the amount or after the code.
- `DKK`, `PLN`, and `CNY` must be uppercase. Before the amount they follow the same rules as `CHF`. After it, any number is detected, as in `500 DKK`.
- `pounds` needs a nationality or `sterling`, and `crowns` needs a nationality, since `180 pounds` and `2 crowns` are usually a weight and dental work. Neither is detected after `US`, `U.S.`, or `American`. `marks` needs `German`, `Deutsche`, or `Finnish`.
- A nationality must be capitalized, and without one, `Cent` and `Rand` in title case are read as names (`50 Cent`).

```csharp
Identifiers = new Identifiers { Currency = new Currency() }
```

---

### Date

Detects dates in common written and numeric forms.

| Written form | Example |
|---|---|
| Month name first | `January 15, 1990`, `January 15 1990`, `Jan 15, 1990`, `Jan. 15, 1990` |
| Day first, month name | `15 January 1990`, `15 Jan 1990`, `15 Jan. 1990`, `15-Jan-1990`, `15/Jan/1990`, `15.Jan.1990`, `15-January-1990` |
| Day first, month name, comma | `27 March, 1965`, `3 Mar, 2020`, `27 Mar., 1965` |
| Day first with an ordinal | `27th March 1965`, `1st May, 2020`, `22nd Dec, 2099`, `31st-Oct-2025` |
| Month first, numeric | `01/15/1990`, `01-15-1990`, `01.15.1990`, and the same with a two-digit year or any other four-digit year, such as `01/15/1890` |
| Day first, numeric | `15/01/1990`, `15-01-1990`, `15.01.1990`, and the same with a two-digit year or any other four-digit year |
| Year first, numeric | `1990-01-15`, `1990/01/15`, `1990.01.15`, and the same with any other four-digit year, such as `1875-01-15` |
| ISO 8601 timestamp | `2024-06-01T09:30:00Z` (the date part is the span; the time is left alone) |

A numeric date with an impossible month or day, such as `02-35-19` or `32/01/2020`, is also detected, since it is more likely a
mistyped date than anything else. Set `onlyValidDates` to `true` to leave it out. Such a date, or one with a year outside 1900
to 2099, is not detected inside a longer run of numbers with the same separator, such as `40.50.60.70`.

A day and a month name may be separated by a space, `-`, `/` or `.`, and both separators in the date
must be the same character, except that after a space the year may follow `, ` (a comma and one
space). The day is from 1 to 31, with or without an ordinal suffix (`st`, `nd`, `rd`, `th`), and the
year has four digits. So `15-January 1990`, `27 March,1965`, and `27-March, 1965` are not detected.
`SHIFT` writes a shifted day-first date the way it was read, recomputing an ordinal for the new day:
`1st May 2020` shifted ten days is `11th May 2020`. A year-first date takes a zero-padded month and day, as ISO 8601 requires,
so a version string such as `2020.1.5` is not read as a date. A date run together with a word, such as
`1990-01-15x`, is not detected either; the only text allowed against the end of a date is the time of
an ISO 8601 timestamp.

A month name may be spelled out or abbreviated to its first three letters, in any case and with or
without a period after it: `Jan`, `Feb`, `Mar`, `Apr`, `May`, `Jun`, `Jul`, `Aug`, `Sep`, `Oct`, `Nov`, and `Dec`.
September may also be abbreviated `Sept`, as in `Sept 3, 2020` or `3 Sept. 2020`. A word that only begins
with a month's abbreviation, such as `Septic`, is not read as a month.

```csharp
Identifiers = new Identifiers { Date = new Date() }
```

| Property | JSON key | Default | Description |
|---|---|---|---|
| `OnlyValidDates` | `onlyValidDates` | `false` | When `true`, numeric dates that are not real calendar dates (e.g. `02-31-2019`) are not redacted. Month-name dates are always treated as valid. |

```csharp
Identifiers = new Identifiers
{
    Date = new Date { OnlyValidDates = true }
}
```

> The date strategies list uses the JSON key `dateFilterStrategies`. The `SHIFT`, `TRUNCATE_TO_YEAR`
> and `RELATIVE` strategies (see [Filter Strategies](filter-strategies.md#shift)) are specific to the
> Date filter. Each acts on every form above, using the format the matching pattern recorded, and
> falls back to `REDACT` for a token that is not a real calendar date.

---

### Dictionary

Detects user-supplied terms in the input text. A policy can contain any number of dictionaries, each
with an optional `classification` and a list of `terms`. Matching is case-insensitive and whole-word,
and every occurrence of a term is detected, including repeats.

```csharp
Identifiers = new Identifiers
{
    CustomDictionaries = new List<CustomDictionary>
    {
        new CustomDictionary
        {
            Classification = "medical-conditions",
            Terms = new List<string> { "diabetes", "hypertension", "asthma" }
        }
    }
}
```

```json
"identifiers": {
  "dictionaries": [
    { "classification": "conditions", "terms": ["diabetes", "hypertension"] },
    { "classification": "medications", "terms": ["metformin", "lisinopril"] }
  ]
}
```

| Property | JSON key | Default | Description |
|---|---|---|---|
| `Classification` | `classification` | none | Label reported on each span this dictionary produces |
| `Terms` | `terms` | none | The terms to detect |
| `Files` | `files` | none | [Files](#terms-from-files) of additional terms, one per line |
| `Fuzzy` | `fuzzy` | `false` | Enable near-match detection |
| `Sensitivity` | `sensitivity` | `"off"` | How near a match may be: `"off"`, `"high"`, `"medium"`, `"low"`, `"auto"` |
| `Capitalized` | `capitalized` | `false` | Require a match to start with a capital letter |
| `Strategies` | `customFilterStrategies` | none | Filter strategies for this dictionary |

#### Terms from files

`files` names UTF-8 text files with one term per line, detected along with any in `terms`. Blank lines and spaces around
a term are ignored.

```json
"identifiers": {
  "dictionaries": [
    { "classification": "projects", "terms": ["Quorlan"], "files": ["/etc/phileas/projects.txt"] }
  ]
}
```

A file that is missing, cannot be read, or is not valid UTF-8 raises a `PolicyValidationException` that names the
setting and the file, since skipping it would leave its terms in the output. It is raised when text is filtered, not when
the policy is loaded. Files are read on each filter call, relative to the working directory unless the path is absolute.
A dictionary that is not enabled does not read its files.

#### Terms joined to other text

A term is found when punctuation joins it to other text with no space between, and the span covers only the term. With the
term `Smith`, `Name:Smith`, `Smith/Lee`, `Smith-Lee`, and `Smith's` each have `Smith` redacted. A letter, digit, or underscore
beside the term prevents a match, so `Smith` is not found in `Smithson` or `Smith_2`. So does an apostrophe and a letter after
it, as in `Smith'd`, except for a possessive `'s`. A term that contains punctuation, such as
`O'Brien`, is matched whole first. This also means that a term is found in a web address, email address, or file name, such as
`smith` in `example.com/smith`. An ignored value has to be the term itself: ignoring `Smith-Lee` does not keep the `Smith` in it.

With `fuzzy` on, an exact match is found in the same places, but a near match is not: `Washingtom` is not found in
`Name:Washingtom`.

The bundled name and location lists are [more limited](#entries-joined-to-other-text).

#### Fuzzy matching

With `fuzzy: true`, a term is also detected when the text is within a Levenshtein distance of it.
`sensitivity` sets how far: **higher sensitivity means a stricter match**.

| `sensitivity` | Edit distance accepted |
|---|---|
| `"off"` or `"high"` | 0 (exact only) |
| `"medium"` | 1 |
| `"low"` | 2 |
| `"auto"` | Depends on the length of the word in the text: 0 under 5 characters, 1 from 5 to 8, and 2 from 9 |

At every level, punctuation around the word is not compared, unless the term has punctuation at that end, and is not part of
the span, so `Washingtom,` is one edit from `Washington` and its comma stays in the output. A word of one or two characters is
not compared.

With `"auto"`, two swapped neighboring letters count as one edit, so `Smiht` matches `Smith`. A near match is detected only when it begins with a capital letter; an exact match is detected in any case, unless `capitalized` is `true`. For a term
of more than one word, the length is that of the whole phrase.

A near match is detected whether or not the same term also appears exactly elsewhere in the document,
so a name written correctly once and misspelled once has both redacted. Each occurrence is reported
once, and a span's text is the document's, not the dictionary's spelling of it, which is what a
filter strategy operates on.

```csharp
new CustomDictionary
{
    Classification = "medical-conditions",
    Terms = new List<string> { "diabetes", "hypertension" },
    Fuzzy = true,
    Sensitivity = "medium"
}
```

#### The deprecated `dictionary` key

This port also accepted `identifiers.dictionary`, a .NET-only spelling with `name` instead of
`classification` and `level` instead of `sensitivity`. The redaction policy schema declares only
`dictionaries` and rejects keys it does not define, so a policy using it did not validate.

It is still read, and its entries are folded into `dictionaries`, so an existing policy keeps
redacting. It is never written back: a policy that goes in with `dictionary` comes out with
`dictionaries`. The key is accepted in JSON only: there is no public `Identifiers` property for it, so
code sets `CustomDictionaries`. Two things change when it is folded:

- `level` counted upward (`"low"` accepted 1 edit, `"medium"` 2, `"high"` 3) while `sensitivity`
  counts downward, so the mapping goes by the distance each accepts: `level: "low"` becomes
  `sensitivity: "medium"`, and `level: "medium"` becomes `sensitivity: "low"`. Nothing accepts 3
  edits, so `level: "high"` also becomes `sensitivity: "low"` and stops matching at a distance of 3.
- Spans are reported as `custom-dictionary` rather than `dictionary`, so the default redaction label
  becomes `{{{REDACTED-custom-dictionary}}}`.

---

### DEA Number

Detects DEA registration numbers, reported as `dea-number`: two capital letters, or a capital letter and `9` for a registrant identified by a business name, then seven digits, such as `AB1234563`.

```json
"deaNumber": {
  "deaNumberFilterStrategies": [
    { "strategy": "REDACT" }
  ]
}
```

The last digit must be the check digit: the last digit of the first, third, and fifth digits plus twice the sum of the second, fourth, and sixth. `AB1234560` is not detected. Lower case is not detected either.

`RANDOM_REPLACE` produces a DEA number with a valid check digit.

---

### Device Identifier

Detects medical device identifiers in three forms, reported as `device-identifier`:

- A GS1 UDI in its human-readable form: `(01)` and a 14-digit GTIN with a valid check digit, with any `(11)` or `(17)` date, `(10)` lot, and `(21)` serial that follow it, such as `(01)00812345000016(17)270128(21)SN0042`.
- A HIBCC UDI with a valid check character, such as `+H123ABC01C`.
- A serial number of 4 to 20 letters, digits, and hyphens, with at least one digit, after a [cue word](#cue-word-options). The default cue words are `serial number`, `serial no.`, `serial #`, `S/N`, `SN`, and `device ID`.

```json
"deviceIdentifier": {
  "cueWords": ["pump ID"],
  "deviceIdentifierFilterStrategies": [
    { "strategy": "REDACT" }
  ]
}
```

A UDI needs no cue word. `patterns` replaces the serial number pattern only.

---

### Driver's License

This filter identifies U.S. driver's license numbers in the formats of all 50 states and the District of Columbia.

Many states issue license numbers that are only digits, such as `194784357`, which cannot be told apart from a house
number, ZIP code, or amount by their shape. A match that contains no letters is identified only when one of these
contextual terms appears within `windowSize` words of it, ignoring case and punctuation: `license`, `licence`, `lic`,
`driver`, `drivers`, or `driver's`. `DL`, `D.L.`, and `DLN` also count, but only in capitals, because lowercase `dl` or
`dL` is usually the deciliter unit. For example, `194784357` is identified in
`Driver's license 194784357` and `DL# 194784357` but not in `the number is 194784357`. A match that contains a letter,
such as `D1234567`, is identified without a contextual term.

Some states' formats are broad, and a match that contains a letter needs no contextual term, so a letter followed by
three to nine digits (such as a room number `B204`, or an ICD-10 code written without its dot, such as `E1165`) and
any 12 capital letters or digits (such as `CONFIDENTIAL`) are also identified. Phileas for Java behaves the same way.

```csharp
Identifiers = new Identifiers { DriversLicense = new DriversLicense() }
```

---

### EIN

Detects US Employer Identification Numbers (federal tax IDs) in the `NN-NNNNNNN` format (two digits, a hyphen, seven digits). The hyphen position distinguishes an EIN from an SSN (`NNN-NN-NNNN`); a bare nine-digit run is left to the SSN filter and span disambiguation rather than claimed as an EIN.

```csharp
Identifiers = new Identifiers { Ein = new Ein() }
```

#### Relationship to the SSN identifier

`NN-NNNNNNN` is the US taxpayer identification number (TIN) format assigned to employers, and it is
detected here, not by the [SSN](#ssn) identifier. The hyphen position is the whole distinction: after
the second digit for a TIN or EIN, after the third and fifth for an SSN. A value in this format is
reported as `ein` and never as `ssn`, so a policy that enables `ssn` alone does not detect it; enable
`ein` as well.

#### Accepted separators

The hyphen is required (a bare nine-digit run is left to the SSN identifier), and the same
separators the [SSN](#ssn) identifier accepts are accepted here:

- The ASCII hyphen-minus, or any of its substitutes: the soft hyphen (U+00AD), the dashes U+2010
  through U+2015 (which include the non-breaking hyphen U+2011), the minus sign (U+2212), and the
  small and fullwidth hyphen-minus forms (U+FE58, U+FE63, U+FF0D). The hyphen may be followed by
  horizontal whitespace, so `12-  3456789` is detected.
- A hyphen followed by a line break, so an identifier wrapped across two lines is detected. Both
  `\n` and `\r\n` count as the break, and horizontal whitespace may sit on either side of it, so an
  indented continuation line works.

The input is not normalized, so span offsets index into the original text and a span covers the
complete identifier, line break included.

#### Intentional exclusions

- Whitespace on its own. Unlike an SSN, an EIN is not detected with a space in place of the
  hyphen. Whitespace following a hyphen is not limited, as above.
- Non-ASCII digits, including the fullwidth, Arabic-Indic and Devanagari forms.
- A value with a hyphen immediately before or after it, so a fragment straddling two longer
  identifiers is not claimed: `45-6789123` inside `123-45-6789123-45-6789` produces no span. This
  covers the hyphens that join digits into one token: the ASCII hyphen-minus, U+00AD, U+2010
  through U+2012, U+2212, U+FE63 and U+FF0D. The en dash, em dash, horizontal bar and small em
  dash (U+2013 to U+2015, U+FE58) are punctuation between words, so an EIN with one of them
  immediately before or after it is detected.

Set `onlyValidPrefixes` to `true` to keep only matches whose two-digit prefix is one the IRS currently issues, which reduces false positives on format-valid but non-issued numbers. It defaults to `false` (match any EIN-formatted value), so a prefix issued after this release is still detected; the strict list is engine-carried and only affects the opt-in mode.

The JSON key for the filter strategies list is `einFilterStrategies`:

```json
"ein": {
  "onlyValidPrefixes": true,
  "einFilterStrategies": [
    { "strategy": "REDACT" }
  ]
}
```

---

### Email Address

Detects RFC-compliant email addresses. The labels of the domain are separated by single dots, and with `onlyStrictMatches` a
label does not start or end with a hyphen, so `email@example..com` and `email@-example.com` are not detected.

```csharp
Identifiers = new Identifiers { EmailAddress = new EmailAddress() }
```

```csharp
// Whitelist a specific address
Identifiers = new Identifiers
{
    EmailAddress = new EmailAddress
    {
        Ignored = new List<string> { "no-reply@example.com" }
    }
}
```


| Property | JSON key | Default | Description |
|---|---|---|---|
| `OnlyStrictMatches` | `onlyStrictMatches` | `true` | Use the RFC-conformant local part, which accepts the specials the RFC permits (`!#$%&'*+/=?^_`` `{\|}~`). Set to `false` for a local part of word characters, dots and dashes only. "Strict" means strictly conformant, so it matches more, not less. |
| `OnlyValidTLDs` | `onlyValidTLDs` | `false` | Keep only addresses whose top-level domain is in the bundled IANA list. The list is a point-in-time snapshot, so a newly delegated TLD is rejected until it is refreshed. |

---

### Health Plan Member ID

Detects health plan member IDs, reported as `health-plan-member-id`: 6 to 20 letters, digits, and hyphens, with at least one digit, after a [cue word](#cue-word-options). In `Member ID: XYZ123456789`, only `XYZ123456789` is redacted. The default cue words are `member ID`, `member #`, `member number`, `subscriber ID`, `subscriber #`, `subscriber number`, `beneficiary ID`, `Medicaid ID`, and `insurance ID`.

```json
"healthPlanMemberId": {
  "cueWords": ["plan ID"],
  "healthPlanMemberIdFilterStrategies": [
    { "strategy": "REDACT" }
  ]
}
```

#### Cue word options

`healthPlanMemberId`, `medicalRecordNumber`, and `deviceIdentifier` share these options:

| Property | JSON key | Default | Description |
|---|---|---|---|
| `Patterns` | `patterns` | `null` | Regular expressions for the value, which replace the default pattern. |
| `CueWords` | `cueWords` | `null` | Cue words added to the default ones. |
| `DefaultCueWords` | `defaultCueWords` | `true` | Whether the default cue words are used. `false` needs at least one entry in `cueWords`. |

- **Matching.** A value counts only when a cue word lies within `windowSize` tokens before it. A cue word matches as it does on a [custom identifier](#custom-regex-identifiers), and is not redacted.
- **Lists.** Several values can follow one cue word, as in `Member ID: 778899 and 112233`. In a list, a value written differently from the one before it, such as `AB-1234` in `Member ID 778899 and AB-1234`, is taken as another kind of value and is not redacted. An `ignored` value, or one whose conditions are not met, still counts as the one before.
- **Overlaps.** An `ssn`, `mbi`, `npi`, `phoneNumber`, or `date` value that covers the whole value takes its place, whatever the `priority`. One inside it does not, so with `phoneNumber` also on, `Member ID XJ4417203` is redacted whole. Between two filters with cue words, the one whose cue word is nearer is kept. A UDI gives way to neither.
- **Patterns.** A policy is refused when it is loaded if a pattern is not a valid .NET regular expression, or has `[` or `&&` inside a character class, which Java reads differently. `\d`, `\w`, `\s`, and `\b` also take in characters outside ASCII here, and do not in Java, so write `[0-9]` for digits in a pattern used in both.

---

### IBAN Code

Detects International Bank Account Numbers in standard format (e.g. `GB29 NWBK 6016 1331 9268 19`).

```csharp
Identifiers = new Identifiers { IbanCode = new IbanCode() }
```


| Property | JSON key | Default | Description |
|---|---|---|---|
| `OnlyValidIBANCodes` | `onlyValidIBANCodes` | `true` | Keep only codes that pass the MOD-97-10 checksum. |
| `AllowSpaces` | `allowSpaces` | `true` | Also detect a code written in the four-character groups banks print. |

---

### IP Address

Detects IPv4 addresses (e.g. `192.168.1.1`) and IPv6 addresses in every written form: expanded
(`2001:0db8:85a3:0000:0000:8a2e:0370:7334`), compressed (`2001:db8::1`, `::1`, `2001:db8::`),
IPv4-mapped (`::ffff:192.0.2.128`), and link-local with a zone identifier (`fe80::1%eth0`).

An IPv4 address with a letter or underscore immediately against it, such as the `1.2.3.4` of
`v1.2.3.4`, is still detected and still redacted, as is one delimited by punctuation, such as
`build-10.0.0.1-rc`. Every IPv4 and IPv6 address reports a confidence of 0.9, as in Phileas for Java.

A bare `::` on its own is not treated as an address. It is the unspecified address, but accepting it
meant every `::` in prose or code became a span, so `std::vector` and `Foo::Bar` were reported as IP
addresses. A match also cannot begin or end partway through a token, which keeps an address from
being reported as a fragment of one.

```csharp
Identifiers = new Identifiers { IpAddress = new IpAddress() }
```

---

### ITIN

Detects US Individual Taxpayer Identification Numbers: SSN-shaped values that always begin with 9 (`9XX-XX-XXXX`). The same forms the [SSN](#ssn) identifier accepts are matched: hyphenated (`912-70-1234`), separated by a single whitespace character (`912 70 1234`), unformatted (`912701234`), and [one digit to a box](#one-digit-to-a-box) (`9 1 2 7 0 1 2 3 4`), as in the SSN fields on Form 1040, where an ITIN is also entered. Spans are reported as `itin`.

```csharp
Identifiers = new Identifiers { Itin = new Itin() }
```

The separators, line-wrap handling, boundaries, and intentional exclusions are the SSN identifier's, which lists them in full. Both separators must be the same kind, so a ZIP+4 code beginning with 9, such as `90210-1234`, is not an ITIN, and neither is `912-701234` or `912 70-1234`. The SSN's range exclusions do not apply: a `00` group or `0000` serial is detected.

#### IRS ranges and ATINs

By default any `9XX-XX-XXXX` value is detected. Set `onlyValidRanges` to `true` to keep only values, in any of the accepted forms, whose fourth and fifth digits fall in the ranges the IRS issues for ITINs: 50 to 65, 70 to 88, 90 to 92, and 94 to 99 ([IRS Publication 4757](https://www.irs.gov/pub/irs-pdf/p4757.pdf); [IRM 3.21.263](https://www.irs.gov/irm/part3/irm_03-021-263r), which reserves 89 and 93 for other programs). It is off by default so that a range the IRS issues after this release is still detected.

Adoption Taxpayer Identification Numbers (ATINs) also begin with 9, and their fourth and fifth digits are always 93 ([IRM 3.13.40](https://www.irs.gov/irm/part3/irm_03-013-040)). In the default mode an ATIN is reported as `itin`; with `onlyValidRanges` it is dropped.

#### Overlap with other identifiers

The SSN identifier never reports a value beginning with 9, so a value is reported as `itin` or `ssn`, never both. An unformatted value is a bare nine-digit run, which other enabled filters may also match. The existing overlap rules and [span disambiguation](span-disambiguation.md) decide between them. For example, an unformatted value that also passes the ABA checksum, such as `912701206`, matches `bankRoutingNumber`, which starts at a higher confidence (0.95), so with both enabled, and without span disambiguation, it is reported as a bank routing number. An unformatted SSN behaves the same way.

The JSON key for the filter strategies list is `itinFilterStrategies`:

```json
"itin": {
  "onlyValidRanges": true,
  "itinFilterStrategies": [
    { "strategy": "LAST_4" }
  ]
}
```

`RANDOM_REPLACE` produces an ITIN in an IRS-issued range, written in the detected value's format.

---

### MAC Address

Detects network hardware MAC addresses in `XX:XX:XX:XX:XX:XX` or `XX-XX-XX-XX-XX-XX` format.

```csharp
Identifiers = new Identifiers { MacAddress = new MacAddress() }
```

---

### MBI

Detects Medicare Beneficiary Identifiers, reported as `mbi`, in the format CMS publishes: eleven characters, a digit from 1 to 9, letters in positions 2, 5, 8, and 9, a letter or digit in positions 3 and 6, and digits in the rest. The letters S, L, O, I, B, and Z are never used.

```json
"mbi": {
  "mbiFilterStrategies": [
    { "strategy": "REDACT" }
  ]
}
```

An MBI is detected unformatted (`1EG4TE5MK73`) or in the card's grouping (`1EG4-TE5-MK73`). Lower case is not detected. An MBI has no check digit, so another value in the same format is detected too.

`RANDOM_REPLACE` produces a value in the same format, with hyphens when the detected value has them.

---

### Medical Record Number

Detects medical record numbers, reported as `medical-record-number`: 6 to 12 letters, digits, and hyphens, with at least one digit, after a [cue word](#cue-word-options). In `MRN: 00482913`, only `00482913` is redacted. The default cue words are `MRN`, `MR #`, `med rec #`, `medical record #`, `medical record no.`, `medical record number`, `chart #`, and `chart number`.

Formats differ by hospital, so set `patterns` when yours is known. `patient ID` is not a default cue word, because some systems use it for other IDs; add it with `cueWords` if yours uses it for the medical record number.

```json
"medicalRecordNumber": {
  "patterns": ["\\b[0-9]{8}\\b", "\\bMR-[0-9]{6}\\b"],
  "cueWords": ["patient ID"],
  "medicalRecordNumberFilterStrategies": [
    { "strategy": "REDACT" }
  ]
}
```

---

### NPI

Detects US National Provider Identifiers, reported as `npi`: ten digits beginning with 1 or 2, such as `1234567893`.

```json
"npi": {
  "npiFilterStrategies": [
    { "strategy": "REDACT" }
  ]
}
```

The last digit must be the NPI check digit: the Luhn check digit of the number with the prefix `80840`, as CMS specifies. `1234567897` passes the plain Luhn check but is not an NPI, so it is not detected. An NPI written with separators is not detected.

`RANDOM_REPLACE` produces an NPI with a valid check digit.

---

### Passport Number

Detects US passport numbers, and other countries' passport numbers after a passport cue word.

| Number | Needs a cue word | Classification |
|---|---|---|
| Nine digits | No | `US` |
| A letter and eight digits: the US passport book issued since 2021, and the passport card | Yes, unless it is the whole input | `US` |
| A two-digit prefix (`01` to `17`, `20`, `21`, `30`, `40`, `50`, `60`, `80`, or `90`), then four to eight letters and digits: older US passport books | Yes, unless it is the whole input | `US` |
| Six to nine capital letters and digits with at least one digit, or one or two capital letters and up to nine digits: other countries, such as `AB123456` | Yes | None |

A cue word is one of the [contextual terms](#contextual-terms), such as `passport` or `passport_number`, within `windowSize` words before the number. Without one, codes such as the order number in `Order AB123456 shipped` have the same shape and are not detected. A code or an eight-digit date after a cue word is detected, as in `passport expires 20310415`.

The classification `US` (the `%l` of a redaction format) means that the value has the shape of a US passport number, not that the US issued it: other countries also use nine-digit numbers.

```csharp
Identifiers = new Identifiers { PassportNumber = new PassportNumber() }
```

---

### PhEye

Detects named entities using AI-powered NLP by connecting to a remote [PhEye](https://github.com/philterd/pheye) NER service.

```csharp
Identifiers = new Identifiers
{
    PhEyes = new List<PhEye>
    {
        new PhEye
        {
            PhEyeConfiguration = new PhEyeConfiguration
            {
                Endpoint = "http://localhost:8080",
                BearerToken = "your-api-token",  // Optional
                Timeout = 30,
                Labels = new List<string> { "PERSON", "ORG", "LOC" }
            }
        }
    }
}
```

JSON configuration:

```json
"identifiers": {
  "pheyes": [
    {
      "phEyeConfiguration": {
        "endpoint": "http://localhost:8080",
        "bearerToken": "your-api-token",
        "timeout": 30,
        "labels": ["PERSON", "ORG", "LOC"]
      }
    }
  ]
}
```

> The redaction policy schema also declares `identifiers.person`, a deprecated alias carrying a single
> PhEye configuration rather than a list. A policy using it still loads: the entry is folded into
> `pheyes`, after any declared there. It is written back as `pheyes`, so a policy that goes in with
> `person` comes out with the canonical key. The key is accepted in JSON only: there is no public
> `Identifiers` property for it, so code sets `PhEyes`.

**Configuration Options:**

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `endpoint` | `string` | `"http://localhost:8080"` | Base URL of the PhEye service |
| `bearerToken` | `string?` | `null` | Bearer token for authentication |
| `timeout` | `int` | `30` | Request timeout in seconds |
| `labels` | `string[]` | `["Person"]` | Entity labels to detect |

**Detected Entity Types:**
- `PERSON` / `PER` → Mapped to `FilterType.Person`
- `LOCATION` / `LOC` → Mapped to `FilterType.LocationCity`
- `ORGANIZATION` / `ORG` → Mapped to `FilterType.Other`
- `MISC` → Mapped to `FilterType.Other`

For detailed documentation, see [PhEye Filter Usage](pheye-filter-usage.md).

---

### Phone Number

Detects US and international phone numbers in a variety of formats, backed by Google's [libphonenumber](https://github.com/google/libphonenumber) (the `libphonenumber-csharp` port). Text is scanned with a default region of `US`, so North American Numbering Plan numbers (`(555) 123-4567`, `+1 555 123 4567`, `555.123.4567`) and any `+`-prefixed international number (`+44 20 7946 0958`, `+33 1 42 68 53 00`, `+91 98765 43210`, `+49 30 901820`) are detected regardless of region.

```csharp
Identifiers = new Identifiers { PhoneNumber = new PhoneNumber() }
```

| Property | JSON key | Default | Description |
|---|---|---|---|
| `Region` | `region` | `US` | The region(s), ISO 3166-1 alpha-2, used to interpret numbers written without an international `+` country code. Numbers with a `+` prefix are detected regardless of this value. |
| `Leniency` | `leniency` | `POSSIBLE` | How strictly a candidate must form a phone number to be detected: `POSSIBLE`, `VALID`, `STRICT_GROUPING` or `EXACT_GROUPING`. See [Leniency](#leniency). |

To detect national-format numbers from other countries, set one region or several. Each configured region is scanned and the results are merged, with overlapping matches de-duplicated:

```csharp
Identifiers = new Identifiers
{
    PhoneNumber = new PhoneNumber { Region = new List<string> { "US", "GB", "FR" } }
}
```

In a JSON policy, `region` takes either a single string or an array of strings:

```json
{
   "identifiers": {
      "phoneNumber": {
         "region": ["US", "GB", "FR"],
         "phoneNumberFilterStrategies": [{"strategy": "REDACT"}]
      }
   }
}
```

Region codes are matched exactly, so use the uppercase ISO 3166-1 alpha-2 form (`GB`, not `gb`). An unrecognized code leaves national-format numbers undetected; only `+`-prefixed numbers are found.

#### A bare `1` country code

By default a candidate is detected when libphonenumber's possible-number check accepts it: its length must be possible for the region (see [Leniency](#leniency) for stricter checks). Without a `+`, libphonenumber reads a leading `1` as the country code and then strips an area code's leading `1` as a national prefix, which leaves too few digits. So when a configured region uses country code 1 (`US`, `CA`, and the other North American Numbering Plan regions), a bare `1` followed by a number punctuated with the same separator throughout is also read as `+1`. `1-112-997-5633`, `1 112 997 5633`, `1.112.997.5633`, and `1-109-299-5128 x512` are each detected as one span covering the whole number, as `+1 112-997-5633` is. Area codes cannot begin with 0 or 1, so none of these is a valid number, and none is detected with `leniency` set to `VALID` or stricter.

A `1` punctuated differently from the number is not read as a country code, so `Item 1 112-997-5633` and `1 (112) 997-5633` produce `112-997-5633` and `(112) 997-5633`. A number with no separators, such as `11129975633`, is not detected. With no country code 1 region configured, no `1` is read this way.

> The `region` property requires redaction policy schema 1.2.0.

#### A period that ends a sentence

libphonenumber reads `.` and whitespace as separators, so a number at the end of a sentence and a number at the start of the next one could be read as one phone number. A period after a digit and before whitespace, including a non-breaking space, ends a number when at least 7 digits of the number come before it, not counting a `+` country code or, with a country code 1 region, a leading `1`. So `SSN 123-45-6789. 57-year-old male.` has no phone number, and in `Call 412-555-0187. 57 people called.` only `412-555-0187` is detected. Numbers that end consecutive sentences, as in `Call (412) 555-0187. 412-555-0188. 78 people.`, are each detected. With fewer digits the period is read as a separator, so `412. 555. 0187`, `412. 555-0187` and `(412) 555. 0187` are each detected as one number.

#### Leniency

`leniency` sets the [libphonenumber leniency](https://github.com/google/libphonenumber) every scan uses. Each level detects a subset of what the one before it detects:

| Value | Detects |
|---|---|
| `POSSIBLE` | Numbers whose length is possible for the region. The default. |
| `VALID` | Numbers that are valid for the region, such as a US number whose area code exists. |
| `STRICT_GROUPING` | Valid numbers whose digits are grouped as the region groups them, or not grouped at all. `202 55 50182` is not detected. |
| `EXACT_GROUPING` | Valid numbers grouped exactly as the region formats them, or not grouped at all. `202-5550182` is not detected. |

`POSSIBLE` can report short numeric values as phone numbers, particularly when several regions are configured. With `region` set to `["US", "GB", "DE"]`, the year in `Oct 9, 2026` is reported under `POSSIBLE` and not under `VALID`:

```json
{
   "identifiers": {
      "phoneNumber": {
         "region": ["US", "GB", "DE"],
         "leniency": "VALID",
         "phoneNumberFilterStrategies": [{"strategy": "REDACT"}]
      }
   }
}
```

A stricter leniency reduces false positives and can also miss real numbers in a range newer than the bundled libphonenumber metadata, or written in an unusual format, so validate the setting against your own data. Values are case-sensitive; any other value is rejected when the policy is loaded. Confidence scores do not depend on the leniency.

> The `leniency` property requires Philterd.PhiSql 1.5.0 (redaction policy schema 1.3.0).

---

### Phone Number Extension

Detects phone number extensions (e.g. `ext. 1234`, `x1234`).

```csharp
Identifiers = new Identifiers { PhoneNumberExtension = new PhoneNumberExtension() }
```

---

### SSN

Detects US Social Security Numbers in `NNN-NN-NNNN` format. The regex excludes invalid ranges (`000`, `666`, and `900` to `999` area codes; `00` group; `0000` serial). A value beginning with 9 is never reported as an SSN; it is the [ITIN](#itin) identifier's.

```csharp
Identifiers = new Identifiers { Ssn = new Ssn() }
```

#### Relationship to the EIN identifier

This identifier covers the Social Security Number forms only: `NNN-NN-NNNN`, the same digits
separated by whitespace, and the bare nine-digit run. It does not detect the `NN-NNNNNNN` taxpayer
identification number format, where the hyphen falls after the second digit. That shape belongs to
the [EIN](#ein) identifier and is reported as `ein`.

#### Accepted separators

The three groups of an identifier may be separated by any of the following:

- Nothing at all, as in `123456789`.
- One hyphen, optionally followed by horizontal whitespace. Alongside the ASCII hyphen-minus, the
  soft hyphen (U+00AD), the dashes U+2010 through U+2015 (which include the non-breaking hyphen
  U+2011), the minus sign (U+2212), and the small and fullwidth hyphen-minus forms (U+FE58, U+FE63,
  U+FF0D) are all accepted.
- One horizontal whitespace character on its own: a space, a tab, or a non-breaking space, for
  example.
- A hyphen followed by a line break, so an identifier wrapped across two lines is still detected.
  Both `\n` and `\r\n` count as the break, and horizontal whitespace may sit on either side of it,
  so an indented continuation line works.

Both separators must be the same kind: both hyphens (wrapped or not), both single horizontal
whitespace characters, or both absent. So `123-45-6789`, `123 45 6789`, and `123456789` are
detected, but `123-456789`, `12345-6789`, and `123 45-6789` are not. This keeps a ZIP+4 code such as
`52168-1208` from being reported as an SSN. The two hyphens may be different hyphen characters, such
as an ASCII hyphen and a non-breaking hyphen. The [ITIN](#itin) and [Canada SIN](#canada-sin)
identifiers follow the same rule.

The input is not normalized, so span offsets index into the original text and a span covers the
complete identifier, line break included.

A match may not begin or end partway through a run of ASCII letters, digits, or underscores. Other
characters, including non-ASCII letters and digits, do not block a match, so an identifier embedded
in non-Latin text is still detected.

#### SSNs with nothing between them

Up to eight SSNs written with nothing between them, such as `123-45-6789123-45-6789`, are detected
as one span covering the run, since there is no boundary to split on. Each SSN in the run follows
the separator rule on its own, so `123-45-6789123456789` is also a run. SSNs with anything between
them, such as `123-45-6789 123-45-6789` or `123-45-6789, 123-45-6789`, produce one span each. A digit
run that does not divide evenly into SSNs, such as a 20-digit account number, produces no span.

#### One digit to a box

An SSN written one digit to a box, as in the SSN fields on Form 1040, comes out of a PDF with a space
between every digit: `5 1 2 4 8 7 3 2 9`. Nine digits with one horizontal whitespace character
between each are detected, with the same range exclusions. Apart from fields side by side, described
below, a match may not be part of a longer run of digits written that way, so ten such digits produce
no span. The [ITIN](#itin) identifier detects nine such digits beginning with 9 the same way.

A form can also separate the groups of boxes. The gap between groups may be two or three horizontal
whitespace characters (`5 1 2  4 8  7 3 2 9`), or a hyphen with an optional space on each side
(`5 1 2 - 4 8 - 7 3 2 9`). Any of the hyphen substitutes is accepted, including the en dash that Form
W-7 prints between the boxes of an ITIN. Both gaps must be the same. These spans have a confidence of
`0.75`.

Fields side by side, as in the dependents table on Form 1040, can read as one run with a single space
between every digit: `5 1 2 4 8 7 3 2 9 2 1 7 4 5 6 8 0 3`. A run of 18, 27, or 36 digits is detected as
two, three, or four values, each with its own span, when every nine digits in it are a valid SSN or an
ITIN. The `ssn` identifier reports the SSNs and `itin` the ITINs, so enable both to redact a run that has
both. A run of any other length, or with a value that fails the checks, is not detected.

Most rows of exactly 18, 27, or 36 single digits, such as scores in a table, also divide this way, so
these spans have a confidence of `0.7`. A strategy condition on `confidence` can leave them out. A
contextual term near a value raises the confidence of either form by `0.05`.

#### Intentional exclusions

These forms produce no span, each by design:

- A line break with no hyphen before it. Accepting one would read three unrelated numbers on three
  lines as a single identifier.
- A line break inside a group of digits, such as `078-05-11` with `20` on the next line.
- Non-ASCII digits, including the fullwidth and Arabic-Indic forms.
- More than one whitespace character between two groups that no hyphen separates, unless the number is
  written [one digit to a box](#one-digit-to-a-box). Whitespace following a hyphen is not limited, so
  `078-  05-  1120` is detected.
- Whitespace before the hyphen, as in `078 - 05 - 1120`, with the same exception.
- Two separators of different kinds, as in `123-456789`, `12345-6789` (a ZIP+4 shape), or
  `123 45-6789`.
- More than eight SSNs with nothing between them. The repetition is bounded, as in Phileas for Java,
  so the whole run is left undetected.

The JSON key for the filter strategies list is `ssnFilterStrategies`:

```json
"ssn": {
  "ssnFilterStrategies": [
    { "strategy": "MASK" }
  ]
}
```

---

### Street Address

Detects US street addresses (e.g. `123 Main St`, `456 Oak Ave Apt 7`).

A period after an abbreviated street type is part of the address, also at the end of a sentence, so in
`Mail it to 4567 Oak Ave.` the span is `4567 Oak Ave.`, whatever `config.postFilters.removeTrailingPeriods` is. A period after
a full street type ends the sentence and is left out, so in `Please use 123 Main Street.` the span is `123 Main Street`,
unless a unit with a number follows it, as in `123 Main Street. Apt 4B`.

A direction after the street type is part of the address, written as `NW`, `N.W.`, or `Northwest`.

An address is found only on one line, except that a unit alone on the next line, such as `Apt 4B`, is part of it. An address
that wraps in the middle, such as `214 Juniper` on one line and `Court` on the next, is not found.

```csharp
Identifiers = new Identifiers { StreetAddress = new StreetAddress() }
```

---

### Tracking Number

Detects parcel tracking numbers from UPS, FedEx, and USPS. A number is matched only as a whole: a run of letters
or digits that no format matches in full, such as a 17-digit number, is not matched rather than redacted in part.

```csharp
Identifiers = new Identifiers { TrackingNumber = new TrackingNumber() }
```


| Property | JSON key | Default | Description |
|---|---|---|---|
| `Ups` | `ups` | `true` | Detect UPS numbers: `1Z` and sixteen letters or digits, `T` and ten digits, or 26 digits. |
| `Fedex` | `fedex` | `true` | Detect FedEx numbers: 12, 15, 20, or 22 digits. |
| `Usps` | `usps` | `true` | Detect USPS numbers: 22 or 24 digits starting `92` to `95`, 16 digits starting `70`, `14`, `23`, or `03`, two letters, nine digits, and two letters (`EA123456789US`), or 26, 28, 30, or 34 digits. |
| `AllowSpaces` | `allowSpaces` | `false` | Also detect a number written in space-separated groups. |

Letters match in either case. Each span's classification is the carrier whose format matched: `ups`, `fedex`,
or `usps`. A 22-digit number starting `92` to `95` matches both a FedEx and a USPS format and is reported as
`fedex`; a 26-digit number matches both a UPS and a USPS format and is reported as `ups`, as in Phileas for Java.
A 20-digit USPS number starting `92` to `95` written in five groups of four (`9400 1000 0000 0000 0000`) is
detected whether or not `allowSpaces` is set.

The formats match Phileas for Java, with two deliberate differences:

- A bare 9-digit number is not detected. Phileas for Java treats one as a UPS number, which also matches SSNs
  written without dashes, ZIP+4 codes, and other 9-digit identifiers.
- A UPS `T` number must have ten digits after the `T`. Phileas for Java also accepts letters there, which matches
  ordinary words such as "Temperature".

With `allowSpaces` set, the USPS international format allows a space between its letters and digits, so two
two-letter words around a 9-digit number can match: `is 123456789 on` is redacted as one tracking number,
words included. Phileas for Java behaves the same way.

The grouped USPS form matches exactly five groups of four. Without `allowSpaces`, a grouped number with more
groups after them is redacted up to the fifth group and the rest is left: `9400 1000 0000 0000 0000 0000` keeps
its last `0000`. With `allowSpaces` set, the same number is redacted whole when its length matches a format, as
this 24-digit one does. Phileas for Java behaves the same way.

---

### URL

Detects HTTP, HTTPS and FTP URLs. A host that is an IPv4 address is detected without a scheme, with or without a port and
path, as in `192.168.1.1:80/page.html`. So an IPv4 address on its own is also a URL.

A span ends at the last character that belongs to the URL, so a trailing `/`, `&` or `#` is kept.
Punctuation that prose puts after a URL is not, so `see http://example.com/page.` redacts the URL and
leaves the sentence's period behind. This holds for punctuation outside ASCII too, including the
ideographic full stop and comma, so a URL in Japanese or Chinese text is not extended by the sentence
mark that follows it. Punctuation inside a path is untouched either way, so `/a/b.html` and `?q=1,2`
are matched whole.

```csharp
Identifiers = new Identifiers { Url = new Url() }
```


| Property | JSON key | Default | Description |
|---|---|---|---|
| `RequireHttpWwwPrefix` | `requireHttpWwwPrefix` | `true` | Require a `http://`, `https://` or `www.` prefix. Set to `false` to also detect a bare host such as `example.com/page`, which is detected at a lower confidence. |

---

### VIN

Detects 17-character Vehicle Identification Numbers. The check digit is not checked, so a mistyped VIN, or one from a country
that does not use check digits, is also detected. Phileas for Java leaves out a VIN whose check digit is wrong.

```csharp
Identifiers = new Identifiers { Vin = new Vin() }
```

---

### ZIP Code

Detects 5-digit US ZIP codes and ZIP+4 codes (e.g. `12345`, `12345-6789`).

Five digits joined by a hyphen to a letter or digit before them, as in a case number such as `2026-00847` or a reference code such as `FR-48213`, are part of a longer identifier and are not detected as a ZIP code. The non-breaking hyphen and the other hyphens that join digits into one token are treated the same way. Both ZIP codes of a range such as `02116-02118` are still detected.

```csharp
Identifiers = new Identifiers { ZipCode = new ZipCode() }
```

| Property | JSON key | Default | Description |
|---|---|---|---|
| `RequireDelimiter` | `requireDelimiter` | `false` | When `true`, the +4 extension must be dash-separated (`12345-6789`); an undelimited 9-digit run is not treated as a ZIP+4. |
| `Validate` | `validate` | `false` | When `true`, ZIP codes not present in the bundled census data are not redacted. |

```csharp
Identifiers = new Identifiers
{
    ZipCode = new ZipCode { Validate = true, RequireDelimiter = true }
}
```

> The ZIP code strategies list uses the (singular) JSON key `zipCodeFilterStrategy`. The `population` [filter condition](filter-conditions.md#population-conditions) also uses the bundled census data.

Two strategies apply only to ZIP codes: [`ZERO_LEADING`](filter-strategies.md#zero_leading) and [`SAFE_HARBOR`](filter-strategies.md#safe_harbor).

---

### Names and Locations (dictionary-backed)

`FirstName`, `Surname`, `City`, `County`, `State`, and `Hospital` detect entries from bundled reference dictionaries, or from a policy's own `terms`. Each supports `fuzzy` matching tuned by a `sensitivity` level and a `capitalized` flag.

```csharp
Identifiers = new Identifiers
{
    FirstName = new FirstName(),
    Surname   = new Surname(),
    City      = new City { Fuzzy = true },
    State     = new State(),
    Hospital  = new Hospital()
}
```

| Property | JSON key | Default | Description |
|---|---|---|---|
| `Terms` | `terms` | `null` | Terms to detect in place of the bundled list. `null` or an empty list uses the bundled list. |
| `Fuzzy` | `fuzzy` | `false` | Enable fuzzy (near-match) detection. |
| `Sensitivity` | `sensitivity` | `"auto"` | [Fuzzy sensitivity](#fuzzy-matching): `"off"`, `"low"`, `"medium"`, `"high"`, or `"auto"`. |
| `Capitalized` | `capitalized` | `false` | Only match terms that are capitalized in the input. |

The strategies list keys are `firstNameFilterStrategies`, `surnameFilterStrategies`, `cityFilterStrategies`, `countyFilterStrategies`, `stateFilterStrategies`, and `hospitalFilterStrategies` respectively.

The bundled lists are large, so with `fuzzy` on, `"medium"` and `"low"` also report many ordinary words that are close to
an entry, such as `the` and `and`. `"auto"`, the default, reports far fewer: a common English word is not taken as a
misspelling of a bundled entry, so `Please` is not reported, although it is one edit from the city `Pease`. `"auto"` misses
a misspelling that is lowercase, under 5 characters, or itself a common word, such as `Settle` for `Seattle`, and can still
report a capitalized word that is not in the list of common words, such as `Monday`. Terms given in `terms`, and custom
dictionaries, are not compared with the common words. Check the output against your own documents.

#### Entries that are common words

Many entries in the bundled lists are also common English words: about 1,300 cities, such as `Call`, `Oak`, and `Phoenix`, 270
counties, such as `Cook`, `Lake`, and `Orange`, 1,000 first names, such as `Will`, `May`, and `Grant`, and 23 surnames, such as
`Brown`, `Long`, and `Price`. One of these is reported only when it begins with a capital letter and the text around it shows
that it is used as a place or a name, so `Call the clinic.`, `The judge heard it.`, `She may pay the bill.`, and `The price is
long.` have none.

A **city** needs at least one of these:

- It follows `in`, `from`, `to`, `near`, `outside`, `toward`, `towards`, or `via`, as in `Born in Phoenix.`
- It is followed by a comma and a state name or two-letter abbreviation, as in `Mobile, Alabama` or `Reading, PA`.

Unlike a county or a name, a city that is a common word is not reported when it is alone on its line or in a table cell, after a
label such as `City:`, or before a state with no comma, as in `Phoenix AZ`. For text such as address tables, give the cities you
need as terms of a [custom dictionary](#dictionary).

A **county** needs at least one of these:

- It comes before `County` or `Parish`, as in `Cook County`, or is in a list that does, as in `Cook, Lake, and Will counties`.
- It follows `County of`, `Counties of`, or a label such as `County:`.
- It follows `in`, `from`, `to`, `near`, `outside`, `toward`, `towards`, or `via`, as in `She lives in Cook.`
- It is followed by a comma and a state, as in `Bay, Florida` or `Cook Co., IL`.
- It is alone on its line, or between tabs or vertical bars, as in a table cell.

A **first name** or **surname** needs at least one of these:

- It is not the first word of a sentence, as in `We met Grant yesterday.` or `We met Robert Brown.`
- It comes before another capitalized word, an initial, or a number, as in `Will Quill signed.` or `Will T. Quill signed.`
- It comes before a comma and a name in the bundled lists, as in `Brown, Robert`.
- It follows a title or an initial, as in `Mr. Brown called.` or `J. Brown called.`
- It is alone on its line.
- It is usually a name when it is capitalized, such as `Rose`, `Mark`, `Smith`, or `Miller`.

A name in all capitals is reported when it is next to another word in all capitals, as in `ROBERT BROWN`, follows a title or a
colon, is alone on its line, or is usually a name. The first names `AB`, `ACE`, `ASA`, and `MI` are also abbreviations, so in all
capitals they are reported only after a title or next to a name in the bundled lists.

One of these words without such a context is not reported, such as `Phoenix` in `The Phoenix office is closed.`, `Cook` in
`Cook has a new courthouse.`, or `Grant` in `Grant called.` An ordinary word can still be reported where a place or a name could
be, such as `Paradise` in `Welcome to Paradise` or `Grant` in `The Grant Program`. To have it reported everywhere, give it as a term of a [custom dictionary](#dictionary). Other entries, such as
`Austin`, `Cochise`, `Robert`, and `Johnson`, are reported wherever they appear, in any case. This applies to exact and fuzzy matches of the
bundled lists, not to `terms`.

When long input is [split](policies.md#splitting), the context has to be in the same piece as the word. With `She is in` at the
end of one piece and `Cook today` at the start of the next, `Cook` is not reported.

#### Entries joined to other text

With `fuzzy` off, an entry in a bundled list is found when a colon, comma, semicolon, or slash joins it to other text, as in
`Name:John`, `Jones,Boston`, or `John/Jones`. A possessive `'s` can follow the entry, as in `John's` and `Name:John's`. Other punctuation, such as the hyphen in `Smith-Jones` or the period in
`Boston.pdf`, does not separate words, and neither does anything in text that looks like a web address or file path, such as
`example.com/boston` or `/home/boston`. The lists hold many ordinary words, which would be reported there. An entry that is a
common word still needs the context described above, and a month in a date, such as `12/May/2026`, is not reported.

A policy's own `terms` are found beside any punctuation, as in a [custom dictionary](#terms-joined-to-other-text).

#### Terms in place of the bundled list

With `terms`, only the given terms are detected, not the bundled list, and the span keeps the filter's type:

```json
"identifiers": {
  "surname": { "terms": ["Quorlan", "Thrandia"] }
}
```

With this policy, `Quorlan and Smith are here` becomes `{{{REDACTED-surname}}} and Smith are here`. Terms are plain
text, not regular expressions. They match as whole words, in any case unless `fuzzy` and `capitalized` are both `true`,
and the words of a multi-word term may be separated by any whitespace. To detect terms as well as the bundled list, use
a [custom dictionary](#dictionary) alongside the filter.

> **Note:** the redaction policy schema bundled with `Philterd.PhiSql` 1.7.0 (schema 1.4.0) does not define `terms` on
> these filters yet, so a JSON policy that sets it is refused by schema validation when it is loaded. Until the package
> is raised to a version whose schema defines it, set `Terms` on a policy built in code, or load the JSON with
> `PolicySerializer.DeserializeFromJson(json, validate: false)`.

---

### Custom Regex Identifiers

`CustomIdentifiers` lets you define your own regex-based identifiers. Each match is classified with the configured `classification`.

```csharp
Identifiers = new Identifiers
{
    CustomIdentifiers = new List<Identifier>
    {
        new Identifier
        {
            Classification = "employee-id",
            Pattern = @"\bEMP-\d{6}\b",
            CaseSensitive = true,
            GroupNumber = 0
        }
    }
}
```

| Property | JSON key | Default | Description |
|---|---|---|---|
| `Pattern` | `pattern` | `\b[A-Z0-9_-]{6,}\b` | The regular expression to match. |
| `Classification` | `classification` | `"custom-identifier"` | Label applied to matches. |
| `GroupNumber` | `groupNumber` | `0` | Capture group used as the matched text (`0` = whole match). |
| `CaseSensitive` | `caseSensitive` | `true` | Whether the regex is case-sensitive. |
| `CueWords` | `cueWords` | `null` | Cue words a value must follow to be identified. `null` identifies every match. |
| `Validator` | `validator` | `null` | A named post-match validator a match must pass. |

With `cueWords` set, a match counts only when one of the cue words lies within `windowSize` tokens before the
value (the capture group, when `groupNumber` is set), so `order 654321, control number: 123456` with
`"cueWords": ["Control number"]` redacts `123456` and leaves `654321`. Every value after a cue word within the
window is found, whatever its format; there is no list rule. A cue word matches case-insensitively as a whole
word, a multi-word cue word as a phrase, and may be followed by punctuation such as `:` or `#`, so
`Member#: 123456` matches the cue word `member #`. Punctuation ending the cue word is optional in the text, so
`serial no.` matches `Serial No:` and `Serial No`, and a cue word of punctuation alone, such as `#`, counts. A
token is a run of non-whitespace, except that `#` starts a new one, and a punctuation-only token counts toward
the window. The cue word itself is not redacted, and the span keeps the `id` filter type and the
configured `classification`. An empty list, or a blank cue word, is refused when the filter is built, since no
value could follow it. In a PDF the cue word may be on an earlier line of the same page; a page is filtered as
one text, so the window crosses line breaks but not pages. Word documents are filtered one paragraph at a time
and Excel workbooks one cell at a time, so a cue word in another paragraph or cell does not count, except a
column's header when `XlsxRedactor` is called with `useHeaderContext`. When a document is
[split](policies.md#splitting), the cue word has to be in the same piece as the value. When two custom identifiers with `cueWords` match
overlapping values, the one whose cue word is nearer is kept; see
[Overlapping spans](#overlapping-spans).

The strategies list key is `identifierFilterStrategies`. The JSON key for the list itself on `Identifiers` is `identifiers`.

> **Note:** the redaction policy schema bundled with `Philterd.PhiSql` 1.7.0 (schema 1.4.0) does not define
> `cueWords` on a custom identifier yet, so a JSON policy that sets it is refused by schema validation when it
> is loaded. Until the package is raised to a version whose schema defines it, set `CueWords` on a policy built
> in code, or load the JSON with `PolicySerializer.DeserializeFromJson(json, validate: false)`.

---

### Sections

`Sections` redact everything between a start pattern and an end pattern (inclusive of the markers).

```csharp
Identifiers = new Identifiers
{
    Sections = new List<Section>
    {
        new Section { StartPattern = "BEGIN PRIVATE", EndPattern = "END PRIVATE" }
    }
}
```

| Property | JSON key | Default | Description |
|---|---|---|---|
| `StartPattern` | `startPattern` | `null` | Regex marking the start of the section. |
| `EndPattern` | `endPattern` | `null` | Regex marking the end of the section. |

The strategies list key is `sectionFilterStrategies`. The JSON key for the list itself on `Identifiers` is `sections`.

---

## Enabling Multiple Identifiers

Any combination of identifiers can be enabled in a single policy:

```csharp
var policy = new Policy
{
    Name = "comprehensive",
    Identifiers = new Identifiers
    {
        Ssn          = new Ssn(),
        CreditCard   = new CreditCard(),
        EmailAddress = new EmailAddress(),
        PhoneNumber  = new PhoneNumber(),
        IpAddress    = new IpAddress(),
        Url          = new Url(),
        Date         = new Date()
    }
};
```

When spans from different identifier types overlap, the **longest** span wins; ties are broken by higher **confidence**, then higher **priority**, then earlier position. Set a `Priority` on an identifier to influence the outcome.
