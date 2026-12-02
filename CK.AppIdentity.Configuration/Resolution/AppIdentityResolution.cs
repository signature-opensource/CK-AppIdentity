using CK.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CK.AppIdentity;

/// <summary>
/// The descriptions of the models that the resolution reads itself: the instances of the templates and the dynamic
/// remotes. The run time receives the generated ones (no reflection), the build and the tests describe them by
/// reflection (<see cref="ByReflection"/>).
/// </summary>
/// <param name="Remote">The description of <see cref="RemotePartyConfiguration"/>.</param>
/// <param name="Tenant">The description of <see cref="TenantConfiguration"/>.</param>
sealed record AppIdentityModels( ConfigurationModelDescription Remote, ConfigurationModelDescription Tenant )
{
    static AppIdentityModels? _byReflection;

    /// <summary>
    /// Gets the descriptions built by reflection: for the build and the tests.
    /// </summary>
    public static AppIdentityModels ByReflection => _byReflection ??= new AppIdentityModels( ConfigurationModelDescription.Get( typeof( RemotePartyConfiguration ) ),
                                                                                              ConfigurationModelDescription.Get( typeof( TenantConfiguration ) ) );
}

/// <summary>
/// What the host gives to the resolution: the defaults of the names of the application and the base path of a relative
/// store.
/// </summary>
/// <param name="PartyName">The default party name (the application name of the host), null when there is none.</param>
/// <param name="EnvironmentName">The default environment name.</param>
/// <param name="BasePath">The fully qualified path against which a relative store is resolved, null when there is none.</param>
/// <param name="DevStoreRootPath">The "#Dev/Store" of the solution, used when no store is configured (or the empty path).</param>
/// <param name="IsDevelopmentHost">Whether the host is in Development, null when there is no host.</param>
readonly record struct HostDefaults( string? PartyName,
                                     string EnvironmentName,
                                     string? BasePath = null,
                                     NormalizedPath DevStoreRootPath = default,
                                     bool? IsDevelopmentHost = null )
{
    /// <summary>
    /// The defaults without host: no party name, the "#Dev" environment.
    /// </summary>
    public static HostDefaults None => new HostDefaults( null, CoreApplicationIdentity.DefaultEnvironmentName );

    /// <summary>
    /// Gets the defaults of a host: its application name is the party name, its environment the environment name ("#Dev"
    /// in Development), its content root the base path of a relative store; in Development, the "#Dev/Store" of the
    /// solution is the default store (unless the <see cref="AppIdentityConfiguration.DefaultStoreRootPath"/> has been set;
    /// a test can give it, see <c>AppIdentityTestHelper.DevStoreRootPath</c> in CK.Testing.AppIdentity).
    /// </summary>
    /// <param name="hostEnvironment">The environment of the host.</param>
    /// <returns>The defaults.</returns>
    public static HostDefaults FromHost( IHostEnvironment hostEnvironment )
    {
        var env = hostEnvironment.EnvironmentName;
        if( string.IsNullOrWhiteSpace( env ) || env.Equals( Environments.Development, StringComparison.OrdinalIgnoreCase ) )
        {
            env = CoreApplicationIdentity.DefaultEnvironmentName;
        }
        else if( env[0] != '#' )
        {
            env = '#' + env;
        }
        if( env.Length > CoreApplicationIdentity.EnvironmentNameMaxLength )
        {
            env = env.Substring( 0, CoreApplicationIdentity.EnvironmentNameMaxLength );
        }
        var devStore = hostEnvironment.IsDevelopment() && AppIdentityConfiguration.TestDevStoreRootPath is { } testDevStore
                        ? new NormalizedPath( testDevStore )
                        : GetDevStoreRootPath( hostEnvironment.IsDevelopment(), AppIdentityConfiguration.IsDefaultStoreRootPathSet, LocalDevSolution.SolutionFolder );
        return new HostDefaults( string.IsNullOrEmpty( hostEnvironment.ApplicationName ) ? null : hostEnvironment.ApplicationName,
                                 env,
                                 hostEnvironment.ContentRootPath,
                                 devStore,
                                 hostEnvironment.IsDevelopment() );
    }

    /// <summary>
    /// Gets the "#Dev/Store" of the solution in Development (when the <see cref="AppIdentityConfiguration.DefaultStoreRootPath"/>
    /// has not been set), or the empty path.
    /// </summary>
    internal static NormalizedPath GetDevStoreRootPath( bool isDevelopment, bool isDefaultStoreRootPathSet, NormalizedPath solutionFolder )
    {
        return isDevelopment && !isDefaultStoreRootPathSet && !solutionFolder.IsEmptyPath
                ? solutionFolder.AppendPart( AppIdentityConfiguration.DevFolderName ).AppendPart( "Store" )
                : default;
    }
}

