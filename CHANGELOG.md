# Changelog

All notable changes to `Reeve.PluginAuthoring.TestKit` are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the project uses
[Semantic Versioning](https://semver.org/spec/v2.0.0.html). Removing or renaming a public member is a major
change.

## 1.1.0 - 2026-12-01

### Changed

- Built against the Reeve 1.1.0 plugin SDK: the package now depends on `Reeve.PluginAbstractions` 1.1.0 (with
  `Reeve.Contracts` and `Reeve.Adapters.Protocol` 1.1.0 and `ReeveWorkflow.Abstractions` 1.2.0), so plugins built on
  SDK 1.1.0 test against the same SDK as the host they ship to.
- The public surface of `Reeve.PluginAbstractions`, `Reeve.Contracts` and `Reeve.Adapters.Protocol` is the same in
  1.1.0 as in 1.0.1, and the host changes in Reeve 1.1.0 do not touch what the fakes model, so `PluginHarness` and
  the fakes behave as in 1.0.0. The TestKit's own API is unchanged.

## 1.0.0 - 2026-11-28

First release: one package for `net11.0`, built against the Reeve 1.0.0 plugin SDK (`Reeve.PluginAbstractions`
1.0.0). It provides `PluginHarness`, `FakePluginHostServices` with `FakeObjectStorage` and `InMemoryDeviceMetadata`,
`RecordingDeviceEventSink`, `InMemoryIssueRegistry` and `RecordingAuditWriter`.
