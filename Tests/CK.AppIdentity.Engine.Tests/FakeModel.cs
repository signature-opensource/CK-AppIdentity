using CK.Core;
using Microsoft.Extensions.Configuration;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace CK.AppIdentity.Engine.Tests.Fake;

/// <summary>
/// A fake feature driver: the owner of the options below.
/// </summary>
[PartyFeature( "FakeParty" )]
public sealed class FakePartyFeatureDriver : ApplicationIdentityFeatureDriver
{
    public FakePartyFeatureDriver( ApplicationIdentityService s ) : base( s ) { }

    protected override Task<bool> SetupAsync( FeatureLifetimeContext context ) => Task.FromResult( true );

    protected override Task<bool> SetupDynamicRemoteAsync( FeatureLifetimeContext context, IOwnedParty party ) => Task.FromResult( true );

    protected override Task TeardownDynamicRemoteAsync( FeatureLifetimeContext context, IOwnedParty party ) => Task.CompletedTask;

    protected override Task TeardownAsync( FeatureLifetimeContext context ) => Task.CompletedTask;
}

/// <summary>
/// A service that an option receives in its constructor.
/// </summary>
public sealed class FakeService
{
    public string Name => "The fake service.";
}

// The order: Header (before Main, order only), Main, Compression (after Main, only with it).
// Main has a configuration model: { "Level": 3 } (1 by default).
[PartyFeatureOption( "Main" )]
public sealed class MainOption : IPartyComponentOption<FakePartyFeatureDriver>
{
    public MainOption( MainOptionConfiguration configuration ) => Level = configuration.Level;

    public int Level { get; }
}

/// <summary>
/// The configuration model of <see cref="MainOption"/>.
/// </summary>
public sealed class MainOptionConfiguration : IConfigurationModel
{
    public int Level { get; init; } = 1;
}

[PartyFeatureOption( "Header", OptOut = true ), OptionalRequiredBy<MainOption>]
public sealed class HeaderOption : IPartyComponentOption<FakePartyFeatureDriver>
{
}

[PartyFeatureOption( "Compression", OptOut = true ), Requires<MainOption>]
public sealed class CompressionOption : IPartyComponentOption<FakePartyFeatureDriver>
{
    public CompressionOption( FakeService service ) => Service = service;

    public FakeService Service { get; }
}

// Another party feature, and an option of FakeParty that requires it (outside the options of its owner: the party
// feature of the party of its owner, "only with it"). Used only by its own test (not in the common model).
[PartyFeature( "FakeMail" )]
public sealed class FakeMailFeatureDriver : ApplicationIdentityFeatureDriver
{
    public FakeMailFeatureDriver( ApplicationIdentityService s ) : base( s ) { }

    protected override Task<bool> SetupAsync( FeatureLifetimeContext context ) => Task.FromResult( true );

    protected override Task<bool> SetupDynamicRemoteAsync( FeatureLifetimeContext context, IOwnedParty party ) => Task.FromResult( true );

    protected override Task TeardownDynamicRemoteAsync( FeatureLifetimeContext context, IOwnedParty party ) => Task.CompletedTask;

    protected override Task TeardownAsync( FeatureLifetimeContext context ) => Task.CompletedTask;
}

[PartyFeatureOption( "Notify", OptOut = true ), Requires<FakeMailFeatureDriver>]
public sealed class NotifyOption : IPartyComponentOption<FakePartyFeatureDriver>
{
}

// A non optional [RequiredBy<T>]: Main requires Tracing (Tracing comes first and can be enabled alone).
// Used only by its own test (not in the common model).
[PartyFeatureOption( "Tracing" ), RequiredBy<MainOption>]
public sealed class TracingOption : IPartyComponentOption<FakePartyFeatureDriver>
{
}

/// <summary>
/// A fake client feature type and a client feature type derived from it ("Fake" and "FakeDerived").
/// </summary>
[PartyClientFeature( "Fake" )]
public class FakeClientFeature : ClientFeature
{
    public FakeClientFeature( PartyClient client ) : base( client ) { }
}