/// <summary>
/// The resolution of an <see cref="AppIdentityConfiguration"/>: the names of the application (with the defaults of the
/// host), the names of its remotes and of its tenant domains (the ones of their level unless they write them), their
/// full names (unique regardless of the case), the instances of the templates, the store and the strictness. Shared by
/// the run time (the <c>ApplicationIdentityService</c>) and the build check.
/// </summary>
sealed class AppIdentityResolution
{
    /// <summary>
    /// The section name of the configuration.
    /// </summary>
    public const string SectionName = "AppIdentity";

    AppIdentityResolution( AppIdentityConfiguration configuration,
                           AppIdentityModels models,
                           PartyNames names,
                           ResolvedLocal local,
                           List<ResolvedRemote> remotes,
                           List<RemotePartyTemplate> remoteTemplates,
                           List<ResolvedTenant> tenants,
                           List<TenantDomainTemplate> tenantTemplates,
                           StoreFileSystem store,
                           bool strictMode )
    {
        Configuration = configuration;
        Models = models;
        Names = names;
        Local = local;
        Remotes = remotes;
        RemoteTemplates = remoteTemplates;
        Tenants = tenants;
        TenantTemplates = tenantTemplates;
        Store = store;
        StrictConfigurationMode = strictMode;
    }

    public AppIdentityConfiguration Configuration { get; }

    public AppIdentityModels Models { get; }

    public PartyNames Names { get; }

    public ResolvedLocal Local { get; }

    public List<ResolvedRemote> Remotes { get; }

    public List<RemotePartyTemplate> RemoteTemplates { get; }

    public List<ResolvedTenant> Tenants { get; }

    public List<TenantDomainTemplate> TenantTemplates { get; }

    public StoreFileSystem Store { get; }

    public bool StrictConfigurationMode { get; }

    public TimeSpan TrashBinRetention => Configuration.TrashBinRetention;

    /// <summary>
    /// Resolves the names of the application only: what the host needs to initialize the <see cref="CoreApplicationIdentity"/>.
    /// </summary>
    /// <param name="monitor">The monitor that receives the errors.</param>
    /// <param name="configuration">The configuration.</param>
    /// <param name="defaults">The defaults of the host.</param>
    /// <param name="names">The names.</param>
    /// <returns>True on success, false on error.</returns>
    public static bool TryResolveNames( IActivityMonitor monitor, AppIdentityConfiguration configuration, HostDefaults defaults, out PartyNames names )
    {
        bool success = PartyNames.TryRead( monitor,
                                           SectionName,
                                           configuration.FullName,
                                           configuration.DomainName,
                                           configuration.PartyName,
                                           configuration.EnvironmentName,
                                           AppIdentityConfiguration.DefaultRootDomainName,
                                           defaults.PartyName,
                                           defaults.EnvironmentName,
                                           out names );
        if( success && names.DomainName == AppIdentityConfiguration.ExternalDomainName )
        {
            Throw.DebugAssert( CoreApplicationIdentity.DefaultDomainName == "Undefined" );
            monitor.Error( $"The domain name of the application cannot be \"External\" or \"Undefined\". This name denotes an external system." );
            success = false;
        }
        return success;
    }

