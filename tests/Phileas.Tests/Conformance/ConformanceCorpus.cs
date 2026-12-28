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

using System.IO.Compression;
using System.Reflection;
using System.Text.RegularExpressions;

namespace Phileas.Tests.Conformance;

/// <summary>
///     Finds the phileas-conformance corpus: a local checkout when <c>PHILEAS_CONFORMANCE_DIR</c> is set, otherwise, when
///     <c>PHILEAS_CONFORMANCE</c> is <c>1</c>, the commit pinned in Phileas.Tests.csproj, downloaded once.
/// </summary>
internal static class ConformanceCorpus
{
    private const string Download = "https://codeload.github.com/philterd/phileas-conformance/zip/";

    private static string? Directory => Environment.GetEnvironmentVariable("PHILEAS_CONFORMANCE_DIR");

    /// <summary>Whether the corpus was asked for. It is not in the normal test run.</summary>
    public static bool IsRequested => !string.IsNullOrWhiteSpace(Directory) ||
                                      Environment.GetEnvironmentVariable("PHILEAS_CONFORMANCE") == "1";

    public static async Task<string> FindAsync()
    {
        if (!string.IsNullOrWhiteSpace(Directory))
            return FromDirectory(Directory);

        var reference = typeof(ConformanceCorpus).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(a => a.Key == "ConformanceRef").Value ?? "";
        if (!Regex.IsMatch(reference, @"\A[A-Za-z0-9._-]+\z", RegexOptions.None, TimeSpan.FromSeconds(1)))
            throw new InvalidDataException($"ConformanceRef is not a tag or commit: '{reference}'.");

        var cache = Path.Combine(AppContext.BaseDirectory, "conformance", reference);
        if (!File.Exists(Path.Combine(cache, "VERSION")))
            await DownloadAsync(reference, cache);
        return Check(cache);
    }

    /// <summary>Resolves a local checkout. A relative path is relative to the root of this repository.</summary>
    public static string FromDirectory(string directory) => Check(Path.GetFullPath(directory, RepositoryRoot()));

    private static string Check(string root) =>
        File.Exists(Path.Combine(root, "VERSION")) && System.IO.Directory.Exists(Path.Combine(root, "cases"))
            ? root
            : throw new InvalidDataException($"{root} does not hold a corpus: it needs VERSION and cases/.");

    private static string RepositoryRoot()
    {
        // The tests run in the build output, so a path relative to the current directory would be a surprise.
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "Phileas.slnx")))
            directory = directory.Parent;
        return directory?.FullName ?? Environment.CurrentDirectory;
    }

    private static async Task DownloadAsync(string reference, string cache)
    {
        using var client = new HttpClient();
        var bytes = await client.GetByteArrayAsync(Download + reference);

        // Unpacked beside the cache and then moved, so an interrupted download is not taken for a corpus.
        var partial = cache + ".partial";
        foreach (var leftover in new[] { partial, cache }.Where(System.IO.Directory.Exists))
            System.IO.Directory.Delete(leftover, true);
        using (var archive = new ZipArchive(new MemoryStream(bytes)))
        {
            archive.ExtractToDirectory(partial);
        }

        // The archive holds one folder, named for the ref.
        System.IO.Directory.Move(System.IO.Directory.GetDirectories(partial).Single(), cache);
        System.IO.Directory.Delete(partial, true);
    }
}
