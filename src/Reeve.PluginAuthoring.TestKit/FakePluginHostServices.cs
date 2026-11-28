using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Reeve.PluginAbstractions;
using Reeve.PluginAbstractions.ObjectStorage;
using Reeve.PluginAbstractions.Repairs;

namespace Reeve.PluginAuthoring.TestKit;

/// <summary>
/// An in-memory <see cref="IPluginHostServices"/> for plugin tests. The baseline services are recording fakes
/// (<see cref="AuditWriter"/>, <see cref="DeviceEventSink"/>, <see cref="InMemoryIssueRegistry"/>), a real memory cache,
/// and a data protector that returns its input unchanged.
/// </summary>
/// <remarks>
/// <para>
/// Gated capabilities are absent, as on a host that granted none: <see cref="TryGet{T}"/> returns <c>null</c> until a
/// test grants one with <see cref="With{T}"/>. <see cref="GrantedPermissions"/> is empty and
/// <see cref="GrantedDeviceTypes"/> is <see cref="PluginDeviceTypeScope.AllTypes"/> until set with
/// <see cref="WithGrantedPermissions"/> and <see cref="WithGrantedDeviceTypes"/>. <see cref="Logger"/> is the logger passed
/// to the constructor, or a logger that discards everything. <see cref="ReplicaId"/> is unique per instance.
/// </para>
/// <para>
/// The recorders are thread-safe. <see cref="With{T}"/>, <see cref="Reset"/> and the grant setters are not: call them
/// while setting up a test, not while the plugin runs. The fakes enforce no policy on what the plugin does with the
/// services it receives.
/// </para>
/// </remarks>
public sealed class FakePluginHostServices : IPluginHostServices, IDisposable
{
    private readonly Dictionary<Type, object> capabilities = new();
    private readonly MemoryCache memoryCache;

    /// <summary>The recorder behind <see cref="AuditSink"/>.</summary>
    public RecordingAuditWriter AuditWriter { get; }

    /// <summary>The recorder behind <see cref="DeviceEvents"/>.</summary>
    public RecordingDeviceEventSink DeviceEventSink { get; }

    /// <summary>The registry behind <see cref="IssueRegistry"/>.</summary>
    public InMemoryIssueRegistry InMemoryIssueRegistry { get; }

    /// <summary>
    /// An in-memory object store for tests. To let the plugin use it, grant an <see cref="IObjectStorageAccess"/> whose
    /// <see cref="IObjectStorageAccess.Storage"/> returns it: <c>With&lt;IObjectStorageAccess&gt;(access)</c>.
    /// <see cref="Reset"/> clears it.
    /// </summary>
    public FakeObjectStorage InMemoryObjectStorage { get; }

    /// <summary>Creates the fake host services.</summary>
    /// <param name="logger">The logger the plugin receives; a logger that discards everything when omitted.</param>
    public FakePluginHostServices(ILogger? logger = null)
    {
        Logger = logger ?? NullLogger.Instance;
        AuditWriter = new RecordingAuditWriter();
        DeviceEventSink = new RecordingDeviceEventSink();
        InMemoryIssueRegistry = new InMemoryIssueRegistry();
        memoryCache = new MemoryCache(new MemoryCacheOptions());
        InMemoryObjectStorage = new FakeObjectStorage();
        DataProtector = new IdentityDataProtector();
        ReplicaId = $"{Environment.MachineName}-{Guid.NewGuid():N}";
    }

    public IPluginAuditSink AuditSink => AuditWriter;
    public IDeviceEventSink DeviceEvents => DeviceEventSink;
    public IMemoryCache Cache => memoryCache;
    public ILogger Logger { get; }
    public IPluginIssueRegistry IssueRegistry => InMemoryIssueRegistry;
    public IPluginDataProtector DataProtector { get; }
    public string ReplicaId { get; }

    public IReadOnlyCollection<string> GrantedPermissions { get; private set; } = Array.Empty<string>();
    public PluginDeviceTypeScope GrantedDeviceTypes { get; private set; } = PluginDeviceTypeScope.AllTypes;

