using AwesomeAssertions;
using Reeve.PluginAbstractions;
using Reeve.PluginAbstractions.Repairs;

namespace Reeve.PluginAuthoring.TestKit.Tests;

public sealed class FakePluginHostServicesTests
{
    [Fact]
    public async Task AuditWriter_records_writes_in_order()
    {
        var sut = new RecordingAuditWriter();

        await sut.WriteAsync("action.a", "TypeA");
        await sut.WriteAsync("action.b", "TypeB");

        var entries = sut.Entries.ToList();
        entries.Should().HaveCount(2);
        entries[0].Action.Should().Be("action.a");
        entries[0].EntityType.Should().Be("TypeA");
        entries[1].Action.Should().Be("action.b");
    }

    [Fact]
    public async Task AuditWriter_AssertEntry_finds_matching_action()
    {
        var sut = new RecordingAuditWriter();
        await sut.WriteAsync("something.happened", "Entity", Guid.NewGuid());

        var entry = sut.AssertEntry("something.happened");
        entry.Should().NotBeNull();
        entry.Action.Should().Be("something.happened");
    }

    [Fact]
    public async Task AuditWriter_AssertEntry_throws_when_action_missing()
    {
        var sut = new RecordingAuditWriter();
        await sut.WriteAsync("something.happened", "Entity");

        var act = () => sut.AssertEntry("does.not.exist");
        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*does.not.exist*");
    }

    [Fact]
    public async Task AuditWriter_Reset_clears_all_entries()
    {
        var sut = new RecordingAuditWriter();
        await sut.WriteAsync("a", "T");
        await sut.WriteAsync("b", "T");

        sut.Reset();

        sut.Entries.Should().BeEmpty();
    }

    [Fact]
    public async Task AuditWriter_Reset_is_idempotent()
    {
        var sut = new RecordingAuditWriter();
        sut.Reset();
        sut.Reset();
        await sut.WriteAsync("x", "T");
        sut.Reset();
        sut.Entries.Should().BeEmpty();
    }

    [Fact]
    public async Task DeviceEventSink_records_discovered_devices()
    {
        var sut = new RecordingDeviceEventSink();
        var device = new DiscoveredUnknownDevice("src-1", "Friendly Light", null);

        await sut.DeviceDiscoveredAsync(device, CancellationToken.None);

        sut.Discovered.Should().ContainSingle(d => d.SourceId == "src-1");
    }

    [Fact]
    public async Task DeviceEventSink_records_removed_devices()
    {
        var sut = new RecordingDeviceEventSink();

        await sut.DeviceRemovedAsync("src-2", CancellationToken.None);

        sut.Removed.Should().ContainSingle("src-2");
    }

    [Fact]
    public async Task DeviceEventSink_records_state_changes()
    {
        var sut = new RecordingDeviceEventSink();

        await sut.DeviceStateChangedAsync("src-3", "{\"on\":true}", CancellationToken.None);

        sut.StateChanges.Should().ContainSingle(s => s.DeviceSourceId == "src-3" && s.StateJson == "{\"on\":true}");
    }

    [Fact]
    public async Task DeviceEventSink_records_availability_changes()
    {
        var sut = new RecordingDeviceEventSink();

        await sut.DeviceAvailabilityChangedAsync("src-4", true, CancellationToken.None);

        sut.AvailabilityChanges.Should().ContainSingle(a => a.DeviceSourceId == "src-4" && a.Online == true);
    }

    [Fact]
    public async Task DeviceEventSink_Reset_clears_all_collections()
    {
        var sut = new RecordingDeviceEventSink();
        var device = new DiscoveredUnknownDevice("s", "F", null);
        await sut.DeviceDiscoveredAsync(device, CancellationToken.None);
        await sut.DeviceRemovedAsync("s", CancellationToken.None);
        await sut.DeviceStateChangedAsync("s", "{}", CancellationToken.None);
        await sut.DeviceAvailabilityChangedAsync("s", true, CancellationToken.None);

        sut.Reset();

        sut.Discovered.Should().BeEmpty();
        sut.Removed.Should().BeEmpty();
        sut.StateChanges.Should().BeEmpty();
        sut.AvailabilityChanges.Should().BeEmpty();
    }

    [Fact]
    public async Task IssueRegistry_records_raised_issue()
    {
        var sut = new InMemoryIssueRegistry();

        await sut.RaiseIssueAsync("connectivity.lost", IssueSeverity.Error, "Lost connectivity");

        sut.OpenIssues.Should().ContainKey("connectivity.lost");
    }

    [Fact]
    public async Task IssueRegistry_re_raising_same_code_updates_existing_issue()
    {
        var sut = new InMemoryIssueRegistry();

        await sut.RaiseIssueAsync("some.code", IssueSeverity.Warning, "First message");
        await sut.RaiseIssueAsync("some.code", IssueSeverity.Error, "Updated message");

        sut.OpenIssues.Should().HaveCount(1);
        sut.OpenIssues["some.code"].Message.Should().Be("Updated message");
    }

    [Fact]
    public async Task IssueRegistry_clearing_moves_issue_to_cleared()
    {
        var sut = new InMemoryIssueRegistry();
        await sut.RaiseIssueAsync("my.code", IssueSeverity.Warning, "Problem");

        await sut.ClearIssueAsync("my.code");

        sut.OpenIssues.Should().BeEmpty();
        sut.ClearedIssues.Should().ContainSingle(i => i.Code == "my.code");
    }

