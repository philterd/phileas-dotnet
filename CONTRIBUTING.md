# Contributing to Phileas (.NET)

Thanks for your interest in contributing to **phileas-dotnet**, the .NET port of
[Phileas](https://github.com/philterd/phileas).

## Licensing and sign-off

This project is licensed under [Apache 2.0](LICENSE), and contributions are accepted under the same license. Sign off every commit with `git commit -s` to certify the [Developer Certificate of Origin](https://developercertificate.org/); a required check enforces it. See the [Philterd contributing guide](https://github.com/philterd/.github/blob/main/CONTRIBUTING.md#licensing-and-sign-off) for how to sign off commits you have already made.

Before your pull request can be merged, you also need to sign the [Philterd Individual Contributor License Agreement](https://github.com/philterd/.github/blob/cla-v1/CLA.md). A bot comments on your first pull request with how to sign; one signature covers every Philterd repository.

## Code of Conduct

In the interest of fostering an open and welcoming environment, we as contributors and maintainers pledge to
make participation in our project and community a harassment-free experience for everyone. Please read and
follow the [Code of Conduct](CODE_OF_CONDUCT.md).

## GitHub Workflow

We take contributions as GitHub pull requests:

1. Create a fork of [philterd/phileas-dotnet](https://www.github.com/philterd/phileas-dotnet).
2. Create a feature branch.
3. Build and test your local changes (see below).
4. Commit your changes, including the Apache 2.0 license header (copied from an existing file) on any new source files.
5. Open a pull request and participate in code review.

## Prerequisites

* The **.NET 10 SDK** (see `global.json`). The library targets `net8.0` and `net10.0`, so running every test also
  needs the **.NET 8 runtime**.
* *(Optional)* **Docker**, for the REST service's tests. They are skipped when Docker is not running.

[PhiSQL](https://github.com/philterd/phisql), which phileas-dotnet uses for all policy operations, is restored from
NuGet as the `Philterd.PhiSql` package. You do not need a checkout of its repository.

## Building and Testing

```shell
dotnet build Phileas.slnx
dotnet test  Phileas.slnx
```

Or use the script, which does both:

```shell
./build.sh            # Release (default)
./build.sh Debug      # Debug
```

### Native dependencies (PDF redaction)

PDF redaction rasterizes pages using PDFium (via PDFtoImage) and SkiaSharp, which include native binaries. On
Linux you may need the appropriate `SkiaSharp.NativeAssets.Linux*` package for your environment; the test
project already references it. The PDFium native library is **not** thread-safe, so the PDF tests run in a
non-parallel xUnit collection, and new PDF tests belong in that `[Collection("Pdf")]` collection.

### The conformance corpus

[phileas-conformance](https://github.com/philterd/phileas-conformance) holds cases that every implementation of Phileas
should give the same result for. The normal test run skips it. To run it, set one of these:

```shell
# The corpus at the pinned commit, downloaded once to the build output
PHILEAS_CONFORMANCE=1 dotnet test tests/Phileas.Tests --filter FullyQualifiedName~Conformance.ConformanceTests

# A local checkout, which wins over the pinned commit. A relative path is relative to this repository's root.
PHILEAS_CONFORMANCE_DIR=../phileas-conformance dotnet test tests/Phileas.Tests --filter FullyQualifiedName~Conformance.ConformanceTests
```

Add `--logger "console;verbosity=detailed"` to see how many cases ran, passed, and are in the baseline, and what each
known failure gives.

`tests/Phileas.Tests/Resources/conformance-baseline.json` lists the cases this library does not pass yet, each with a
`reason` (`not-implemented`, `divergent-behavior`, or `wontfix`) and, except for `wontfix`, an `issue`. The run fails when:

* a case that is not listed fails. Fix the filter. Do not add the case to get past a failure your change caused.
* a listed case passes. Remove its entry, and update its issue.

A new or changed filter needs corpus cases, which go in phileas-conformance, not here. They take effect here when the pin
moves: update `ConformanceRef` in `tests/Phileas.Tests/Phileas.Tests.csproj`, and `corpus_version` in the baseline if the
corpus's `VERSION` changed, then fix or list the new failures. Keep the pin at the same corpus version as `conformance.ref`
in Phileas for Java's `pom.xml`.

## Coding Guidelines

* **Keep the build warning-free.** `dotnet build` should report **0 warnings**. If a third-party analyzer
  warning is unavoidable for a specific tree, scope a suppression with a `.editorconfig` in that directory
  (see the existing examples under `src/Phileas/Services/Pdf/` and `src/Phileas/Data/`).
* **Match the surrounding code.** Follow the existing naming, comment density, and idioms of the file you are
  editing.
* **Add the Apache 2.0 license header** to any new source file (copy it from an existing file).
* **Write tests for new behavior.** Tests use [xUnit](https://xunit.net/) and live in
  `tests/Phileas.Tests/`. New filters, strategies, services, and bug fixes should come with tests that assert
  on behavior, not just construct the type.
* **Keep the docs in sync.** User documentation lives in `docs/` (published with MkDocs via `mkdocs.yml`). If
  you change public API or behavior, update the relevant page.

## A Note on Parity with the Java Implementation

phileas-dotnet aims to stay close to the Java [Phileas](https://github.com/philterd/phileas) reference
implementation, but it may never reach exact, one-to-one parity: the two libraries serve overlapping but not
identical use cases, and the Java and .NET ecosystems differ (available libraries, APIs, platform
conventions). When porting a feature, prefer the idiomatic .NET approach over a literal translation, and note
any intentional divergence in the code and/or docs.

## Reporting Issues

Please open issues on the [phileas-dotnet issue tracker](https://www.github.com/philterd/phileas-dotnet/issues). For
bugs, include the policy (or a minimal reproduction of it), the input, the expected and actual output, and
your platform.