    /// <summary>Returns the capability granted with <see cref="With{T}"/> for exactly <typeparamref name="T"/>, or <c>null</c>.</summary>
    public T? TryGet<T>() where T : class => capabilities.TryGetValue(typeof(T), out var v) ? (T)v : null;

    /// <summary>
    /// Grants a capability: <see cref="TryGet{T}"/> for <typeparamref name="T"/> returns <paramref name="impl"/>. Name the
    /// capability interface as the type argument, for example <c>With&lt;IHttpEgress&gt;(egress)</c>.
    /// </summary>
    /// <exception cref="ArgumentException"><typeparamref name="T"/> is not an interface.</exception>
    public FakePluginHostServices With<T>(T impl) where T : class
    {
        ArgumentNullException.ThrowIfNull(impl);
        if (!typeof(T).IsInterface)
            throw new ArgumentException(
                $"With<{typeof(T).Name}> keys the capability by a class, so TryGet of its interface would not find it. Name the capability interface: With<IMyCapability>(impl).",
                nameof(T));
        capabilities[typeof(T)] = impl;
        return this;
    }

    /// <summary>Sets the permission codes <see cref="GrantedPermissions"/> reports.</summary>
    public FakePluginHostServices WithGrantedPermissions(params string[] codes)
    { GrantedPermissions = codes.ToArray(); return this; }

    /// <summary>Sets the device-type scope <see cref="GrantedDeviceTypes"/> reports.</summary>
    public FakePluginHostServices WithGrantedDeviceTypes(PluginDeviceTypeScope scope)
    { GrantedDeviceTypes = scope; return this; }

    /// <summary>
    /// Clears the recorders, the issue registry, <see cref="InMemoryObjectStorage"/> and the cache, removes every granted
    /// capability, and restores the default grants.
    /// </summary>
    public void Reset()
    {
        AuditWriter.Reset();
        DeviceEventSink.Reset();
        InMemoryIssueRegistry.Reset();
        InMemoryObjectStorage.Reset();
        memoryCache.Clear();
        capabilities.Clear();
        GrantedPermissions = Array.Empty<string>();
        GrantedDeviceTypes = PluginDeviceTypeScope.AllTypes;
    }

    /// <summary>Disposes the memory cache.</summary>
    public void Dispose() => memoryCache.Dispose();

    private sealed class IdentityDataProtector : IPluginDataProtector
    {
        public byte[] Protect(byte[] plaintext) => plaintext;
        public byte[] Unprotect(byte[] protectedData) => protectedData;
    }

    /// <summary>
    /// An in-memory <see cref="IPluginDeviceMetadata"/>. A plugin reaches device metadata through
    /// <see cref="IDeviceReadAccess.DeviceMetadata"/>, so return it from the <see cref="IDeviceReadAccess"/> you grant with
    /// <see cref="With{T}"/>.
    /// </summary>
    public sealed class InMemoryDeviceMetadata : IPluginDeviceMetadata
    {
        private readonly ConcurrentDictionary<Guid, JsonDocument?> entries = new();
        public Task<JsonDocument?> GetAsync(Guid logicalDeviceId, CancellationToken ct) =>
            Task.FromResult(entries.TryGetValue(logicalDeviceId, out var doc) ? doc : null);
        public Task SetAsync(Guid logicalDeviceId, JsonDocument? metadata, CancellationToken ct)
        { entries[logicalDeviceId] = metadata; return Task.CompletedTask; }
        public Task DeleteAsync(Guid logicalDeviceId, CancellationToken ct)
        { entries.TryRemove(logicalDeviceId, out _); return Task.CompletedTask; }
        public Task<IReadOnlyDictionary<Guid, JsonDocument?>> GetAllAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyDictionary<Guid, JsonDocument?>>(new Dictionary<Guid, JsonDocument?>(entries));
    }

