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

using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace Phileas.Data.Generators;

/// <summary>
///     Generates random Bitcoin addresses with valid checksums: legacy (Base58Check) addresses and segregated
///     witness (bech32 and bech32m) addresses. The hashes and witness programs are random, so an address is well
///     formed but is not expected to be in use.
/// </summary>
public class BitcoinAddressGenerator : IGenerator<string>
{
    private const string Base58 = "123456789ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz";
    private const string Bech32 = "qpzry9x8gf2tvdw0s3jn54khce6mua7l";
    private const uint Bech32Constant = 1;
    private const uint Bech32MConstant = 0x2bc830a3;
    private static readonly uint[] Bech32Generator = { 0x3b6a57b2, 0x26508e6d, 0x1ea119fa, 0x3d4233dd, 0x2a1462b3 };

    /// <summary>The version byte of a pay-to-public-key-hash address, which begins with 1.</summary>
    public const byte P2PkhVersion = 0x00;

    /// <summary>The version byte of a pay-to-script-hash address, which begins with 3.</summary>
    public const byte P2ShVersion = 0x05;

    private readonly Random _random;

    public BitcoinAddressGenerator(Random random) => _random = random;

    /// <summary>A random pay-to-public-key-hash address, beginning with 1.</summary>
    public string Random() => Legacy(P2PkhVersion);

    /// <summary>A random legacy address: <see cref="P2PkhVersion" /> begins with 1, <see cref="P2ShVersion" /> with 3.</summary>
    public string Legacy(byte version) => Base58Check(version, RandomBytes(20));

    /// <summary>
    ///     A random main network segregated witness address, in lower case. Version 0 (<c>bc1q</c>) takes a program
    ///     of 20 or 32 bytes, and version 1 (<c>bc1p</c>) one of 32.
    /// </summary>
    public string Segwit(int witnessVersion, int programLength) =>
        SegwitAddress(witnessVersion, RandomBytes(programLength));

    public long PoolSize() => long.MaxValue;

    private byte[] RandomBytes(int length)
    {
        var bytes = new byte[length];
        _random.NextBytes(bytes);
        return bytes;
    }

    /// <summary>Base58Check: the version and payload, then the first four bytes of their double SHA-256.</summary>
    internal static string Base58Check(byte version, byte[] payload)
    {
        var versioned = new[] { version }.Concat(payload).ToArray();
        var data = versioned.Concat(SHA256.HashData(SHA256.HashData(versioned)).Take(4)).ToArray();

        var encoded = new StringBuilder();
        for (var value = new BigInteger(data, isUnsigned: true, isBigEndian: true); value > 0; value /= 58)
            encoded.Insert(0, Base58[(int)(value % 58)]);

        // Each leading zero byte is written as a 1.
        return new string('1', data.TakeWhile(b => b == 0).Count()) + encoded;
    }

    /// <summary>A main network address (BIP 173 and BIP 350): bech32 for version 0, bech32m for later versions.</summary>
    internal static string SegwitAddress(int witnessVersion, byte[] program)
    {
        var values = new List<int> { witnessVersion };

        // Regroup the program's 8-bit bytes into 5-bit groups, padding the last group with zeros.
        var accumulator = 0;
        var bits = 0;
        foreach (var b in program)
        {
            accumulator = ((accumulator << 8) | b) & 0xfff;
            bits += 8;
            while (bits >= 5)
            {
                bits -= 5;
                values.Add((accumulator >> bits) & 31);
            }
        }

        if (bits > 0)
            values.Add((accumulator << (5 - bits)) & 31);

        // The human-readable part "bc", expanded as the checksum requires.
        var expanded = new[] { 'b' >> 5, 'c' >> 5, 0, 'b' & 31, 'c' & 31 };
        var checksum = Polymod(expanded.Concat(values).Concat(new int[6]))
                       ^ (witnessVersion == 0 ? Bech32Constant : Bech32MConstant);
        for (var i = 5; i >= 0; i--)
            values.Add((int)(checksum >> (5 * i)) & 31);

        return "bc1" + string.Concat(values.Select(value => Bech32[value]));
    }

    private static uint Polymod(IEnumerable<int> values)
    {
        uint checksum = 1;
        foreach (var value in values)
        {
            var top = checksum >> 25;
            checksum = ((checksum & 0x1ffffff) << 5) ^ (uint)value;
            for (var i = 0; i < 5; i++)
                if (((top >> i) & 1) == 1)
                    checksum ^= Bech32Generator[i];
        }

        return checksum;
    }
}
