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

namespace Phileas.Policy;

/// <summary>
///     The key of the <c>HMAC_SHA256_REPLACE</c> filter strategy, which replaces a value with the HMAC-SHA256 of its
///     normalized form. The key is used as the UTF-8 bytes of its text.
/// </summary>
public class Hmac
{
    /// <summary>Creates an empty <see cref="Hmac" /> (used by JSON deserialization).</summary>
    public Hmac()
    {
    }

    /// <summary>Creates an <see cref="Hmac" /> with the given key.</summary>
    /// <param name="key">The key, or an <c>env:NAME</c> reference.</param>
    public Hmac(string? key)
    {
        Key = key;
    }

    /// <summary>Gets or sets the HMAC key, or an <c>env:NAME</c> reference.</summary>
    [JsonPropertyName("key")]
    public string? Key { get; set; }

    /// <summary>
    ///     Returns the key, resolving an <c>env:NAME</c> reference to the value of the named environment variable.
    /// </summary>
    public string? GetKey()
    {
        return EnvResolver.Resolve(Key);
    }
}