    /// <summary>
    /// Resolves a configuration. Every error is logged; the warnings are errors when the configuration is strict.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="configuration">The configuration.</param>
    /// <param name="models">The descriptions of the models.</param>
    /// <param name="defaults">The defaults of the host.</param>
    /// <returns>The resolution or null on error.</returns>
    public static AppIdentityResolution? Resolve( IActivityMonitor monitor,
                                                  AppIdentityConfiguration configuration,
                                                  AppIdentityModels models,
                                                  HostDefaults defaults )
    {
        Throw.CheckNotNullArgument( monitor );
        Throw.CheckNotNullArgument( configuration );
        Throw.CheckNotNullArgument( models );
        using var gLog = monitor.OpenInfo( "Resolving the AppIdentity configuration." );
        // The strict mode is known only once the names are read: warnings are tracked from the start
        // and the tracker is closed once the whole configuration has been analyzed.
        using var warnTracker = new WarnTracker( monitor );

        bool nameSuccess = TryResolveNames( monitor, configuration, defaults, out var names );
        bool success = nameSuccess;
        bool strictMode = configuration.StrictConfigurationMode ?? names.EnvironmentName != CoreApplicationIdentity.DefaultEnvironmentName;

        var reader = new PartyReader( monitor, models );
        // The local party is a party: no remote can have its FullName (they would share the same store folder).
        if( nameSuccess ) reader.AddFullName( names.FullName, SectionName );
        var local = reader.ReadLocal( configuration.Local, SectionName );
        success &= local != null;

        var remotes = new List<ResolvedRemote>();
        var remoteTemplates = new List<RemotePartyTemplate>();
        success &= reader.ReadRemotes( configuration.Remotes, SectionName, names.DomainName, names.EnvironmentName, remotes, remoteTemplates );

        var tenants = new List<ResolvedTenant>();
        var tenantTemplates = new List<TenantDomainTemplate>();
        success &= reader.ReadTenants( configuration.Tenants, names.DomainName, names.EnvironmentName, tenants, tenantTemplates );

        var store = CreateStore( monitor, configuration.StoreRootPath, defaults.BasePath, defaults.DevStoreRootPath );
        success &= store != null;

        success &= warnTracker.Close( monitor, strictMode );
        if( success && defaults.IsDevelopmentHost.HasValue )
        {
            success = CheckHostEnvironment( monitor, names.EnvironmentName, defaults.IsDevelopmentHost.Value );
        }
        if( !success )
        {
            monitor.CloseGroup( "Failed." );
            return null;
        }
        return new AppIdentityResolution( configuration, models, names, local!, remotes, remoteTemplates, tenants, tenantTemplates, store!, strictMode );
    }

    /// <summary>
    /// The environment of the party is the reference, the one of the host must follow: a "#Dev" party in a host that is
    /// not in Development is a warning (a production run of the development build is legitimate), another party in a host
    /// in Development is an error (a configuration of a deployment never uses the development store nor the
    /// user-secrets).
    /// </summary>
    internal static bool CheckHostEnvironment( IActivityMonitor monitor, string partyEnvironment, bool isDevelopmentHost )
    {
        bool isDevParty = partyEnvironment == CoreApplicationIdentity.DefaultEnvironmentName;
        if( isDevParty && !isDevelopmentHost )
        {
            monitor.Warn( $"The party is in the \"{partyEnvironment}\" environment but its host is not in Development: a development build runs out of the development (no development store, no user-secrets)." );
        }
        else if( !isDevParty && isDevelopmentHost )
        {
            monitor.Error( $"The party is in the \"{partyEnvironment}\" environment but its host is in Development: a configuration of a deployment doesn't run in Development (the development store, the user-secrets). Set the environment of the host (DOTNET_ENVIRONMENT) or run the build of the deployment." );
            return false;
        }
        return true;
    }

    /// <summary>
    /// Reads dynamic remotes of a local party: a "Remotes" section keyed by name, set up by a callback and anchored below the
    /// local party (the "Defaults" above it apply). A template is not a dynamic remote.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="level">The local party (the application or a tenant domain).</param>
    /// <param name="levelNames">The names of the local party: the default domain and environment of the remotes.</param>
    /// <param name="configuration">Configures the "Remotes" section.</param>
    /// <param name="strictMode">Whether warnings are errors.</param>
    /// <returns>The remotes or null on error.</returns>
    public List<ResolvedRemote>? ReadDynamicRemotes( IActivityMonitor monitor,
                                                     ResolvedLocal level,
                                                     PartyNames levelNames,
                                                     Action<MutableConfigurationSection> configuration,
                                                     bool strictMode )
    {
        using var warnTracker = new WarnTracker( monitor );
        var levelPath = ConfigurationPath.GetParentPath( level.Anchor.Path ) ?? SectionName;
        var m = new MutableConfigurationSection( ConfigurationPath.Combine( levelPath, "Remotes" ) );
        configuration( m );
        // Anchored below the local party: its "Defaults" chain is the one of the remotes of its level.
        var section = new ImmutableConfigurationSection( m, PartyReader.GetParent( level.Anchor ) );
        var reader = new PartyReader( monitor, Models );
        var remotes = new List<ResolvedRemote>();
        bool success = true;
        foreach( var c in section.GetChildren() )
        {
            if( c.Key.Equals( ConfigurationSectionExtension.DefaultsKey, StringComparison.OrdinalIgnoreCase ) ) continue;
            var r = reader.ReadModel<RemotePartyConfiguration>( Models.Remote, c );
            if( r == null )
            {
                success = false;
                continue;
            }
            if( r.IsTemplate )
            {
                monitor.Error( $"'{c.Path}' is a template: a dynamic remote can't be a template." );
                success = false;
                continue;
            }
            success &= reader.ReadRemote( c.Key, r, c.Path, levelNames.DomainName, levelNames.EnvironmentName, null, null, null, remotes );
        }
        success &= warnTracker.Close( monitor, strictMode );
        return success ? remotes : null;
    }

