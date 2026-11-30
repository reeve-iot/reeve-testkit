using AwesomeAssertions;
using Reeve.Contracts;
using Reeve.Contracts.Devices.Canonical;
using Reeve.PluginAbstractions;
using Reeve.PluginAbstractions.Repairs;

namespace Reeve.PluginAuthoring.TestKit.Tests;

public sealed class HostFidelityTests
{
    [Fact]
    public void TryGet_returns_null_for_an_ungranted_capability_and_Has_agrees()
    {
        using var fake = new FakePluginHostServices();
        IPluginHostServices sut = fake;

        sut.TryGet<IHttpEgress>().Should().BeNull();
        sut.Has<IHttpEgress>().Should().BeFalse();
    }

    [Fact]
    public void TryGet_returns_the_granted_capability_and_Has_agrees()
    {
        using var fake = new FakePluginHostServices();
        IPluginHostServices sut = fake;
        var egress = new StubEgress();

        fake.With<IHttpEgress>(egress);

        sut.TryGet<IHttpEgress>().Should().BeSameAs(egress);
        sut.Has<IHttpEgress>().Should().BeTrue();
    }

    [Fact]
    public void With_refuses_a_class_type_argument()
    {
        using var fake = new FakePluginHostServices();

        var act = () => fake.With(new StubEgress());

        act.Should().Throw<ArgumentException>().WithMessage("*Name the capability interface*");
    }

    [Fact]
    public async Task Object_storage_reads_return_copies()
    {
        using var fake = new FakePluginHostServices();
        var storage = fake.InMemoryObjectStorage;
        await storage.PutBytesAsync("k", new byte[] { 1, 2, 3 });

        var read = await storage.GetBytesAsync("k");
        read![0] = 9;
        fake.InMemoryObjectStorage.GetRaw("k")![1] = 9;

        (await storage.GetBytesAsync("k")).Should().Equal(1, 2, 3);
    }

    [Fact]
    public async Task Device_event_sink_records_capability_changes_and_device_events()
    {
        var sut = new RecordingDeviceEventSink();
        var descriptor = new CapabilityAvailabilityDescriptor(default, []);
        var deviceEvent = new DeviceEventOccurredEvent(Guid.NewGuid(), "button.pressed", new DeviceEventPayload(), DateTimeOffset.UnixEpoch);
        IDeviceEventSink sink = sut;

        await sink.DeviceCapabilitiesChangedAsync("dev-1", descriptor, CancellationToken.None);
        await sink.DeviceEventOccurredAsync("dev-1", deviceEvent, "raw");

        sut.CapabilityChanges.Should().Equal(new DeviceCapabilitiesChange("dev-1", descriptor));
        sut.DeviceEvents.Should().Equal(new RecordedDeviceEvent("dev-1", deviceEvent, "raw", null));

        sut.Reset();

        sut.CapabilityChanges.Should().BeEmpty();
        sut.DeviceEvents.Should().BeEmpty();
    }

    [Theory]
    [InlineData("  ", "message")]
    [InlineData("device.offline", "  ")]
    public async Task Raise_without_a_subject_refuses_a_blank_code_or_message(string code, string message)
    {
        var sut = new InMemoryIssueRegistry();

        var raise = () => sut.RaiseIssueAsync(code, IssueSeverity.Error, message);

        await raise.Should().ThrowAsync<ArgumentException>();
        sut.OpenIssuesBySubject.Should().BeEmpty();
    }

    [Fact]
    public async Task Raise_without_a_subject_trims_the_code_and_message()
    {
        var sut = new InMemoryIssueRegistry();

        await sut.RaiseIssueAsync(" device.offline ", IssueSeverity.Error, " offline ");

        sut.AssertIssueRaised("device.offline").Message.Should().Be("offline");
    }

    [Fact]
    public async Task A_code_over_128_characters_is_refused_and_a_message_over_2000_is_cut()
    {
        var sut = new InMemoryIssueRegistry();

        var longCode = () => sut.RaiseIssueAsync(new string('c', 129), IssueSeverity.Error, "m");
        await sut.RaiseIssueAsync("device.offline", IssueSeverity.Error, new string('m', 2001));

        await longCode.Should().ThrowAsync<ArgumentException>();
        sut.AssertIssueRaised("device.offline").Message.Should().HaveLength(2000);
    }

    [Fact]
    public async Task Clear_without_a_subject_refuses_a_blank_code()
    {
        var sut = new InMemoryIssueRegistry();

        var clear = () => sut.ClearIssueAsync("  ");

        await clear.Should().ThrowAsync<ArgumentException>();
    }

    [Theory]
    [InlineData("workload.bluetooth.unavailable")]
    [InlineData("workload.consent_unchecked")]
    public async Task A_subject_is_refused_on_these_core_mapped_codes(string code)
    {
        var sut = new InMemoryIssueRegistry();

        var raise = () => sut.RaiseIssueAsync(new IssueReport { Code = code, Severity = IssueSeverity.Error, Message = "m", Subject = "dev-1" });

        await raise.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task A_roll_issue_needs_an_update_intent_id()
    {
        var sut = new InMemoryIssueRegistry();
        const string code = "workload.bluetooth.module_swap_incomplete";

        var withoutIntent = () => sut.RaiseIssueAsync(code, IssueSeverity.Error, "m");
        await sut.RaiseIssueAsync(code, IssueSeverity.Error, "m",
            metadata: new Dictionary<string, object?> { ["intentId"] = Guid.NewGuid().ToString() });

        await withoutIntent.Should().ThrowAsync<ArgumentException>();
        sut.AssertIssueRaised(code);
    }

    [Fact]
    public async Task AssertIssueCleared_returns_the_most_recent_clear()
    {
        var sut = new InMemoryIssueRegistry();
        await sut.RaiseIssueAsync("device.offline", IssueSeverity.Error, "first");
        await sut.ClearIssueAsync("device.offline");
        await sut.RaiseIssueAsync("device.offline", IssueSeverity.Error, "second");
        await sut.ClearIssueAsync("device.offline");

        sut.AssertIssueCleared(" device.offline ").Message.Should().Be("second");
    }

    private sealed class StubEgress : IHttpEgress
    {
        public HttpClient CreateHttpClient(PluginHttpClientOptions? options = null) => new();
    }
}
