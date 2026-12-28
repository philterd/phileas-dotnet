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

using System.Text.Json;
using Phileas.Policy;
using Phileas.Policy.Filters;
using Phileas.Services;
using Xunit;

namespace Phileas.Tests;

// A custom dictionary's files and a filter's ignoredFiles were accepted and never read. See #351.
public sealed class PolicyFilesTests : IDisposable
{
    private const string Redacted = "{{{REDACTED-custom-dictionary}}}";

    private readonly string _directory = Directory.CreateTempSubdirectory("phileas-policy-files-").FullName;

    public void Dispose() => Directory.Delete(_directory, true);

    private string Write(string name, string content)
    {
        var path = Path.Combine(_directory, name);
        File.WriteAllText(path, content);
        return path;
    }

    private static string Filter(string text, object identifiers) =>
        new FilterService().Filter(
            PolicySerializer.DeserializeFromJson(JsonSerializer.Serialize(new { identifiers })),
            "context", 0, text).FilteredText;

    private static string FilterWithDictionary(string text, object dictionary) =>
        Filter(text, new { dictionaries = new[] { dictionary } });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADictionaryDetectsTheTermsInItsFiles(bool fuzzy)
    {
        var first = Write("first.txt", "Quorlan\nVex Bridge\n");
        var second = Write("second.txt", "Thrandia");

        Assert.Equal($"saw {Redacted}, {Redacted}, and {Redacted} but not Morvaton",
            FilterWithDictionary("saw quorlan, Vex\nBridge, and Thrandia but not Morvaton",
                new { files = new[] { first, second }, fuzzy }));
    }

    [Fact]
    public void AFuzzyDictionaryFindsANearMatchOfATermInAFile()
    {
        var file = Write("terms.txt", "Quorlan\n");

        Assert.Equal($"saw {Redacted} today", FilterWithDictionary("saw Quorlen today",
            new { files = new[] { file }, fuzzy = true, sensitivity = "medium" }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TermsAndFilesAreBothDetected(bool fuzzy)
    {
        var file = Write("terms.txt", "Quorlan");
        var dictionary = new CustomDictionary { Terms = ["Thrandia"], Files = [file], Fuzzy = fuzzy };
        var policy = new Phileas.Policy.Policy { Identifiers = new Identifiers { CustomDictionaries = [dictionary] } };

        // Twice, since reading the files must not add to the policy's own list.
        for (var i = 0; i < 2; i++)
            Assert.Equal($"{Redacted} and {Redacted}",
                new FilterService().Filter(policy, "context", 0, "Quorlan and Thrandia").FilteredText);

        Assert.Equal(["Thrandia"], dictionary.Terms);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BlankLinesAndSpacesAroundATermAreIgnored(bool fuzzy)
    {
        var file = Write("terms.txt", "\r\n  \r\n  Quorlan\t\r\n\r\n");

        Assert.Equal($"saw - {Redacted}  today",
            FilterWithDictionary("saw - Quorlan  today", new { files = new[] { file }, fuzzy }));
    }

    [Fact]
    public void AFileWithNoTermsDetectsNothing()
    {
        Assert.Equal("saw Quorlan today",
            FilterWithDictionary("saw Quorlan today", new { files = new[] { Write("empty.txt", "") } }));
    }

    [Fact]
    public void ADictionaryFileThatCannotBeReadIsRefused()
    {
        var invalid = Path.Combine(_directory, "invalid.txt");
        File.WriteAllBytes(invalid, [0x51, 0xFF, 0x0A]);

        foreach (var path in new[] { Path.Combine(_directory, "missing.txt"), _directory, invalid })
        {
            var ex = Assert.Throws<PolicyValidationException>(() => Filter("saw Quorlan today", new
            {
                dictionaries = new object[] { new { terms = new[] { "Quorlan" } }, new { files = new[] { path } } }
            }));

            Assert.Contains("/identifiers/dictionaries/1/files", ex.Message);
            Assert.Contains(path, ex.Message);
        }
    }

    [Fact]
    public void ADisabledDictionarysFilesAreNotRead()
    {
        Assert.Equal("saw Quorlan today", FilterWithDictionary("saw Quorlan today",
            new { enabled = false, files = new[] { Path.Combine(_directory, "missing.txt") } }));
    }

    [Fact]
    public void AFilterIgnoresTheTermsInItsIgnoredFiles()
    {
        var ssn = Write("ssn.txt", "\n 123-45-6789 \n");
        var names = Write("names.txt", "johnson\nVex Bridge");

        Assert.Equal("123-45-6789 and {{{REDACTED-ssn}}}",
            Filter("123-45-6789 and 123-45-6780", new { ssn = new { ignoredFiles = new[] { ssn } } }));
        Assert.Equal("Johnson and {{{REDACTED-surname}}}",
            Filter("Johnson and Smith", new { surname = new { ignoredFiles = new[] { names } } }));
        Assert.Equal("EMP-1 and {{{REDACTED-identifier}}}", Filter("EMP-1 and EMP-2", new
        {
            identifiers = new[] { new { pattern = @"EMP-\d", classification = "employee", ignoredFiles = new[] { Write("ids.txt", "EMP-1") } } }
        }));

        foreach (var fuzzy in new[] { false, true })
            Assert.Equal($"Vex\nBridge and {Redacted}", FilterWithDictionary("Vex\nBridge and Quorlan",
                new { terms = new[] { "Vex Bridge", "Quorlan" }, ignoredFiles = new[] { names }, fuzzy }));
    }

    [Fact]
    public void IgnoredAndIgnoredFilesAreBothIgnoredByThatFilterOnly()
    {
        var file = Write("ssn.txt", "123-45-6789");

        Assert.Equal("123-45-6789 and 123-45-6780 and {{{REDACTED-ssn}}}", Filter("123-45-6789 and 123-45-6780 and 123-45-6781",
            new { ssn = new { ignored = new[] { "123-45-6780" }, ignoredFiles = new[] { file } } }));
        Assert.Equal($"saw {Redacted}", Filter("saw 123-45-6789", new
        {
            ssn = new { ignoredFiles = new[] { file } },
            dictionaries = new[] { new { terms = new[] { "123-45-6789" } } }
        }));
    }

    [Fact]
    public void AnIgnoredFileThatCannotBeReadIsSkipped()
    {
        var files = new[] { Path.Combine(_directory, "missing.txt"), _directory, Write("ssn.txt", "123-45-6789") };

        Assert.Equal("123-45-6789 and {{{REDACTED-ssn}}}",
            Filter("123-45-6789 and 123-45-6780", new { ssn = new { ignoredFiles = files } }));
    }
}