    /// <summary>
    /// Reads dynamic tenant domains: a "Tenants" section keyed by name, set up by a callback and anchored below the local
    /// party of the application (the "Defaults" of the application apply). A template is not a dynamic tenant domain.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="configuration">Configures the "Tenants" section.</param>
    /// <param name="strictMode">Whether warnings are errors.</param>
    /// <returns>The tenant domains or null on error.</returns>
    public List<ResolvedTenant>? ReadDynamicTenants( IActivityMonitor monitor, Action<MutableConfigurationSection> configuration, bool strictMode )
    {
        using var warnTracker = new WarnTracker( monitor );
        var m = new MutableConfigurationSection( ConfigurationPath.Combine( SectionName, "Tenants" ) );
        configuration( m );
        var section = new ImmutableConfigurationSection( m, PartyReader.GetParent( Local.Anchor ) );
        var reader = new PartyReader( monitor, Models );
        var tenants = new List<ResolvedTenant>();
        bool success = true;
        foreach( var c in section.GetChildren() )
        {
            if( c.Key.Equals( ConfigurationSectionExtension.DefaultsKey, StringComparison.OrdinalIgnoreCase ) ) continue;
            var t = reader.ReadModel<TenantConfiguration>( Models.Tenant, c );
            if( t == null )
            {
                success = false;
                continue;
            }
            if( t.IsTemplate )
            {
                monitor.Error( $"'{c.Path}' is a template: a dynamic tenant domain can't be a template." );
                success = false;
                continue;
            }
            success &= reader.ReadTenant( c.Key, t, c.Path, Names.DomainName, Names.EnvironmentName, null, null, tenants );
        }
        success &= warnTracker.Close( monitor, strictMode );
        return success ? tenants : null;
    }

    static StoreFileSystem? CreateStore( IActivityMonitor monitor, string? store, string? basePath, NormalizedPath devStoreRootPath )
    {
        const string path = $"{SectionName}:StoreRootPath";
        store = store?.Trim();
        bool isPrivate = string.IsNullOrEmpty( store );
        bool isRelative = false;
        bool isDevStore = false;
        if( !string.IsNullOrEmpty( store ) )
        {
            if( FileUtil.IndexOfInvalidPathChars( store ) >= 0 )
            {
                monitor.Error( $"Invalid path '{path}'. Invalid characters in '{store}'." );
                return null;
            }
            if( !Path.IsPathFullyQualified( store ) )
            {
                if( basePath == null || !Path.IsPathFullyQualified( basePath ) )
                {
                    monitor.Error( $"Invalid path '{path}'. '{store}' is relative: it requires the content root of the host." );
                    return null;
                }
                // A relative store is in a folder of the application (like the "#Dev" folder of a development solution):
                // it is private.
                store = Path.GetFullPath( Path.Combine( basePath, store ) );
                isPrivate = true;
                isRelative = true;
            }
        }
        else if( !devStoreRootPath.IsEmptyPath )
        {
            // The "#Dev" folder of the solution: created with its ".gitignore" (the build of a party also does it).
            if( !EnsureDevFolder( monitor, devStoreRootPath.RemoveLastPart() ) ) return null;
            store = devStoreRootPath;
            isDevStore = true;
        }
        else
        {
            store = AppIdentityConfiguration.DefaultStoreRootPath;
        }
        var fileSystem = new StoreFileSystem( store, isPrivate, isRelative, isDevStore );
        try
        {
            // Warnings are emitted here, in the scope of the StrictConfigurationMode tracker.
            fileSystem.Initialize( monitor );
        }
        catch( Exception ex )
        {
            monitor.Error( $"Unable to create store directory '{store}'.", ex );
            return null;
        }
        return fileSystem;
    }

    static bool EnsureDevFolder( IActivityMonitor monitor, NormalizedPath devFolder )
    {
        var gitIgnore = devFolder.AppendPart( ".gitignore" );
        try
        {
            if( !File.Exists( gitIgnore ) )
            {
                Directory.CreateDirectory( devFolder );
                File.WriteAllText( gitIgnore, "*" + Environment.NewLine );
                monitor.Info( $"Created the development folder '{devFolder}'." );
            }
            return true;
        }
        catch( Exception ex )
        {
            monitor.Error( $"Unable to create the development folder '{devFolder}'.", ex );
            return false;
        }
    }
}
