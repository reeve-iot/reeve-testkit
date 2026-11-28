using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.Loader;
using Reeve.PluginAbstractions;

namespace Reeve.PluginAuthoring.TestKit;

/// <summary>
/// Loads a plugin DLL into a load context of its own and creates the plugin through its single
/// <see cref="IPluginFactory"/>, so a test exercises the real plugin without a Reeve backend.
/// </summary>
/// <remarks>
/// <para>
/// Every load creates a fresh collectible <see cref="AssemblyLoadContext"/> for the DLL. The assemblies the Reeve host
/// shares with its plugins (<c>Reeve.PluginAbstractions</c>, <c>ReeveWorkflow.Abstractions</c>, <c>Reeve.Contracts</c>,
/// <c>Reeve.Adapters.Protocol</c> and <c>Microsoft.Extensions.Logging.Abstractions</c>) always come from the test
/// process, so the plugin and the test use the same SDK types. Every other dependency is resolved through the plugin's
/// <c>.deps.json</c> from the plugin's folder, and falls back to the test process when the plugin does not carry it.
/// Disposing the harness unloads every context it created.
/// </para>
/// <para>
/// The harness does not run the host's pre-flight checks on a plugin's references; <c>reeve-plugindev validate</c> does.
/// Plugins are trusted code and run with the full rights of the test process.
/// </para>
/// <para>
/// The loading members are marked <see cref="RequiresUnreferencedCodeAttribute"/> and
/// <see cref="RequiresDynamicCodeAttribute"/>: they load an assembly the trimmer never sees and instantiate its types by
/// reflection. Run the harness in an untrimmed, JIT-compiled test process.
/// </para>
/// <para>A harness is not thread-safe. Use one per test.</para>
/// </remarks>
public sealed class PluginHarness : IAsyncDisposable
{
    private const string UnreferencedCodeMessage =
        "Loads the plugin assembly from a path and finds and instantiates its types by reflection; the trimmer cannot see the plugin's types.";
    private const string DynamicCodeMessage =
        "Loads and JIT-compiles the plugin assembly at runtime, which NativeAOT does not support.";

    private readonly List<PluginAssemblyLoadContext> contexts = new();
    private readonly List<IReevePlugin> startedPlugins = new();

    /// <summary>Loads the plugin assembly and creates its single <see cref="IPluginFactory"/>.</summary>
    /// <param name="assemblyPath">Path of the plugin DLL in the plugin project's build output.</param>
    /// <returns>The factory, created through its public parameterless constructor.</returns>
    /// <exception cref="FileNotFoundException">The DLL does not exist.</exception>
    /// <exception cref="InvalidOperationException">
    /// The DLL contains no factory or more than one, or the factory has no public parameterless constructor.
    /// </exception>
    [RequiresUnreferencedCode(UnreferencedCodeMessage)]
    [RequiresDynamicCode(DynamicCodeMessage)]
    public IPluginFactory LoadFactory(string assemblyPath)
    {
        var type = SingleImplementation<IPluginFactory>(assemblyPath,
            "does not export an IPluginFactory implementation. Plugin assemblies must contain exactly one factory.",
            "exports multiple IPluginFactory implementations");
        return Instantiate<IPluginFactory>(type);
    }

    /// <summary>
    /// Loads the plugin assembly and creates the single concrete implementation of <typeparamref name="TInterface"/>.
    /// Use it for a plugin that has no <see cref="IPluginFactory"/>, such as a Block or Trigger plugin whose factory
    /// implements <c>IWorkflowBlockFactory</c> from <c>ReeveWorkflow.Abstractions</c> or <see cref="ITriggerPluginFactory"/>.
    /// </summary>
    /// <typeparam name="TInterface">The interface the assembly must implement exactly once.</typeparam>
    /// <param name="assemblyPath">Path of the plugin DLL in the plugin project's build output.</param>
    /// <returns>The instance, created through its public parameterless constructor.</returns>
    /// <exception cref="FileNotFoundException">The DLL does not exist.</exception>
    /// <exception cref="InvalidOperationException">
    /// The DLL contains no implementation or more than one, or the implementation has no public parameterless constructor.
    /// </exception>
    [RequiresUnreferencedCode(UnreferencedCodeMessage)]
    [RequiresDynamicCode(DynamicCodeMessage)]
    public TInterface LoadInstance<TInterface>(string assemblyPath) where TInterface : class
    {
        var type = SingleImplementation<TInterface>(assemblyPath,
            $"does not export an implementation of {typeof(TInterface).FullName}.",
            $"exports multiple implementations of {typeof(TInterface).FullName}");
        return Instantiate<TInterface>(type);
    }

