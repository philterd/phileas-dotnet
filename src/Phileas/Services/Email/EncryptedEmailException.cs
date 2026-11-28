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

namespace Phileas.Services.Email;

/// <summary>
///     Thrown for an email message whose content is encrypted (S/MIME or PGP), or wrapped in an opaque S/MIME
///     signature, so its text cannot be read. Such a message is refused rather than passed through unredacted.
/// </summary>
public class EncryptedEmailException : ArgumentException
{
    /// <summary>Creates the exception.</summary>
    public EncryptedEmailException(string message) : base(message)
    {
    }
}
