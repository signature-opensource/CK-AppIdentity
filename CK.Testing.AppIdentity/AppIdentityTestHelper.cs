using CK.AppIdentity;
using CK.Core;
using CK.TypeCache;
using CK.TypeSet;
using CK.Setup;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System;
using System.Collections.Generic;
using System.Linq;
using static CK.Testing.MonitorTestHelper;

namespace CK.Testing;

/// <summary>
/// Assembles an <see cref="ApplicationIdentityService"/> without the engine, for the tests of the run time. In an
/// application, the engine generates the <see cref="PartyComponentDirectory"/> (the party components, their feature names,
/// their optionality...): here it is computed from the component types by the same analysis (<see cref="PartyComponentAnalysis"/>).
/// </summary>
public static class AppIdentityTestHelper
{
    /// <summary>
    /// Creates the <see cref="PartyComponentDirectory"/> of party component types (the feature drivers, the client
    /// features...), as the engine computes it. Throws on error (see the logs).
    /// </summary>
    /// <param name="components">The party component types.</param>
    /// <returns>The directory.</returns>
    public static PartyComponentDirectory CreateComponentDirectory( IEnumerable<Type> components ) => CreateComponentDirectory( components, null );

    /// <summary>
    /// Gets or sets the dev store of a host in Development: the store of its party when it doesn't configure its
    /// <c>"StoreRootPath"</c> (<see cref="IApplicationIdentityService.IsDevStore"/>), instead of the "#Dev/Store" of the
    /// solution (that the tests don't use: their <see cref="AppIdentityConfiguration.DefaultStoreRootPath"/> is set).
    /// The empty path (the default) resets it. It applies to the whole process: a test that sets it resets it.
    /// <para>
    /// The value must be the empty path or a valid fully qualified path (otherwise an <see cref="ArgumentException"/> is thrown).
    /// </para>
    /// </summary>
    public static NormalizedPath DevStoreRootPath
    {
        get => AppIdentityConfiguration.TestDevStoreRootPath ?? default;
        set
        {
            Throw.CheckArgument( "The dev store root path must be a valid fully qualified path.",
                                 value.IsEmptyPath || (FileUtil.IndexOfInvalidPathChars( value.Path ) < 0 && System.IO.Path.IsPathFullyQualified( value.Path )) );
            AppIdentityConfiguration.TestDevStoreRootPath = value.IsEmptyPath ? null : value.Path;
        }
    }

    /// <summary>
    /// Creates the <see cref="PartyComponentDirectory"/> of party component types with the members of type sets (a
    /// local party's set is named after its party name, a client's set after the client's name): the components that
    /// are not members of the set of a party (or of a client) don't apply to it (see <see cref="PartyComponentDirectory.IsMember"/>).
    /// </summary>
    /// <param name="components">The party component types.</param>
    /// <param name="typeSets">The components that are members of each type set, by the name of the set. Null for none.</param>
    /// <returns>The directory.</returns>
    public static PartyComponentDirectory CreateComponentDirectory( IEnumerable<Type> components, IReadOnlyDictionary<string, IEnumerable<Type>>? typeSets )
    {
        var cache = new GlobalTypeCache();
        var result = PartyComponentAnalysis.Analyze( TestHelper.Monitor, components.Distinct().Select( cache.Get ) );
        Throw.CheckState( "Invalid party components (see the logs).", result != null );
        var sets = typeSets?.ToDictionary( kv => kv.Key, kv => (IReadOnlySet<Type>)kv.Value.ToHashSet() );
        return PartyComponentDirectory.Create( result.Components, result.MultipleAbstractions, sets );
    }

    /// <summary>
    /// Creates the <see cref="PartyComponentDirectory"/> of party component types (see <see cref="CreateComponentDirectory(IEnumerable{Type})"/>).
    /// </summary>
    /// <param name="components">The party component types.</param>
    /// <returns>The directory.</returns>
    public static PartyComponentDirectory CreateComponentDirectory( params Type[] components ) => CreateComponentDirectory( (IEnumerable<Type>)components );

    /// <summary>
    /// Registers what the engine registers in an application: the configuration, the <see cref="ApplicationIdentityService"/>
    /// (and its <see cref="IHostedService"/>), the feature drivers in their order (their dependency order in an
    /// application) and the <see cref="PartyComponentDirectory"/> of the drivers and of the other components.
    /// </summary>
    /// <param name="services">These services.</param>
    /// <param name="configuration">The configuration.</param>
    /// <param name="drivers">The feature driver types (<see cref="ApplicationIdentityFeatureDriver"/>), in their order.</param>
    /// <param name="otherComponents">The other party components of the directory (the client features...).</param>
    /// <returns>These services.</returns>
    public static IServiceCollection AddApplicationIdentityForTests( this IServiceCollection services,
                                                                     AppIdentityConfiguration configuration,
                                                                     IEnumerable<Type> drivers,
                                                                     IEnumerable<Type>? otherComponents = null )
    {
        var d = drivers.ToList();
        services.AddSingleton( configuration );
        services.AddSingleton<ApplicationIdentityService>();
        services.AddSingleton<IHostedService>( sp => sp.GetRequiredService<ApplicationIdentityService>() );
        foreach( var t in d )
        {
            services.AddSingleton( t );
            services.AddSingleton( sp => (IApplicationIdentityFeatureDriver)sp.GetRequiredService( t ) );
        }
        services.AddSingleton( CreateComponentDirectory( d.Concat( otherComponents ?? [] ) ) );
        return services;
    }

