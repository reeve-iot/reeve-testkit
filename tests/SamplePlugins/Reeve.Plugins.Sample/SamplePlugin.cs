using Reeve.PluginAbstractions;
using Reeve.PluginAbstractions.Discovery;

namespace Reeve.Plugins.Sample;

public sealed class SamplePluginFactory : IPluginFactory
{
    public string PluginTypeId => "sample";

    public string DisplayName => "Sample";

    public string Description => "Records its lifecycle in the host's audit sink.";

    public PluginCategory Category => PluginCategory.Input;

    public IReadOnlyCollection<PluginConfigField> ConfigurationSchema => [];

    public IReevePlugin Create(Guid instanceId, IReadOnlyDictionary<string, string> config, IPluginHostServices host) =>
        new SamplePlugin(instanceId, config, host);
}

public sealed class SamplePlugin(Guid instanceId, IReadOnlyDictionary<string, string> config, IPluginHostServices host)
    : IInputPlugin
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await host.AuditSink.WriteAsync("sample.started", "plugin", instanceId, metadata: config.GetValueOrDefault("greeting"),
            cancellationToken: cancellationToken);
        if (config.ContainsKey("failStart"))
            throw new InvalidOperationException("Start failed.");
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await host.AuditSink.WriteAsync("sample.stopped", "plugin", instanceId, cancellationToken: cancellationToken);
        if (config.ContainsKey("failStop"))
            throw new InvalidOperationException("Stop failed.");
    }

    public PluginHealthReport GetHealth() => new(PluginHealthStatus.Healthy, "Ready.", DateTimeOffset.UtcNow);

    public Task TriggerResyncAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task SendDeviceCommandAsync(string deviceSourceId, string commandName, string payloadJson,
        CancellationToken cancellationToken) => Task.CompletedTask;

    public async ValueTask DisposeAsync() =>
        await host.AuditSink.WriteAsync("sample.disposed", "plugin", instanceId);
}