    [Fact]
    public async Task IssueRegistry_clearing_unknown_code_is_noop()
    {
        var sut = new InMemoryIssueRegistry();

        var act = async () => await sut.ClearIssueAsync("nonexistent.code");

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task IssueRegistry_AssertIssueRaised_succeeds_for_open_issue()
    {
        var sut = new InMemoryIssueRegistry();
        await sut.RaiseIssueAsync("open.code", IssueSeverity.Info, "Info");

        var result = sut.AssertIssueRaised("open.code");
        result.Code.Should().Be("open.code");
    }

    [Fact]
    public async Task IssueRegistry_AssertIssueRaised_throws_for_absent_code()
    {
        var sut = new InMemoryIssueRegistry();
        await sut.RaiseIssueAsync("other.code", IssueSeverity.Info, "Info");

        var act = () => sut.AssertIssueRaised("missing.code");
        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*missing.code*");
    }

    [Fact]
    public async Task IssueRegistry_AssertIssueCleared_succeeds_after_clear()
    {
        var sut = new InMemoryIssueRegistry();
        await sut.RaiseIssueAsync("cleared.code", IssueSeverity.Error, "Error");
        await sut.ClearIssueAsync("cleared.code");

        var result = sut.AssertIssueCleared("cleared.code");
        result.Code.Should().Be("cleared.code");
    }

    [Fact]
    public async Task IssueRegistry_AssertIssueCleared_throws_if_still_open()
    {
        var sut = new InMemoryIssueRegistry();
        await sut.RaiseIssueAsync("still.open", IssueSeverity.Error, "Error");

        var act = () => sut.AssertIssueCleared("still.open");
        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*still open*");
    }

    [Fact]
    public async Task IssueRegistry_Reset_clears_open_and_cleared_issues()
    {
        var sut = new InMemoryIssueRegistry();
        await sut.RaiseIssueAsync("a", IssueSeverity.Warning, "A");
        await sut.RaiseIssueAsync("b", IssueSeverity.Warning, "B");
        await sut.ClearIssueAsync("a");

        sut.Reset();

        sut.OpenIssues.Should().BeEmpty();
        sut.ClearedIssues.Should().BeEmpty();
    }

    [Fact]
    public void FakePluginHostServices_constructs_without_optional_parameters()
    {
        using var sut = new FakePluginHostServices();

        sut.AuditWriter.Should().NotBeNull();
        sut.DeviceEventSink.Should().NotBeNull();
        sut.InMemoryIssueRegistry.Should().NotBeNull();
        sut.Cache.Should().NotBeNull();
        sut.DataProtector.Should().NotBeNull();
        sut.ReplicaId.Should().NotBeNullOrWhiteSpace();
        sut.GrantedPermissions.Should().BeEmpty();
        sut.GrantedDeviceTypes.IsAllTypes.Should().BeTrue();
    }

    [Fact]
    public async Task FakePluginHostServices_Reset_resets_all_recorders()
    {
        using var sut = new FakePluginHostServices();

        await sut.AuditSink.WriteAsync("a.b", "T");
        await sut.DeviceEvents.DeviceRemovedAsync("s", CancellationToken.None);
        await sut.IssueRegistry.RaiseIssueAsync("c", IssueSeverity.Warning, "W");

        sut.Reset();

        sut.AuditWriter.Entries.Should().BeEmpty();
        sut.DeviceEventSink.Removed.Should().BeEmpty();
        sut.InMemoryIssueRegistry.OpenIssues.Should().BeEmpty();
    }

    [Fact]
    public void FakePluginHostServices_With_helpers_set_granted_sets_and_clear_on_reset()
    {
        using var sut = new FakePluginHostServices();

        sut.WithGrantedPermissions(PluginPermissions.Storage, PluginPermissions.HttpOutbound);
        sut.With<IObjectStorageAccess>(new StubObjectStorageAccess(sut.InMemoryObjectStorage));

        sut.GrantedPermissions.Should().BeEquivalentTo(new[] { PluginPermissions.Storage, PluginPermissions.HttpOutbound });
        ((IPluginHostServices)sut).Has<IObjectStorageAccess>().Should().BeTrue();

        sut.Reset();

        sut.GrantedPermissions.Should().BeEmpty();
        ((IPluginHostServices)sut).Has<IObjectStorageAccess>().Should().BeFalse();
    }

    [Fact]
    public void FakePluginHostServices_DataProtector_is_identity_no_op()
    {
        using var sut = new FakePluginHostServices();

        var plaintext = new byte[] { 1, 2, 3, 4 };

        var protectedBytes = sut.DataProtector.Protect(plaintext);
        var recovered = sut.DataProtector.Unprotect(protectedBytes);

        recovered.Should().BeEquivalentTo(plaintext,
            "the identity data protector passes data through unencrypted");
    }

    private sealed class StubObjectStorageAccess(Reeve.PluginAbstractions.ObjectStorage.IObjectStorage storage)
        : IObjectStorageAccess
    {
        public Reeve.PluginAbstractions.ObjectStorage.IObjectStorage Storage => storage;
    }
}
