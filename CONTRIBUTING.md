# Contributing

## Building and testing

You need the .NET 11 SDK.

```bash
dotnet build Reeve.PluginAuthoring.TestKit.slnx -c Release
dotnet test Reeve.PluginAuthoring.TestKit.slnx -c Release --no-build
```

The tests load the sample plugins under `tests/SamplePlugins/` through `PluginHarness`, so build the solution before
running them.

`PluginHarness` follows the shape of the Reeve host's plugin loader: a collectible `AssemblyLoadContext` per load, the
same list of assemblies shared with the plugin, and a single `IPluginFactory` found by reflection. The fakes follow the
host's rules too, for example `InMemoryIssueRegistry`'s validation. When the host changes one of them, change the
TestKit to match.

## Pull requests

Open pull requests against `main`. The CI workflow (`.github/workflows/ci.yml`) builds, packs and tests every pull
request and every push to `main`. Add a CHANGELOG entry for user-visible changes.

Renovate keeps NuGet packages and GitHub Actions versions up to date. The Reeve SDK version (`ReeveSdkVersion` in
`Directory.Build.props`) and .NET major versions are bumped by hand.

## Releasing

1. Move the changes under a new version heading in `CHANGELOG.md` and set `<Version>` in `Directory.Build.props` to
   the same version.
2. Merge to `main`, then push the tag `vX.Y.Z`.

The Release workflow (`.github/workflows/release.yml`) builds, packs and tests with the version taken from the tag,
publishes the package to nuget.org using trusted publishing, and then creates the GitHub Release for the tag with that
version's `CHANGELOG.md` section as its notes. A stable version is published once; to correct a bad release, publish
the next version.

Publishing needs the `NUGET_USER` Actions variable (the nuget.org account name) and a nuget.org trusted publishing
policy for this repository and `release.yml`.
