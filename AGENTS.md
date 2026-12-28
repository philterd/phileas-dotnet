# AGENTS.md

Instructions for AI coding agents working in this repository. `CONTRIBUTING.md` is the full guide, and it wins where the two differ.

Phileas for .NET finds and redacts PII and PHI in text, PDF, Word, Excel, and email. People run it on real records, so a small change to what is detected can leave private information visible. Treat every change to output as significant.

## Build and test

Building needs the .NET 10 SDK. The library targets `net8.0` and `net10.0`, so do not use an API that only .NET 10 has. Running the `net8.0` tests also needs the .NET 8 runtime.

```sh
# Everything, as CI runs it
dotnet build Phileas.slnx
dotnet test Phileas.slnx

# One test class, on one framework
dotnet test tests/Phileas.Tests/Phileas.Tests.csproj -f net10.0 --filter "FullyQualifiedName~SsnFilterTests"

# The documentation
pip install mkdocs-material==9.7.7 mkdocs-markdownextradata-plugin==0.2.6 && mkdocs build --strict
```

- The REST tests are skipped when Docker is not running. The tests that download a model are skipped unless `PHILEAS_DOWNLOAD_MODEL=1` is set. Say in the pull request if you changed that code and could not run them.
- Some `PdfRedactionCoverageTests` cases fail on macOS without any change, and pass in CI on Linux. Compare with `main` before treating one as yours, and do not loosen the test.
- New PDF tests go in the `[Collection("Pdf")]` collection, because PDFium is not thread-safe.
- Do not add build warnings.

## Projects

- `src/Phileas`: the library, published as `Philterd.Phileas`.
- `src/Phileas.Rest`: a REST service over the library. It targets `net10.0` only.

## Matching Phileas for Java and Python

- [Phileas (Java)](https://github.com/philterd/phileas) is the reference for what is detected and how it is redacted. Before changing a filter or strategy, read the Java version, and match its patterns, span boundaries, and confidences. Write the code itself as idiomatic C#.
- Do not assume a Java feature exists here. Check this code before documenting it or using it in an example.
- If the Java behavior looks wrong, do not fix it only here. Say so in the pull request or an issue. Note an intended difference in the code and the documentation.
- A change to a filter that Java, .NET, and [Python](https://github.com/philterd/phileas-python) share needs a case in [phileas-conformance](https://github.com/philterd/phileas-conformance), or an issue for one. CI runs it at the commit pinned in `tests/Phileas.Tests/Phileas.Tests.csproj`; see `CONTRIBUTING.md`. Do not add a case to `conformance-baseline.json` to get past a failure your change caused, and remove an entry when its case passes.

## Policies, filters, and patterns

- The policy schema is defined in [phisql](https://github.com/philterd/phisql) and comes from the `Philterd.PhiSql` package. A new filter, option, or strategy is added there first, then the package version in `src/Phileas/Phileas.csproj` is raised.
- To add a filter, follow commit `946396e` (ITIN), which shows the classes, tests, and documentation one needs.
- A new option defaults to what the library does today, so existing policies give the same output.
- Give every regular expression a match timeout: the policy's budget inside a filter, and `RegexDefaults.MatchTimeout` elsewhere. .NET has no limit by default. Test a new or changed pattern on long, repetitive text.

## Changing detection or redaction

- Do not change or delete an existing test to make the suite pass. Add new tests. If an existing test has to change, explain why in the pull request.
- For a missed or wrong redaction, add the input that failed as a test. Also test text that looks similar and should be left alone.
- List every change in output in `RELEASE_NOTES.md` under the unreleased version, with an example before and after.
- Update `docs/` in the same change when behavior or options change.

## Data and wording

- Never put real personal information in code, tests, documentation, issues, or logs. Use invented values.
- Do not log or put in an exception message the text being redacted or a detected value.
- Do not write that Phileas catches all PII or makes anyone compliant. Detection is probabilistic, and users validate the output on their own data.

## Pull requests

- Sign off every commit with `git commit -s`. A required check enforces it.
- State every change in output in the description, or say there is none after checking.
- Keep each pull request to one change.