[PartyClientFeature( "FakeDerived" )]
public sealed class FakeDerivedClientFeature : FakeClientFeature
{
    public FakeDerivedClientFeature( PartyClient client ) : base( client ) { }
}

// An option of every FakeClientFeature, and one of the derived feature only, that comes after it.
[PartyClientFeatureOption( "Caching" )]
public sealed class CachingOption : IPartyComponentOption<FakeClientFeature>
{
}

[PartyClientFeatureOption( "DerivedOnly" ), Requires<CachingOption>]
public sealed class DerivedOnlyOption : IPartyComponentOption<FakeDerivedClientFeature>
{
}

/// <summary>
/// The fake client features have no configuration model: their section has only their options (the PartyClient feature
/// refuses any other key and selects the options).
/// </summary>
public sealed class FakeClientFeatureDriver : ClientFeatureDriver<FakeClientFeature>
{
    protected override FakeClientFeature? Create( IActivityMonitor monitor, PartyClient client ) => new( client );
}

public sealed class FakeDerivedClientFeatureDriver : ClientFeatureDriver<FakeDerivedClientFeature>
{
    protected override FakeDerivedClientFeature? Create( IActivityMonitor monitor, PartyClient client ) => new( client );
}

/// <summary>
/// The requirements: an abstraction (unique), a feature that implements it, another one that implements it too, a
/// feature that requires it and a feature that requires the (not allowed by default) FakePartyFeatureDriver.
/// </summary>
[IsSingle]
public interface IFakeBuild : IPartyComponentAbstraction
{
}

/// <summary>
/// The model of the <see cref="BuildClientFeature"/>: its Compile key is read by the build and burnt.
/// </summary>
public sealed class BuildConfiguration : IConfigurationModel
{
    [Compile]
    public int? Port { get; init; }
}

[PartyClientFeature( "Build" )]
public sealed class BuildClientFeature : ClientFeature, IFakeBuild
{
    public BuildClientFeature( PartyClient client, BuildConfiguration model ) : base( client )
    {
        Model = model;
    }

    public BuildConfiguration Model { get; }
}

/// <summary>
/// An option of "Build" that requires another feature of its client: "Serve" (created after "Build", that it requires).
/// </summary>
[PartyClientFeatureOption( "Window" ), Requires<ServeClientFeature>]
public sealed class WindowOption : IPartyComponentOption<BuildClientFeature>
{
    public WindowOption( WindowOptionConfiguration configuration ) => Configuration = configuration;

    public WindowOptionConfiguration Configuration { get; }
}

public sealed class WindowOptionConfiguration : IConfigurationModel
{
    public string Title { get; init; } = "Window";
}

/// <summary>
/// An option of "Serve" that requires an option of another feature of its client and an option of a party feature.
/// Used only by its own tests.
/// </summary>
[PartyClientFeatureOption( "Desk" ), Requires<WindowOption>, Requires<MainOption>]
public sealed class DeskOption : IPartyComponentOption<ServeClientFeature>
{
}

/// <summary>
/// An option of a party feature that requires an option of another party feature. Used only by its own tests.
/// </summary>
[PartyFeatureOption( "Signed" ), Requires<MainOption>]
public sealed class SignedOption : IPartyComponentOption<FakeMailFeatureDriver>
{
}

[PartyClientFeature( "OtherBuild" )]
public sealed class OtherBuildClientFeature : ClientFeature, IFakeBuild
{
    public OtherBuildClientFeature( PartyClient client ) : base( client ) { }
}

[Requires<IFakeBuild>]
[PartyClientFeature( "Serve" )]
public sealed class ServeClientFeature : ClientFeature
{
    public ServeClientFeature( PartyClient client ) : base( client ) { }

