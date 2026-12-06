# CLAUDE.md

This file guides Claude Code and contributors working in this repository. [README.md](README.md) introduces the
package and [CONTRIBUTING.md](CONTRIBUTING.md) covers building, pull requests and releases.

## What this repository is

`Reeve.PluginAuthoring.TestKit`, the in-process test harness and recording fakes for Reeve plugins, published on
NuGet. It loads a plugin DLL the way the Reeve host does and hands it a fake `IPluginHostServices`. It builds against
the published plugin SDK (`Reeve.PluginAbstractions`) and never against the platform source
([reeve-iot/reeve](https://github.com/reeve-iot/reeve)).

## Build and test

```bash
dotnet build Reeve.PluginAuthoring.TestKit.slnx -c Release
dotnet test Reeve.PluginAuthoring.TestKit.slnx -c Release --no-build
```

The tests load the sample plugins under `tests/SamplePlugins/` through the harness, so build the solution first. You
need the .NET 11 SDK.

## Rules to read before changing code

- Consume the SDK only as the published NuGet package, pinned by `ReeveSdkVersion` in `Directory.Build.props`. No
  project reference into the platform and no Reeve dependency other than the published plugin SDK.
- The package id stays `Reeve.PluginAuthoring.TestKit`: plugin repositories restore it by that id.
- `PluginHarness` and the fakes follow the host: the plugin loader, and rules such as the issue registry's validation.
  When the host changes one of them, change the TestKit to match
  ([CONTRIBUTING.md](CONTRIBUTING.md#building-and-testing)).
- Raising the SDK version is a deliberate change, made together with the CHANGELOG entry that tells plugin authors which
  Reeve release they now build against.

## Engineering principles

Refuse rare cases instead of building mechanisms for them. The code does not have to survive every misuse: whoever
sets out to break an installation will manage it, and what matters is that the damage is noticed early and named in
plain words. Before adding a fallback, recovery path, retry, second check, compatibility shim or tolerant reader, ask
how often the case really occurs. If it is extremely rare, or only hand-crafted input reaches it, detect it, refuse it
with a clear error that says what the operator can do, and document the refusal. Stopping is a valid outcome; the
system does not have to recover from everything. When the choice is between a cheap detection with a refusal and heavy
machinery or a hopeful rescue, choose the refusal.

Source code carries no comments. Do not add any, including the explanatory comments a generated change tends to
carry: names, types and tests carry the meaning, and the documentation carries what code cannot show. The exceptions
are tool and compiler directives, documentation comments on the public API of published packages, and licence
headers of vendored files.

When review finds a serious defect, fix its cause and every other place that relies on the same assumption, not only
the line that showed it. When a plan disagrees with the code, the code wins.

Never claim a build or a test passed without the output that shows it. If you could not run something, say so.

## Tests

A test proves behaviour, never a value: assert what the code does, not that a constant holds its literal or that a
file contains a line. Never write a test that reads source or project files and matches a pattern. No fixed sleeps and
no wall-clock assertions; use fake time or an awaited signal. The tests use xUnit v3 and AwesomeAssertions, and run
offline with no Reeve backend or Docker.

## Documentation

Update the documentation a change affects in the same pull request, including the README, which is packed into the
NuGet package, and add a `CHANGELOG.md` entry for a user-visible change. Describe the system as it is now, without
history. Use no internal hostnames, private addresses, home paths or credentials, in docs or anywhere else in a diff.
Do not commit plans, task lists, notes or scratch files.

## Pull requests

Open a pull request against `main` when the branch is finished and its tests pass, and push follow-up commits rather
than force-pushing during review. Leave the Claude Code session link out of pull request descriptions, comments and
reviews, and end a description written by Claude with:

`🤖 Generated with [Claude Code](https://claude.com/claude-code)`
