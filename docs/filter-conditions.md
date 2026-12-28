# Filter Strategy Conditions

Filter strategy conditions allow you to apply different strategies based on the detected token's properties. Each strategy in a filter's `Strategies` list can include a `condition` property that determines when that strategy should be applied.

## Overview

When multiple strategies are defined for a filter, phileas-dotnet evaluates their conditions in order. The **first strategy whose condition evaluates to `true`** is applied, and a strategy with no condition always applies. If every strategy has a condition and none is satisfied, the value is **left unchanged** and no span is reported for it. A filter with no strategies at all uses the default `REDACT`.

## Supported Condition Fields

| Field | Type | Description | Example |
|---|---|---|---|
| `confidence` | `double` | The detection confidence score (0.0 to 1.0) | `confidence > 0.9` |
| `context` | `string` | The context name passed to `FilterService.Filter()` | `context == "medical"` |
| `token` | `string` | The detected text value | `token startswith "555"` |
| `token` with a number | `number` | The age in years, on the `age` filter only. See [Ages](#ages) | `token > 89` |
| `type` | `string` | The classification type (e.g., `PER`, `LOC`) | `type == "PER"` |
| `population` | `number` | Census population of the detected ZIP code (looks the token up in the bundled census data) | `population > 50000` |

## Supported Operators

### Comparison Operators

| Operator | Description | Example |
|---|---|---|
| `==` or `is` | Equals | `confidence == 0.95` |
| `!=` or `is not` | Not equals | `context is not "public"` |
| `>` | Greater than | `confidence > 0.8` |
| `<` | Less than | `confidence < 0.5` |
| `>=` | Greater than or equal | `confidence >= 0.9` |
| `<=` | Less than or equal | `confidence <= 0.7` |

### String Operators

| Operator | Description | Example |
|---|---|---|
| `startswith` | String starts with | `token startswith "123"` |

`token` with a quoted value and `context` compare text, so they support only `==`, `!=`, `is`, `is not`, and `startswith`. `startswith` is case-sensitive, and the others ignore case: `token == "PAT@example.com"` matches `pat@example.com`, and `token startswith "PAT"` does not.

### Logical Operators

| Operator | Description | Example |
|---|---|---|
| `and` | Logical AND | `confidence > 0.8 and context == "medical"` |

**Note:** Multiple conditions can be combined with `and`. All conditions must be true for the strategy to apply.

## Basic Examples

### Confidence-Based Filtering

Apply different strategies based on detection confidence:

```csharp
using Phileas.Policy;
using Phileas.Policy.Filters;
using Phileas.Policy.Filters.Strategies;

var policy = new Policy
{
    Name = "confidence-policy",
    Identifiers = new Identifiers
    {
        PhoneNumber = new PhoneNumber
        {
            Strategies = new List<PhoneNumberFilterStrategy>
            {
                // High confidence: full redaction
                new PhoneNumberFilterStrategy
                {
                    Strategy = "REDACT",
                    Condition = "confidence >= 0.95"
                },
                // Medium confidence: mask
                new PhoneNumberFilterStrategy
                {
                    Strategy = "MASK",
                    Condition = "confidence >= 0.8"
                },
                // Low confidence: keep last 4 digits
                new PhoneNumberFilterStrategy
                {
                    Strategy = "LAST_4"
                }
            }
        }
    }
};

var result = new FilterService().Filter(policy, "context", 0, "Call 555-867-5309");
```

### Context-Based Filtering

Apply different strategies depending on the context:

```csharp
var policy = new Policy
{
    Name = "context-policy",
    Identifiers = new Identifiers
    {
        EmailAddress = new EmailAddress
        {
            Strategies = new List<EmailAddressFilterStrategy>
            {
                // Fully redact in medical context
                new EmailAddressFilterStrategy
                {
                    Strategy = "REDACT",
                    Condition = "context == \"medical\""
                },
                // Mask in internal context
                new EmailAddressFilterStrategy
                {
                    Strategy = "MASK",
                    Condition = "context == \"internal\""
                },
                // Leave unchanged in public context
                new EmailAddressFilterStrategy
                {
                    Strategy = "SAME"
                }
            }
        }
    }
};

// Medical context - email will be redacted
var result1 = new FilterService().Filter(policy, "medical", 0, "Contact: john@example.com");
// Output: "Contact: {{{REDACTED-email-address}}}"

// Public context - email unchanged
var result2 = new FilterService().Filter(policy, "public", 0, "Contact: john@example.com");
// Output: "Contact: john@example.com"
```

### Token-Based Filtering

Apply strategies based on the token's value:

```csharp
var policy = new Policy
{
    Name = "token-policy",
    Identifiers = new Identifiers
    {
        Ssn = new Ssn
        {
            Strategies = new List<SsnFilterStrategy>
            {
                // Redact SSNs starting with 123
                new SsnFilterStrategy
                {
                    Strategy = "REDACT",
                    Condition = "token startswith \"123\""
                },
                // Hash all other SSNs
                new SsnFilterStrategy
                {
                    Strategy = "HASH_SHA256_REPLACE"
                }
            }
        }
    }
};

var result1 = new FilterService().Filter(policy, "ctx", 0, "SSN: 123-45-6789");
// Output: "SSN: {{{REDACTED-ssn}}}"

var result2 = new FilterService().Filter(policy, "ctx", 0, "SSN: 987-65-4321");
// Output: "SSN: a1b2c3d4..." (SHA-256 hash)
```

## Advanced Examples

### Combined Conditions

Use multiple conditions with `and`:

```csharp
var policy = new Policy
{
    Name = "combined-policy",
    Identifiers = new Identifiers
    {
        ZipCode = new ZipCode
        {
            Strategies = new List<ZipCodeFilterStrategy>
            {
                // Replace with 00000 for high-confidence medical data
                new ZipCodeFilterStrategy
                {
                    Strategy = "STATIC_REPLACE",
                    StaticReplacement = "00000",
                    Condition = "confidence >= 0.9 and context == \"medical\""
                },
                // Mask for medium confidence
                new ZipCodeFilterStrategy
                {
                    Strategy = "MASK",
                    Condition = "confidence >= 0.7"
                },
                // Leave others unchanged
                new ZipCodeFilterStrategy
                {
                    Strategy = "SAME"
                }
            }
        }
    }
};
```

### Type-Based Filtering

Filter based on classification type (useful for named entity recognition):

```csharp
var policy = new Policy
{
    Name = "type-policy",
    Identifiers = new Identifiers
    {
        PhEyes = new List<PhEye>
        {
            new PhEye
            {
                Strategies = new List<PhEyeFilterStrategy>
                {
                    // Replace person names with consistent pseudonyms
                    new PhEyeFilterStrategy
                    {
                        Strategy = "RANDOM_REPLACE",
                        Condition = "type == \"PER\""
                    },
                    // Redact locations
                    new PhEyeFilterStrategy
                    {
                        Strategy = "REDACT",
                        Condition = "type == \"LOC\""
                    },
                    // Leave other types unchanged
                    new PhEyeFilterStrategy
                    {
                        Strategy = "SAME"
                    }
                }
            }
        }
    }
};
```

### Multi-Level Security

Different strategies for different security levels:

```csharp
var policy = new Policy
{
    Name = "security-levels",
    Identifiers = new Identifiers
    {
        CreditCard = new CreditCard
        {
            Strategies = new List<CreditCardFilterStrategy>
            {
                // Top secret: hash everything
                new CreditCardFilterStrategy
                {
                    Strategy = "HASH_SHA256_REPLACE",
                    Condition = "context == \"top-secret\""
                },
                // Confidential: show last 4
                new CreditCardFilterStrategy
                {
                    Strategy = "LAST_4",
                    Condition = "context == \"confidential\""
                },
                // Internal: mask
                new CreditCardFilterStrategy
                {
                    Strategy = "MASK",
                    Condition = "context == \"internal\""
                },
                // Public: full redaction
                new CreditCardFilterStrategy
                {
                    Strategy = "REDACT"
                }
            }
        }
    }
};
```

## JSON Configuration

Conditions can also be specified in JSON policy files:

```json
{
  "identifiers": {
    "emailAddress": {
      "emailAddressFilterStrategies": [
        {
          "strategy": "MASK",
          "condition": "confidence > 0.8 and context == \"internal\""
        }
      ]
    }
  }
}
```

## Condition Evaluation Rules

1. **Order Matters**: Strategies are evaluated in the order they appear in the list. The first matching condition wins.

2. **Default Strategy**: When every detected value must be transformed, end the list with a strategy that has no condition, such as `REDACT`. Without one, a value that satisfies none of the conditions is left unchanged.

3. **Case Insensitivity**: Field names and operators are case-insensitive (`CONFIDENCE`, `confidence`, and `Confidence` all work).

4. **String Quoting**: String values must be enclosed in double quotes: `context == "medical"`.

5. **Invalid Conditions**: A condition that does not parse is rejected when the policy is loaded. See [Rejected conditions](#rejected-conditions).

6. **Numbers**: A number is written with a `.` as the decimal point in every culture: `confidence > 0.9`.

## Classes

On the `date` filter, `token is` and `token is not` with a class test what kind of date was detected, from the words near it, rather than its text:

| Class | Satisfied when the words near the date include |
|---|---|
| `"birthdate"` | `dob`, `birth`, or `born`, including in longer words and phrases such as `birthday` and `date of birth` |
| `"deathdate"` | `died`, `death`, or `passed away`, including in longer words and phrases such as `death date` and `died on` |
| `"birthdate or deathdate"` | Either |

This policy reduces birth dates to the year and redacts every other date:

```json
{
  "identifiers": {
    "date": {
      "dateFilterStrategies": [
        { "strategy": "TRUNCATE_TO_YEAR", "condition": "token is \"birthdate\"" },
        { "strategy": "REDACT" }
      ]
    }
  }
}
```

PhiSQL's `TOKEN IS BIRTHDATE` compiles to this condition. The results match Phileas for Java's.

- The words searched are the filter's `windowSize` (default 5) words on each side of the date. Case, digits, and punctuation are ignored.
- A date with no such word nearby is in neither class, so a birth date written without one falls through to the next strategy. End the list with a strategy that is safe for a birth date.
- A date near both kinds of word is in both classes.
- The words are found inside other words too: `Adobe` contains `dob`, so a date near it counts as a birth date.
- The class must be in double quotes, in any case. On any filter but `date` it is rejected.

The classes `residential`, `organizational`, `role-unknown`, `minor`, `adult`, and `age-unknown` are not supported yet. A policy that uses `is` or `is not` on `token` with one of them is rejected, in any case and with a space or an underscore in place of a hyphen.

To compare the token's text with one of these words, use `==` or `!=`: `token == "minor"`. With any other quoted value, `token is` and `token is not` compare the text, as `==` and `!=` do.

## Ages

On the `age` filter, `token` compared with a number without quotes compares the age in years, with `==`, `!=`, `>`, `<`, `>=`, and `<=`. A quoted value, as in `token == "47 years old"`, compares the text.

HIPAA Safe Harbor (45 CFR 164.514(b)(2)(i)(C)) requires ages over 89 to be aggregated into a single category of 90 or older. This policy replaces those ages with `90 or older` and leaves younger ones in the text:

```json
{
  "identifiers": {
    "age": {
      "ageFilterStrategies": [
        { "strategy": "STATIC_REPLACE", "staticReplacement": "90 or older", "condition": "token > 89" }
      ]
    }
  }
}
```

`The patient is 93 years old.` becomes `The patient is 90 or older.` The whole detected text is replaced, including a keyword, so `Age: 93` becomes `90 or older`. To redact the younger ages, add a strategy with no condition after this one.

- `47 years old`, `47yo`, `61 y/o`, `Age: 47`, and `aged 47` compare as the number in them. Decimals are kept: `3.5 years old` satisfies `token > 3`.
- A spelled-out age compares as its number: `one hundred and two years old` is 102.
- An age after a keyword is in months, weeks, or days when the next word says so (`months`, `mos`, `mo`, `mths`, `weeks`, `wks`, `days`, and their singulars). `aged 18 months` compares as 1.5, although only `aged 18` is detected and replaced.
- A run or range, such as `aged 39 and 95` or `ages 18-95`, satisfies a comparison when any of its ages does, and is replaced as a whole.
- An age whose number cannot be read satisfies no comparison.

On any other filter, comparing `token` with a number is rejected. An age is compared as Phileas for Java compares it, but the two do not detect exactly the same ages: `age 1100 months` is not detected here, because a number after a keyword must be 125 or less.

## Rejected conditions

Every strategy condition is checked when the policy is loaded, by `PolicySerializer.DeserializeFromJson` (with or without schema validation) and by `FilterService.Filter` for a policy built in code. A condition that does not parse throws `PolicyValidationException` before any text is filtered. A condition is never treated as satisfied unless it parses. `PUT /policies/{name}` returns `400` with the same detail.

Each entry in `PolicyValidationException.Errors` names the strategy by its JSON path, then its `id` when it has one, and says why. A strategy given under a deprecated key is reported under the key it is read into: `person` as `pheyes`, `dictionary` as `dictionaries`, and `zipCodeFilterStrategy` as `zipCodeFilterStrategies`. The condition itself is never included, since it can hold a value from the data being redacted:

```
/identifiers/ssn/ssnFilterStrategies/0 (id "ssn-last4"): the condition joins comparisons with 'or', which is not supported; only 'and' is
```

These are rejected:

| Condition | Why | Write instead |
|---|---|---|
| `confidence > 0.5 or confidence < 0.1` | `or` and `\|\|` are not supported | One strategy per alternative, in order |
| `confidence > 0.9 && context == "medical"` | `&&` is not supported | `confidence > 0.9 and context == "medical"` |
| `confidence = 0.9` | `=` is not an operator | `confidence == 0.9` |
| `(confidence > 0.5)` | Parentheses are not supported | `confidence > 0.5` |
| `token is birthdate` | A [class](#classes) is written in quotes | `token is "birthdate"` |
| `token is "birthdate"` on a filter other than `date` | The date [classes](#classes) apply only to dates | `token == "birthdate"` to compare the text |
| `token is not "residential"` | This [class](#classes) is not supported yet | Remove the condition, or match the token another way |
| `token == 90210` on a filter other than `age` | A number is compared with an [age](#ages) | `token == "90210"` to compare the text |
| `token > "89"`, `context > "a"` | Text has no useful order: `"100"` comes before `"89"` | `token > 89` to compare an [age](#ages) |
| `context == 5` | `context` is text | `context == "5"` |
| `token startswith 9`, `token is 90` | A number takes only `==`, `!=`, `>`, `<`, `>=`, and `<=` on `token` | `token startswith "9"`, `token == 90` |
| `confidence > "high"`, `population == "many"` | `confidence` and `population` compare numbers | A number, unquoted |
| `confidence startswith 5` | `startswith` applies to `token` and `context` | A comparison operator |
| `type > "PER"` | `type` supports only `==`, `!=`, `is`, and `is not` | An equality operator |
| `name == "x"` | `name` is not a field | `token`, `context`, `confidence`, `population`, or `type` |

## Common Patterns

### Progressive Disclosure

Show more detail as confidence decreases:

```csharp
Strategies = new List<SsnFilterStrategy>
{
    new SsnFilterStrategy { Strategy = "REDACT", Condition = "confidence >= 0.95" },
    new SsnFilterStrategy { Strategy = "LAST_4", Condition = "confidence >= 0.8" },
    new SsnFilterStrategy { Strategy = "SAME" }
}
```

### Context-Specific Handling

Different behavior for different contexts:

```csharp
Strategies = new List<PhoneNumberFilterStrategy>
{
    new PhoneNumberFilterStrategy { Strategy = "REDACT", Condition = "context == \"public\"" },
    new PhoneNumberFilterStrategy { Strategy = "HASH_SHA256_REPLACE", Condition = "context == \"audit\"" },
    new PhoneNumberFilterStrategy { Strategy = "SAME", Condition = "context == \"internal\"" }
}
```

### Token Pattern Matching

Special handling for specific patterns:

```csharp
Strategies = new List<IpAddressFilterStrategy>
{
    new IpAddressFilterStrategy { Strategy = "SAME", Condition = "token startswith \"192.168\"" },
    new IpAddressFilterStrategy { Strategy = "SAME", Condition = "token startswith \"10.\"" },
    new IpAddressFilterStrategy { Strategy = "HASH_SHA256_REPLACE" }
}
```

## Population Conditions

The `population` field applies to **ZIP code** tokens. phileas-dotnet looks the detected ZIP code up in its bundled US census population data and compares the result against the configured value. A ZIP code that is not present in the census data **fails** the condition.

```csharp
var policy = new Policy
{
    Name = "population-policy",
    Identifiers = new Identifiers
    {
        ZipCode = new ZipCode
        {
            Strategies = new List<ZipCodeFilterStrategy>
            {
                // Only redact ZIP codes for places with a small population (more identifying).
                new ZipCodeFilterStrategy
                {
                    Strategy = "REDACT",
                    Condition = "population < 20000"
                },
                // Leave large-population ZIP codes unchanged.
                new ZipCodeFilterStrategy { Strategy = "SAME" }
            }
        }
    }
};
```

## Limitations

- **OR Operator**: Only `and` is supported for combining conditions; a condition using `or` is rejected. Use multiple strategies for OR logic.
- **Complex Expressions**: Parentheses and nested conditions are not supported, and are rejected.
- **Regular Expressions**: The `token` field supports `startswith` but not full regex matching.

## See Also

- [Filter Strategies](filter-strategies.md) - Available strategy types
- [Policies](policies.md) - Policy configuration
- [API Reference](api-reference.md) - FilterService methods
