using System.Collections.Concurrent;
using Reeve.PluginAbstractions;

namespace Reeve.PluginAuthoring.TestKit;

/// <summary>
/// An in-memory <see cref="IPluginAuditSink"/> that records every write as a <see cref="RecordedAuditEntry"/>, so a test
/// can assert that the plugin writes the audit entries it should. Recording is thread-safe and keeps arrival order.
/// </summary>
public sealed class RecordingAuditWriter : IPluginAuditSink
{
    private readonly ConcurrentQueue<RecordedAuditEntry> entries = new();

    /// <summary>Every recorded entry, in arrival order.</summary>
    public IReadOnlyCollection<RecordedAuditEntry> Entries => entries.ToArray();

    /// <inheritdoc />
    public Task WriteAsync(
        string action,
        string entityType,
        Guid? entityId = null,
        Guid? actorUserId = null,
        object? metadata = null,
        CancellationToken cancellationToken = default)
    {
        entries.Enqueue(new RecordedAuditEntry(action, entityType, entityId, actorUserId, metadata, DateTimeOffset.UtcNow));
        return Task.CompletedTask;
    }

    /// <summary>Forgets every recorded entry. Call it between tests that share an instance.</summary>
    public void Reset() => entries.Clear();

    /// <summary>Returns the first recorded entry with this action.</summary>
    /// <exception cref="InvalidOperationException">No entry has this action. The message lists the recorded actions.</exception>
    public RecordedAuditEntry AssertEntry(string action)
    {
        var entry = entries.FirstOrDefault(e => string.Equals(e.Action, action, StringComparison.Ordinal));
        if (entry is null)
        {
            var actions = entries.Count == 0 ? "<none>" : string.Join(", ", entries.Select(e => e.Action));
            throw new InvalidOperationException($"Expected an audit entry with action '{action}'. Observed: {actions}.");
        }
        return entry;
    }
}

/// <summary>One audit entry recorded by <see cref="RecordingAuditWriter"/>.</summary>
/// <param name="Action">The action name the plugin wrote, for example <c>integration.connected</c>.</param>
/// <param name="EntityType">The entity type the plugin scoped the entry to.</param>
/// <param name="EntityId">The entity id the plugin supplied, or null.</param>
/// <param name="ActorUserId">The id of the acting user the plugin supplied, or null.</param>
/// <param name="Metadata">The metadata the plugin attached, or null.</param>
/// <param name="WrittenAtUtc">The time the plugin wrote the entry.</param>
public sealed record RecordedAuditEntry(
    string Action,
    string EntityType,
    Guid? EntityId,
    Guid? ActorUserId,
    object? Metadata,
    DateTimeOffset WrittenAtUtc);
