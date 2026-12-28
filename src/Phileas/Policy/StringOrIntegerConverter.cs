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
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Phileas.Policy;

/// <summary>
///     Reads a setting that the policy schema allows as a string or an integer, such as <c>maskLength</c>, into a
///     string. A string is read as any other policy string is, and is what is written.
/// </summary>
internal sealed class StringOrIntegerConverter : JsonConverter<string>
{
    private static readonly PlaceholderStringConverter Strings = new();

    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.Number)
            return Strings.Read(ref reader, typeToConvert, options);

        // The schema counts 4.0 as an integer.
        return reader.TryGetDecimal(out var number) && decimal.Truncate(number) == number
            ? number.ToString("F0", CultureInfo.InvariantCulture)
            : throw new JsonException("The value must be a string or an integer.");
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
        Strings.Write(writer, value, options);
}