    protected override void ContributeDescription( ClientDescriptionBuilder builder ) => builder.RequestPath = "/";
}

[Requires<FakePartyFeatureDriver>]
[PartyClientFeature( "NeedsFake" )]
public sealed class NeedsFakeClientFeature : ClientFeature
{
    public NeedsFakeClientFeature( PartyClient client ) : base( client ) { }
}

/// <summary>
/// Requires a client feature: a client that declares "NeedsBuild" has "Build".
/// </summary>
[Requires<BuildClientFeature>]
[PartyClientFeature( "NeedsBuild" )]
public sealed class NeedsBuildClientFeature : ClientFeature
{
    public NeedsBuildClientFeature( PartyClient client ) : base( client ) { }
}

public sealed class NeedsBuildClientFeatureDriver : ClientFeatureDriver<NeedsBuildClientFeature>
{
    protected override NeedsBuildClientFeature? Create( IActivityMonitor monitor, PartyClient client )
        => client.GetFeature<BuildClientFeature>() != null ? new( client ) : null;
}

public sealed class BuildClientFeatureDriver : ClientFeatureDriver<BuildClientFeature, BuildConfiguration>
{
    protected override BuildClientFeature? Create( IActivityMonitor monitor, PartyClient client, BuildConfiguration model ) => new( client, model );
}

public sealed class OtherBuildClientFeatureDriver : ClientFeatureDriver<OtherBuildClientFeature>
{
    protected override OtherBuildClientFeature? Create( IActivityMonitor monitor, PartyClient client ) => new( client );
}

public sealed class ServeClientFeatureDriver : ClientFeatureDriver<ServeClientFeature>
{
    // A feature finds the features that it requires (created before it).
    protected override ServeClientFeature? Create( IActivityMonitor monitor, PartyClient client )
        => client.GetFeature<IFakeBuild>() != null ? new( client ) : null;
}

public sealed class NeedsFakeClientFeatureDriver : ClientFeatureDriver<NeedsFakeClientFeature>
{
    protected override NeedsFakeClientFeature? Create( IActivityMonitor monitor, PartyClient client ) => new( client );
}

/// <summary>
/// The configuration of the <see cref="ModeledOption"/>.
/// </summary>
public sealed class ModeledOptionConfiguration : IConfigurationModel
{
    public required string Name { get; init; }

    public int Count { get; init; } = 1;
}

[PartyFeatureOption( "Modeled" )]
public sealed class ModeledOption : IPartyComponentOption<FakePartyFeatureDriver>
{
    public ModeledOption( ModeledOptionConfiguration configuration ) => Configuration = configuration;

    public ModeledOptionConfiguration Configuration { get; }
}

/// <summary>
/// The model of the <see cref="FakeCompiledFeatureDriver"/>: its Compile value is read by the build for every party,
/// along its levels, and burnt where it is written.
/// </summary>
public sealed class CompiledFeatureConfiguration : IConfigurationModel
{
    [Compile]
    public string? Mode { get; init; }

    public int Timeout { get; init; } = 30;
}

/// <summary>
/// An opt-out feature of the local parties and of the remotes whose model has a Compile value.
/// </summary>
[PartyFeature( "FakeCompiled", OptOut = true )]
public sealed class FakeCompiledFeatureDriver : ApplicationIdentityFeatureDriver<CompiledFeatureConfiguration>
{
    public FakeCompiledFeatureDriver( ApplicationIdentityService s ) : base( s ) { }

    protected override Task<bool> SetupAsync( FeatureLifetimeContext context ) => Task.FromResult( true );

    protected override Task<bool> SetupDynamicRemoteAsync( FeatureLifetimeContext context, IOwnedParty party ) => Task.FromResult( true );

    protected override Task TeardownDynamicRemoteAsync( FeatureLifetimeContext context, IOwnedParty party ) => Task.CompletedTask;

    protected override Task TeardownAsync( FeatureLifetimeContext context ) => Task.CompletedTask;
}