    /// <summary>
    /// Registers the configured <c>"AppIdentity"</c> singleton as the generated code registers it in an application: the
    /// <see cref="AppIdentityConfiguration"/> read (by reflection) from the "AppIdentity" section of the configuration of
    /// the builder. The <see cref="ApplicationIdentityService"/> receives it, and the <see cref="CoreApplicationIdentity"/> is
    /// initialized from it as the generated <see cref="ICKomposableMap.ConfigureHost"/> does
    /// (<see cref="AppIdentityHost.InitializeCoreIdentity"/>). Throws on an invalid configuration (see the logs).
    /// </summary>
    /// <param name="builder">This builder.</param>
    /// <returns>This builder.</returns>
    public static HostApplicationBuilder AddAppIdentityConfigurationForTests( this HostApplicationBuilder builder )
    {
        var c = AppIdentityConfiguration.Create( TestHelper.Monitor, builder.Configuration.GetSection( "AppIdentity" ) );
        Throw.CheckState( "Invalid \"AppIdentity\" configuration (see the logs).", c != null );
        builder.Services.AddSingleton( c );
        AppIdentityHost.InitializeCoreIdentity( builder );
        return builder;
    }

    /// <summary>
    /// Registers the <see cref="PartyComponentDirectory"/> of the feature drivers already registered in these services (the
    /// concrete <see cref="ApplicationIdentityFeatureDriver"/> service types) and of other components (the client features,
    /// a driver that is required but not registered...). Call it once the drivers are registered.
    /// </summary>
    /// <param name="services">These services.</param>
    /// <param name="otherComponents">The other party components of the directory.</param>
    /// <returns>These services.</returns>
    public static IServiceCollection AddPartyComponentDirectory( this IServiceCollection services, params Type[] otherComponents )
    {
        var drivers = services.Select( d => d.ServiceType )
                              .Where( t => t.IsClass && !t.IsAbstract && typeof( ApplicationIdentityFeatureDriver ).IsAssignableFrom( t ) );
        services.AddSingleton( CreateComponentDirectory( drivers.Concat( otherComponents ) ) );
        return services;
    }

    /// <summary>
    /// Registers a <see cref="PartyComponentOptionDirectory"/> of option types (<see cref="IPartyComponentOption{TOwner}"/>),
    /// as the engine generates it, but simpler: the options of an owner are in the given order (their topology attributes
    /// are ignored, they have no requirements) and they are the options of their declared owner type only (not of the types
    /// derived from it). Their name and whether they are opt-out come from their attribute; they are created by
    /// reflection: the <see cref="Microsoft.Extensions.Configuration.IConfiguration"/> parameter of their constructor is
    /// their configuration, the other ones are services.
    /// </summary>
    /// <param name="services">These services.</param>
    /// <param name="options">The option types, in their order.</param>
    /// <returns>These services.</returns>
    public static IServiceCollection AddPartyComponentOptions( this IServiceCollection services, params Type[] options )
    {
        var byOwner = new Dictionary<Type, List<PartyComponentOptionInfo>>();
        foreach( var t in options )
        {
            var owner = t.GetInterfaces().Single( i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof( IPartyComponentOption<> ) )
                         .GetGenericArguments()[0];
            var a = t.GetCustomAttributes( inherit: false ).OfType<IPartyComponentOptionAttribute>().Single();
            var ctor = t.GetConstructors().Single();
            // The model of the option: designated by its constructor.
            if( !ConfigurationOwner.TryGet( t, out var modelType, out var ownerError ) )
            {
                Throw.CKException( $"Invalid option '{a.Name}' ('{t.Name}'). {ownerError}" );
            }
            ConfigurationModelDescription? model = null;
            if( modelType != null && !ConfigurationModelDescription.TryGet( modelType, out model, out var modelError ) )
            {
                Throw.CKException( $"Invalid option '{a.Name}' ('{t.Name}'). {modelError}" );
            }
            var info = new PartyComponentOptionInfo( a.Name, t, a.OptOut, [], ( sp, configuration ) =>
            {
                var args = ctor.GetParameters()
                               .Select( p => p.ParameterType == modelType
                                                ? configuration
                                                : sp.GetRequiredService( p.ParameterType ) )
                               .ToArray();
                try
                {
                    return ctor.Invoke( args );
                }
                catch( System.Reflection.TargetInvocationException ex ) when( ex.InnerException != null )
                {
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw( ex.InnerException );
                    throw;
                }
            }, model );
            if( !byOwner.TryGetValue( owner, out var list ) ) byOwner.Add( owner, list = new List<PartyComponentOptionInfo>() );
            list.Add( info );
        }
        services.AddSingleton( PartyComponentOptionDirectory.Create( byOwner.ToDictionary( kv => kv.Key, kv => (IReadOnlyList<PartyComponentOptionInfo>)kv.Value ) ) );
        return services;
    }

    /// <summary>
    /// Creates a service provider with the <see cref="PartyComponentDirectory"/> of party component types: for a test
    /// that creates its <see cref="ApplicationIdentityService"/> and its drivers itself.
    /// </summary>
    /// <param name="components">The party component types.</param>
    /// <returns>The service provider.</returns>
    public static ServiceProvider CreateServiceProvider( params Type[] components )
    {
        var services = new ServiceCollection();
        services.AddSingleton( CreateComponentDirectory( components ) );
        return services.BuildServiceProvider();
    }
}
