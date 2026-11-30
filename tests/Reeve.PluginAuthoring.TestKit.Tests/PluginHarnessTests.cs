using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using AwesomeAssertions;
using Reeve.PluginAbstractions;

namespace Reeve.PluginAuthoring.TestKit.Tests;

public sealed class PluginHarnessTests
{
    private static readonly string SampleDll = SamplePluginPath("Reeve.Plugins.Sample");
    private static readonly string TwoFactoriesDll = SamplePluginPath("Reeve.Plugins.TwoFactories");

    [Fact]
    public async Task LoadFactory_returns_the_single_factory_in_a_load_context_of_its_own()
    {
        await using var harness = new PluginHarness();

        var factory = harness.LoadFactory(SampleDll);

        factory.PluginTypeId.Should().Be("sample");
        AssemblyLoadContext.GetLoadContext(factory.GetType().Assembly).Should().NotBeSameAs(AssemblyLoadContext.Default);
        AssemblyLoadContext.GetLoadContext(typeof(IPluginFactory).Assembly).Should().BeSameAs(AssemblyLoadContext.Default);
    }

    [Fact]
    public async Task LoadFactory_gives_every_call_a_fresh_load_context()
    {
        await using var harness = new PluginHarness();

        var first = harness.LoadFactory(SampleDll);
        var second = harness.LoadFactory(SampleDll);

        first.GetType().Should().NotBeSameAs(second.GetType());
    }

    [Fact]
    public async Task LoadFactory_refuses_an_assembly_with_two_factories()
    {
        await using var harness = new PluginHarness();

        var act = () => harness.LoadFactory(TwoFactoriesDll);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*multiple IPluginFactory implementations*FirstFactory*SecondFactory*");
    }

    [Fact]
    public async Task LoadFactory_refuses_an_assembly_without_a_factory()
    {
        await using var harness = new PluginHarness();

        var act = () => harness.LoadFactory(typeof(PluginHarness).Assembly.Location);

        act.Should().Throw<InvalidOperationException>().WithMessage("*does not export an IPluginFactory*");
    }

    [Fact]
    public async Task LoadFactory_throws_FileNotFoundException_for_a_missing_file()
    {
        await using var harness = new PluginHarness();
        var missing = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.dll");

        var act = () => harness.LoadFactory(missing);

        act.Should().Throw<FileNotFoundException>().Which.FileName.Should().Be(missing);
    }

    [Fact]
    public async Task LoadInstance_creates_the_single_implementation_of_the_interface()
    {
        await using var harness = new PluginHarness();

        var factory = harness.LoadInstance<IPluginFactory>(SampleDll);

        factory.PluginTypeId.Should().Be("sample");
    }

    [Fact]
    public async Task LoadInstance_refuses_zero_or_several_implementations()
    {
        await using var harness = new PluginHarness();

        var none = () => harness.LoadInstance<IOutputPlugin>(SampleDll);
        var several = () => harness.LoadInstance<IPluginFactory>(TwoFactoriesDll);

        none.Should().Throw<InvalidOperationException>().WithMessage("*does not export an implementation of*IOutputPlugin*");
        several.Should().Throw<InvalidOperationException>().WithMessage("*multiple implementations of*IPluginFactory*");
    }

    [Fact]
    public async Task StartAsync_creates_and_starts_the_plugin_with_the_config_host_and_instance_id()
    {
        using var host = new FakePluginHostServices();
        var instanceId = Guid.NewGuid();
        await using var harness = new PluginHarness();

        var plugin = await harness.StartAsync(SampleDll, new Dictionary<string, string> { ["greeting"] = "hello" }, host, instanceId);

        plugin.Should().BeAssignableTo<IInputPlugin>();
        var started = host.AuditWriter.AssertEntry("sample.started");
        started.EntityId.Should().Be(instanceId);
        started.Metadata.Should().Be("hello");
    }

    [Fact]
    public async Task Disposing_the_harness_stops_then_disposes_every_started_plugin()
    {
        using var host = new FakePluginHostServices();
        var harness = new PluginHarness();
        await harness.StartAsync(SampleDll, new Dictionary<string, string>(), host);
        await harness.StartAsync(SampleDll, new Dictionary<string, string>(), host);

        await harness.DisposeAsync();

        host.AuditWriter.Entries.Select(e => e.Action).Should().Equal(
            "sample.started", "sample.started",
            "sample.stopped", "sample.disposed",
            "sample.stopped", "sample.disposed");
    }

    [Fact]
    public async Task Disposing_the_harness_disposes_a_plugin_whose_stop_throws()
    {
        using var host = new FakePluginHostServices();
        var harness = new PluginHarness();
        await harness.StartAsync(SampleDll, new Dictionary<string, string> { ["failStop"] = "true" }, host);

        await harness.DisposeAsync();

        host.AuditWriter.AssertEntry("sample.disposed");
    }

    [Fact]
    public async Task Disposing_the_harness_stops_and_disposes_a_plugin_whose_start_threw()
    {
        using var host = new FakePluginHostServices();
        var harness = new PluginHarness();

        var start = () => harness.StartAsync(SampleDll, new Dictionary<string, string> { ["failStart"] = "true" }, host);
        await start.Should().ThrowAsync<InvalidOperationException>().WithMessage("Start failed.");
        await harness.DisposeAsync();

        host.AuditWriter.Entries.Select(e => e.Action).Should().Equal("sample.started", "sample.stopped", "sample.disposed");
    }

    [Fact]
    public async Task LoadInstance_refuses_a_type_without_a_public_parameterless_constructor()
    {
        await using var harness = new PluginHarness();

        var act = () => harness.LoadInstance<IInputPlugin>(SampleDll);

        act.Should().Throw<InvalidOperationException>().WithMessage("*SamplePlugin*public parameterless constructor*");
    }

    [Fact]
    public async Task A_plugin_folder_with_its_own_copy_of_the_sdk_still_shares_the_test_sdk()
    {
        var folder = Directory.CreateTempSubdirectory("plugin-harness-");
        try
        {
            foreach (var file in Directory.GetFiles(Path.GetDirectoryName(SampleDll)!))
                File.Copy(file, Path.Combine(folder.FullName, Path.GetFileName(file)));
            File.Copy(typeof(IPluginFactory).Assembly.Location, Path.Combine(folder.FullName, "Reeve.PluginAbstractions.dll"));
            await using var harness = new PluginHarness();

            var factory = harness.LoadFactory(Path.Combine(folder.FullName, Path.GetFileName(SampleDll)));

            factory.PluginTypeId.Should().Be("sample");
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void Disposing_the_harness_unloads_its_load_contexts()
    {
        var context = LoadThenDispose();

        for (var i = 0; context.IsAlive && i < 20; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        context.IsAlive.Should().BeFalse();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference LoadThenDispose()
    {
        var harness = new PluginHarness();
        var factory = harness.LoadFactory(SampleDll);
        var context = new WeakReference(AssemblyLoadContext.GetLoadContext(factory.GetType().Assembly));
        harness.DisposeAsync().AsTask().GetAwaiter().GetResult();
        return context;
    }

    private static string SamplePluginPath(string name)
    {
        var output = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
        var tfm = output.Name;
        var configuration = output.Parent!.Name;
        var testsRoot = output.Parent!.Parent!.Parent!.Parent!;
        return Path.Combine(testsRoot.FullName, "SamplePlugins", name, "bin", configuration, tfm, name + ".dll");
    }
}