    /// <summary>
    /// An in-memory <see cref="IObjectStorage"/>. It does not encrypt sensitive objects and does not enforce
    /// <see cref="Limits"/>. Reads return copies, so changing a returned array does not change the stored object.
    /// </summary>
    public sealed class FakeObjectStorage : IObjectStorage
    {
        private sealed record Entry(byte[] Data, bool Sensitive, DateTimeOffset CreatedUtc, DateTimeOffset UpdatedUtc);
        private readonly ConcurrentDictionary<string, Entry> store = new(StringComparer.Ordinal);

        /// <summary>The stored keys.</summary>
        public IReadOnlyCollection<string> Keys => store.Keys.ToArray();

        /// <summary>A copy of the stored bytes, or <c>null</c> when the key is absent.</summary>
        public byte[]? GetRaw(string key) => store.TryGetValue(key, out var e) ? e.Data.ToArray() : null;

        /// <summary>Whether the object was stored as sensitive, or <c>null</c> when the key is absent.</summary>
        public bool? GetSensitiveFlag(string key) => store.TryGetValue(key, out var e) ? e.Sensitive : null;

        /// <summary>Removes every object.</summary>
        public void Reset() => store.Clear();

        public Task<bool> ExistsAsync(string key, CancellationToken ct = default)
            => Task.FromResult(store.ContainsKey(key));

        public Task<ObjectMetadata?> GetMetadataAsync(string key, CancellationToken ct = default)
        {
            if (!store.TryGetValue(key, out var e)) return Task.FromResult<ObjectMetadata?>(null);
            return Task.FromResult<ObjectMetadata?>(new ObjectMetadata(key, e.Data.LongLength, e.CreatedUtc, e.UpdatedUtc));
        }

        public Task<byte[]?> GetBytesAsync(string key, CancellationToken ct = default)
        { store.TryGetValue(key, out var e); return Task.FromResult<byte[]?>(e?.Data.ToArray()); }

        public Task PutBytesAsync(string key, ReadOnlyMemory<byte> data, PutOptions? options = null, CancellationToken ct = default)
        {
            var now = DateTimeOffset.UtcNow;
            var sensitive = options?.Sensitive ?? false;
            var bytes = data.ToArray();
            store.AddOrUpdate(key,
                _ => new Entry(bytes, sensitive, now, now),
                (_, existing) => existing with { Data = bytes, Sensitive = sensitive, UpdatedUtc = now });
            return Task.CompletedTask;
        }

        public Task<Stream?> OpenReadAsync(string key, CancellationToken ct = default)
        {
            if (!store.TryGetValue(key, out var e)) return Task.FromResult<Stream?>(null);
            return Task.FromResult<Stream?>(new MemoryStream(e.Data, writable: false));
        }

        public async Task PutStreamAsync(string key, Stream source, long? sizeHint = null, PutOptions? options = null, CancellationToken ct = default)
        {
            using var ms = new MemoryStream();
            await source.CopyToAsync(ms, ct).ConfigureAwait(false);
            var bytes = ms.ToArray();
            var now = DateTimeOffset.UtcNow;
            var sensitive = options?.Sensitive ?? false;
            store.AddOrUpdate(key,
                _ => new Entry(bytes, sensitive, now, now),
                (_, existing) => existing with { Data = bytes, Sensitive = sensitive, UpdatedUtc = now });
        }

        public Task<bool> DeleteAsync(string key, CancellationToken ct = default)
            => Task.FromResult(store.TryRemove(key, out _));

        public async IAsyncEnumerable<string> ListKeysAsync(string? keyPrefix = null, [EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.Yield();
            foreach (var key in store.Keys.OrderBy(k => k, StringComparer.Ordinal))
            {
                ct.ThrowIfCancellationRequested();
                if (keyPrefix is null || key.StartsWith(keyPrefix, StringComparison.Ordinal))
                    yield return key;
            }
        }

        /// <summary>The limits the store reports. They are not enforced.</summary>
        public ObjectStorageLimits Limits { get; set; } = new(ObjectStorageLimitDefaults.DefaultDbMaxObjectSizeBytes);
    }
}
