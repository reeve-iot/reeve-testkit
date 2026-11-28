using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using Reeve.Contracts;
using Reeve.Contracts.Devices.Canonical;
using Reeve.PluginAbstractions;

namespace Reeve.PluginAuthoring.TestKit;

/// <summary>
/// An in-memory <see cref="IDeviceEventSink"/> that records every call the plugin under test makes, so a test can
/// assert on discoveries, removals, state changes, capability changes, availability changes and device events.
/// </summary>
/// <remarks>
/// Every method completes synchronously. Recording is thread-safe, and each recorded view keeps arrival order, so a
/// plugin may publish from several tasks at once. <see cref="Reset"/> clears every view.
/// </remarks>
public sealed class RecordingDeviceEventSink : IDeviceEventSink
{
    private readonly ConcurrentQueue<TypedDiscoveredDevice> discovered = new();
    private readonly ConcurrentQueue<string> removed = new();
    private readonly ConcurrentQueue<DeviceStateChange> stateChanges = new();
    private readonly ConcurrentQueue<CanonicalDeviceStateChange> canonicalStateChanges = new();
    private readonly ConcurrentQueue<DeviceCapabilitiesChange> capabilityChanges = new();
    private readonly ConcurrentQueue<DeviceAvailabilityChange> availabilityChanges = new();
    private readonly ConcurrentQueue<RecordedDeviceEvent> deviceEvents = new();

    /// <summary>Every device the plugin reported through <see cref="IDeviceEventSink.DeviceDiscoveredAsync"/>, in call order.</summary>
    public IReadOnlyCollection<TypedDiscoveredDevice> Discovered => new ReadOnlyCollection<TypedDiscoveredDevice>(discovered.ToArray());

    /// <summary>Every device source id the plugin reported through <see cref="IDeviceEventSink.DeviceRemovedAsync"/>, in call order.</summary>
    public IReadOnlyCollection<string> Removed => new ReadOnlyCollection<string>(removed.ToArray());

    /// <summary>
    /// Every state change the plugin published through the raw JSON overload of
    /// <see cref="IDeviceEventSink.DeviceStateChangedAsync(string, string, CancellationToken)"/>, in call order.
    /// </summary>
    public IReadOnlyCollection<DeviceStateChange> StateChanges => new ReadOnlyCollection<DeviceStateChange>(stateChanges.ToArray());

    /// <summary>
    /// Every state change the plugin published through the typed overload of
    /// <see cref="IDeviceEventSink.DeviceStateChangedAsync(string, CanonicalDevice, string?, CancellationToken)"/>, in call
    /// order. Calls to the raw JSON overload are recorded in <see cref="StateChanges"/> instead.
    /// </summary>
    public IReadOnlyCollection<CanonicalDeviceStateChange> CanonicalStateChanges => new ReadOnlyCollection<CanonicalDeviceStateChange>(canonicalStateChanges.ToArray());

    /// <summary>Every capability descriptor the plugin published through <see cref="IDeviceEventSink.DeviceCapabilitiesChangedAsync"/>, in call order.</summary>
    public IReadOnlyCollection<DeviceCapabilitiesChange> CapabilityChanges => new ReadOnlyCollection<DeviceCapabilitiesChange>(capabilityChanges.ToArray());

    /// <summary>Every availability change the plugin published through <see cref="IDeviceEventSink.DeviceAvailabilityChangedAsync"/>, in call order.</summary>
    public IReadOnlyCollection<DeviceAvailabilityChange> AvailabilityChanges => new ReadOnlyCollection<DeviceAvailabilityChange>(availabilityChanges.ToArray());

    /// <summary>Every momentary device event the plugin published through <see cref="IDeviceEventSink.DeviceEventOccurredAsync"/>, in call order.</summary>
    public IReadOnlyCollection<RecordedDeviceEvent> DeviceEvents => new ReadOnlyCollection<RecordedDeviceEvent>(deviceEvents.ToArray());

