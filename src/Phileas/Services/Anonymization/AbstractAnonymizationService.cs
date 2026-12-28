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
using Phileas.Data;

namespace Phileas.Services.Anonymization;

/// <summary>
///     Base class for anonymization services. Handles the shared dispatch across the FROM_LIST, UUID and
///     REALISTIC methods (a value never equals the token; a UUID is used when none differs); subclasses supply
///     the realistic replacement via <see cref="GenerateRealistic" />. Mirrors the Java
///     <c>AbstractAnonymizationService</c>.
/// </summary>
public abstract class AbstractAnonymizationService : IAnonymizationService
{
    private const string AlphanumericChars =
        "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";

    /// <summary>How many realistic values are tried, looking for one that differs from the token.</summary>
    private const int MaxRealisticAttempts = 100;

    /// <summary>The context service used for referential-integrity replacements.</summary>
    protected readonly IContextService ContextService;

    /// <summary>The random source.</summary>
    protected readonly Random Random;

    /// <summary>The candidate values used by the FROM_LIST method.</summary>
    protected readonly List<string> Candidates;

    /// <summary>The anonymization method in effect.</summary>
    protected readonly AnonymizationMethod Method;

    private DefaultDataGenerator? _dataGenerator;

    /// <summary>The lazily-created fake-data generator, shared by realistic replacements.</summary>
    protected DefaultDataGenerator DataGenerator => _dataGenerator ??= new DefaultDataGenerator(Random);

    /// <summary>Creates a REALISTIC service backed by a fresh random source.</summary>
    protected AbstractAnonymizationService(IContextService contextService)
        : this(contextService, new Random(), AnonymizationMethod.Realistic, new List<string>())
    {
    }

    /// <summary>Creates a REALISTIC service backed by the supplied random source.</summary>
    protected AbstractAnonymizationService(IContextService contextService, Random random)
        : this(contextService, random, AnonymizationMethod.Realistic, new List<string>())
    {
    }

    /// <summary>Creates a service using the given method.</summary>
    protected AbstractAnonymizationService(IContextService contextService, Random random,
        AnonymizationMethod method)
        : this(contextService, random, method, new List<string>())
    {
    }

    /// <summary>Creates a FROM_LIST service drawing from the given candidates.</summary>
    protected AbstractAnonymizationService(IContextService contextService, Random random,
        List<string> candidates)
        : this(contextService, random, AnonymizationMethod.FromList, candidates)
    {
    }

    private AbstractAnonymizationService(IContextService contextService, Random random,
        AnonymizationMethod method, List<string> candidates)
    {
        ContextService = contextService;
        Random = random;
        Method = method;
        Candidates = candidates;
    }

    /// <inheritdoc />
    public IContextService GetContextService() => ContextService;

    /// <inheritdoc />
    public string Anonymize(string token)
    {
        if (Method == AnonymizationMethod.FromList)
        {
            var differing = Candidates
                .Where(candidate => candidate != null && !IsToken(candidate, token))
                .ToList();

            return differing.Count > 0 ? differing[Random.Next(differing.Count)] : Guid.NewGuid().ToString();
        }

        if (Method == AnonymizationMethod.Uuid)
        {
            return Guid.NewGuid().ToString();
        }

        // REALISTIC
        for (var attempt = 0; attempt < MaxRealisticAttempts; attempt++)
        {
            var realistic = GenerateRealistic(token);
            if (!IsToken(realistic, token))
                return realistic;
        }

        // Some tokens can only produce themselves. A UUID never reveals the token.
        return Guid.NewGuid().ToString();
    }

    private static bool IsToken(string value, string token)
    {
        return string.Equals(value, token, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Produces a single realistic replacement for <paramref name="token" />.</summary>
    protected abstract string GenerateRealistic(string token);

    /// <summary>Returns a random integer in <c>[min, max]</c> (inclusive).</summary>
    protected int GenerateInteger(int min, int max) => Random.Next(min, max + 1);

    /// <summary>Returns a random string of <paramref name="length" /> digits.</summary>
    protected string GenerateNumeric(int length)
    {
        return string.Concat(Enumerable.Range(0, length).Select(_ => RandomFrom('0', 10)));
    }

    /// <summary>
    ///     A random value with the token's shape: each digit is replaced with a random digit, each letter with a
    ///     random letter of the same case (a letter with no case becomes a lower-case letter), and every other
    ///     character, such as a hyphen, space, or parenthesis, is kept.
    /// </summary>
    protected string ReplaceLikeForLike(string token)
    {
        var sb = new StringBuilder(token.Length);

        // By rune, so a letter outside the Basic Multilingual Plane is replaced rather than kept.
        foreach (var rune in token.EnumerateRunes())
        {
            if (Rune.IsDigit(rune)) sb.Append(RandomFrom('0', 10));
            else if (Rune.IsUpper(rune)) sb.Append(RandomFrom('A', 26));
            else if (Rune.IsLetter(rune)) sb.Append(RandomFrom('a', 26));
            else sb.Append(rune);
        }

        return sb.ToString();
    }

    private char RandomFrom(char first, int count) => (char)(first + Random.Next(count));

    /// <summary>
    ///     <paramref name="value" /> in the token's case: upper case when the token's letters are all upper case,
    ///     capitalized when the token begins with an upper-case letter, and lower case otherwise.
    /// </summary>
    protected static string MatchCase(string token, string value)
    {
        if (value.Length == 0 || token.Length == 0)
            return value;

        if (token.Length > 1 && token.Any(char.IsLetter) && token == token.ToUpperInvariant())
            return value.ToUpperInvariant();

        return char.IsUpper(token[0])
            ? char.ToUpperInvariant(value[0]) + value[1..].ToLowerInvariant()
            : value.ToLowerInvariant();
    }

    /// <summary>
    ///     Writes the digits of <paramref name="generated" /> into <paramref name="token" />'s format: each ASCII
    ///     digit of the token is replaced in order and everything else is kept, so a value detected unformatted or
    ///     with its own separators is replaced the same way. Returns <paramref name="generated" /> unchanged when the
    ///     two do not have the same number of digits.
    /// </summary>
    protected static string InTokenFormat(string token, string generated)
    {
        var digits = generated.Where(char.IsAsciiDigit).ToArray();
        if (token.Count(char.IsAsciiDigit) != digits.Length)
            return generated;

        var next = 0;
        return string.Concat(token.Select(c => char.IsAsciiDigit(c) ? digits[next++] : c));
    }

    /// <summary>Returns a random alphanumeric string of the given length.</summary>
    protected string GenerateAlphanumeric(int length)
    {
        var sb = new StringBuilder(length);
        for (var i = 0; i < length; i++)
        {
            sb.Append(AlphanumericChars[Random.Next(AlphanumericChars.Length)]);
        }
        return sb.ToString();
    }
}
