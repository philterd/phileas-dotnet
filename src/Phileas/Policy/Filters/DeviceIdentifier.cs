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
using Phileas.Policy.Filters.Strategies;

namespace Phileas.Policy.Filters;

/// <summary>
///     Policy configuration for detecting medical device identifiers: GS1 and HIBCC UDIs by their check digit or
///     character, and serial numbers that follow a cue word such as <c>S/N</c>. <c>patterns</c> replaces the serial
///     number pattern only.
/// </summary>
public class DeviceIdentifier : AbstractCueWordPolicyFilter
{
    /// <summary>Gets or sets the list of device identifier filter strategies to apply.</summary>
    [JsonPropertyName("deviceIdentifierFilterStrategies")]
    public List<DeviceIdentifierFilterStrategy>? Strategies { get; set; }
}