    /// <inheritdoc />
    public Task DeviceDiscoveredAsync(TypedDiscoveredDevice device, CancellationToken cancellationToken)
    {
        discovered.Enqueue(device);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task DeviceRemovedAsync(string deviceSourceId, CancellationToken cancellationToken)
    {
        removed.Enqueue(deviceSourceId);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task DeviceStateChangedAsync(string deviceSourceId, string stateJson, CancellationToken cancellationToken)
    {
        stateChanges.Enqueue(new DeviceStateChange(deviceSourceId, stateJson));
        return Task.CompletedTask;
    }

    /// <summary>
    /// Records the typed state change in <see cref="CanonicalStateChanges"/> exactly as the plugin emitted it. It is not
    /// also recorded in <see cref="StateChanges"/>.
    /// </summary>
    public Task DeviceStateChangedAsync(string deviceSourceId, CanonicalDevice state, string? rawVendorPayload, CancellationToken cancellationToken)
    {
        canonicalStateChanges.Enqueue(new CanonicalDeviceStateChange(deviceSourceId, state, rawVendorPayload));
        return Task.CompletedTask;
    }

    /// <summary>Records the capability descriptor in <see cref="CapabilityChanges"/>.</summary>
    public Task DeviceCapabilitiesChangedAsync(string deviceSourceId, CapabilityAvailabilityDescriptor descriptor, CancellationToken cancellationToken)
    {
        capabilityChanges.Enqueue(new DeviceCapabilitiesChange(deviceSourceId, descriptor));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task DeviceAvailabilityChangedAsync(string deviceSourceId, bool online, CancellationToken cancellationToken)
    {
        availabilityChanges.Enqueue(new DeviceAvailabilityChange(deviceSourceId, online));
        return Task.CompletedTask;
    }

    /// <summary>Records the device event in <see cref="DeviceEvents"/>.</summary>
    public Task DeviceEventOccurredAsync(
        string deviceSourceId,
        DeviceEventOccurredEvent @event,
        string? rawPayload = null,
        DateTimeOffset? observedAtUtc = null,
        CancellationToken cancellationToken = default)
    {
        deviceEvents.Enqueue(new RecordedDeviceEvent(deviceSourceId, @event, rawPayload, observedAtUtc));
        return Task.CompletedTask;
    }

    /// <summary>Clears every recorded view. Call it between tests that share an instance.</summary>
    public void Reset()
    {
        discovered.Clear();
        removed.Clear();
        stateChanges.Clear();
        canonicalStateChanges.Clear();
        capabilityChanges.Clear();
        availabilityChanges.Clear();
        deviceEvents.Clear();
    }
}

/// <summary>A state change recorded by <see cref="RecordingDeviceEventSink"/> from the raw JSON overload.</summary>
/// <param name="DeviceSourceId">The device source id the plugin reported the change for.</param>
/// <param name="StateJson">The JSON payload the plugin published as the new state.</param>
public sealed record DeviceStateChange(string DeviceSourceId, string StateJson);

/// <summary>A state change recorded by <see cref="RecordingDeviceEventSink"/> from the typed overload.</summary>
/// <param name="DeviceSourceId">The device source id the plugin reported the change for.</param>
/// <param name="State">The canonical device state the plugin emitted.</param>
/// <param name="RawVendorPayload">The vendor payload the plugin attached, or null.</param>
public sealed record CanonicalDeviceStateChange(string DeviceSourceId, CanonicalDevice State, string? RawVendorPayload);

/// <summary>A capability change recorded by <see cref="RecordingDeviceEventSink"/>.</summary>
/// <param name="DeviceSourceId">The device source id the plugin reported the change for.</param>
/// <param name="Descriptor">The capability descriptor the plugin published.</param>
public sealed record DeviceCapabilitiesChange(string DeviceSourceId, CapabilityAvailabilityDescriptor Descriptor);

/// <summary>An availability change recorded by <see cref="RecordingDeviceEventSink"/>.</summary>
/// <param name="DeviceSourceId">The device source id the plugin reported the change for.</param>
/// <param name="Online">True when the plugin reported the device online, false when offline.</param>
public sealed record DeviceAvailabilityChange(string DeviceSourceId, bool Online);

/// <summary>A momentary device event recorded by <see cref="RecordingDeviceEventSink"/>.</summary>
/// <param name="DeviceSourceId">The device source id the plugin reported the event for.</param>
/// <param name="Event">The event the plugin published.</param>
/// <param name="RawPayload">The raw payload the plugin attached, or null.</param>
/// <param name="ObservedAtUtc">The time the plugin observed the event, or null when it passed none.</param>
public sealed record RecordedDeviceEvent(string DeviceSourceId, DeviceEventOccurredEvent Event, string? RawPayload, DateTimeOffset? ObservedAtUtc);
