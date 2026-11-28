using Reeve.PluginAbstractions;
using Reeve.PluginAbstractions.Discovery;

namespace Reeve.Plugins.TwoFactories;

public sealed class FirstFactory : IPluginFactory
{
    public string PluginTypeId => "first";

    public string DisplayName => "First";

    public string Description => "One of two factories.";

    public PluginCategory Category => PluginCategory.Input;

    public IReadOnlyCollection<PluginConfigField> ConfigurationSchema => [];

    public IReevePlugin Create(Guid instanceId, IReadOnlyDictionary<string, string> config, IPluginHostServices host) =>
        throw new NotSupportedException();
}

public sealed class SecondFactory : IPluginFactory
{
    public string PluginTypeId => "second";

    public string DisplayName => "Second";

    public string Description => "One of two factories.";

    public PluginCategory Category => PluginCategory.Input;

    public IReadOnlyCollection<PluginConfigField> ConfigurationSchema => [];

    public IReevePlugin Create(Guid instanceId, IReadOnlyDictionary<string, string> config, IPluginHostServices host) =>
        throw new NotSupportedException();
}