    /// <summary>
    /// Loads the factory, creates the plugin with the given configuration and host services, starts it, and returns the
    /// running plugin. Disposing the harness stops and disposes it, also when <see cref="IReevePlugin.StartAsync"/>
    /// threw.
    /// </summary>
    /// <param name="assemblyPath">Path of the plugin DLL in the plugin project's build output.</param>
    /// <param name="config">The configuration handed to <see cref="IPluginFactory.Create"/>.</param>
    /// <param name="host">The host services handed to the plugin, usually a <see cref="FakePluginHostServices"/>.</param>
    /// <param name="instanceId">The plugin instance id; a new GUID when omitted.</param>
    /// <param name="cancellationToken">Passed to <see cref="IReevePlugin.StartAsync"/>.</param>
    /// <exception cref="FileNotFoundException">The DLL does not exist.</exception>
    /// <exception cref="InvalidOperationException">The DLL does not contain exactly one usable factory.</exception>
    [RequiresUnreferencedCode(UnreferencedCodeMessage)]
    [RequiresDynamicCode(DynamicCodeMessage)]
    public async Task<IReevePlugin> StartAsync(
        string assemblyPath,
        IReadOnlyDictionary<string, string> config,
        IPluginHostServices host,
        Guid? instanceId = null,
        CancellationToken cancellationToken = default)
    {
        var factory = LoadFactory(assemblyPath);
        var plugin = factory.Create(instanceId ?? Guid.NewGuid(), config, host);
        startedPlugins.Add(plugin);
        await plugin.StartAsync(cancellationToken);
        return plugin;
    }

    /// <summary>
    /// Stops and then disposes every plugin <see cref="StartAsync"/> created, in the order they were created, and unloads
    /// every load context. Exceptions the plugins throw while stopping or disposing are ignored. Plugins a test created
    /// itself through a loaded factory are not tracked; stop and dispose them in the test.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        foreach (var plugin in startedPlugins)
        {
            try { await plugin.StopAsync(CancellationToken.None); } catch { }
            try { await plugin.DisposeAsync(); } catch { }
        }
        startedPlugins.Clear();
        foreach (var context in contexts)
        {
            context.Unload();
        }
        contexts.Clear();
    }

    [RequiresUnreferencedCode(UnreferencedCodeMessage)]
    private Type SingleImplementation<TInterface>(string assemblyPath, string noneMessage, string manyMessage)
    {
        if (!File.Exists(assemblyPath))
        {
            throw new FileNotFoundException($"Plugin assembly not found at '{assemblyPath}'.", assemblyPath);
        }

        var context = new PluginAssemblyLoadContext(assemblyPath, $"PluginHarness.{Guid.NewGuid():N}");
        contexts.Add(context);
        var assembly = context.LoadFromAssemblyPath(Path.GetFullPath(assemblyPath));

        var candidates = assembly.GetTypes()
            .Where(t => typeof(TInterface).IsAssignableFrom(t) && !t.IsInterface && !t.IsAbstract)
            .ToList();

        var file = Path.GetFileName(assemblyPath);
        return candidates.Count switch
        {
            0 => throw new InvalidOperationException($"Assembly '{file}' {noneMessage}"),
            1 => candidates[0],
            _ => throw new InvalidOperationException(
                $"Assembly '{file}' {manyMessage} ({string.Join(", ", candidates.Select(t => t.FullName))})."),
        };
    }

    [RequiresUnreferencedCode(UnreferencedCodeMessage)]
    private static T Instantiate<T>(Type type) where T : class
    {
        try
        {
            return (T)Activator.CreateInstance(type)!;
        }
        catch (MissingMethodException ex)
        {
            throw new InvalidOperationException(
                $"Cannot create '{type.FullName}': it needs a public parameterless constructor.", ex);
        }
    }

    [RequiresUnreferencedCode(UnreferencedCodeMessage)]
    private sealed class PluginAssemblyLoadContext(string pluginPath, string name) : AssemblyLoadContext(name, isCollectible: true)
    {
        private static readonly string[] SharedAssemblyNames =
        [
            "Reeve.PluginAbstractions",
            "ReeveWorkflow.Abstractions",
            "Reeve.Contracts",
            "Reeve.Adapters.Protocol",
            "Microsoft.Extensions.Logging.Abstractions",
        ];

        private readonly AssemblyDependencyResolver resolver = new(Path.GetFullPath(pluginPath));

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (SharedAssemblyNames.Contains(assemblyName.Name, StringComparer.OrdinalIgnoreCase))
            {
                return null;
            }
            var path = resolver.ResolveAssemblyToPath(assemblyName);
            return path is null ? null : LoadFromAssemblyPath(path);
        }

        protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
        {
            var path = resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
            return path is null ? IntPtr.Zero : LoadUnmanagedDllFromPath(path);
        }
    }
}
