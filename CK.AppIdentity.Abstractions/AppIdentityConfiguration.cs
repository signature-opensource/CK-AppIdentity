using CK.Core;
using Microsoft.Extensions.Configuration;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Threading;

namespace CK.AppIdentity;

/// <summary>
/// The <c>"AppIdentity"</c> configurable singleton of an App: the identity of the application (its local party), its
/// remotes and its tenant domains, as written in the configuration.
/// <code>
/// "AppIdentity": {
///   "FullName": "Sample/$Back",
///   "Defaults": { "KeyManagement": true },          // Pulled by the parties below (their features).
///   "Local": { "HttpEndpoint": { ... } },             // The local party: the application.
///   "Remotes": { "Front": { "Address": "..." } },     // The remotes, keyed by their party name.
///   "Tenants": { "Acme": { "Local": { ... } } }       // The tenant domains, keyed by their party name.
/// }
/// </code>
/// <para>
/// It is read once at start by the generated code, on its own section (its "Defaults" are not read: they are the bag of
/// the parties below). The names are not resolved here: the <c>ApplicationIdentityService</c> resolves them (the
/// defaults of the host, the names of the remotes and of the tenant domains, their full names, the instances of the
/// templates).
/// </para>
/// </summary>
[ConfigurableSingleton( "AppIdentity" )]
public sealed class AppIdentityConfiguration : IConfigurableSingletonAutoService
{
    // A string (not a NormalizedPath struct) so that it is read and written atomically.
    static string? _defaultStoreRootPath;
    static bool _defaultStoreRootPathSet;
    static readonly object _defaultStoreRootPathLock = new object();

    /// <summary>
    /// The "Default" domain name used when no domain name is configured for the application
    /// (the <see cref="CoreApplicationIdentity.DefaultDomainName"/> "Undefined" denotes an external party).
    /// </summary>
    public const string DefaultRootDomainName = "Default";

    /// <summary>
    /// The "External" domain name: the domain of the external parties. "Undefined" (the <see cref="CoreApplicationIdentity.DefaultDomainName"/>)
    /// is normalized to "External".
    /// </summary>
    public const string ExternalDomainName = "External";

    /// <summary>
    /// The name of the folder of the development data of a solution, at the root of its git working folder
    /// (<see cref="LocalDevSolution.SolutionFolder"/>): "#Dev". Its content is ignored by git (its ".gitignore" is "*").
    /// <para>
    /// A host in Development that doesn't configure its <see cref="StoreRootPath"/> uses "#Dev/Store" when it runs from a
    /// solution (<c>IApplicationIdentityService.IsDevStore</c>), unless the <see cref="DefaultStoreRootPath"/> has been set
    /// (by tests).
    /// </para>
    /// </summary>
    public const string DevFolderName = "#Dev";

    /// <summary>
    /// The default <see cref="TrashBinRetention"/> is 7 days.
    /// </summary>
    public static readonly TimeSpan DefaultTrashBinRetention = TimeSpan.FromDays( 7 );

    /// <summary>
    /// Gets the full name of the application: <c>"Domain/$Party/#Environment"</c>. The party and the environment can be
    /// omitted (<see cref="PartyName"/>, <see cref="EnvironmentName"/>, otherwise the defaults of the host). When it is
    /// written, <see cref="DomainName"/> can't be.
    /// </summary>
    public string? FullName { get; init; }

    /// <summary>
    /// Gets the domain name, when <see cref="FullName"/> doesn't give it. Defaults to <see cref="DefaultRootDomainName"/>.
    /// </summary>
    public string? DomainName { get; init; }

    /// <summary>
    /// Gets the party name, when <see cref="FullName"/> doesn't give it (the leading '$' is optional). Defaults to the
    /// application name of the host.
    /// </summary>
    public string? PartyName { get; init; }

    /// <summary>
    /// Gets the environment name, when <see cref="FullName"/> doesn't give it (it starts with a '#', "#Development" is
    /// "#Dev"). Defaults to the environment of the host.
    /// </summary>
    public string? EnvironmentName { get; init; }

    /// <summary>
    /// Gets the configuration of the local party: the application.
    /// </summary>
    public LocalPartyConfiguration Local { get; init; } = new LocalPartyConfiguration();

    /// <summary>
    /// Gets the remotes of the application, keyed by their party name (without '$'). A remote is in the domain and the
    /// environment of the application unless it writes them. An entry with <c>"InstanceCount"</c>, <c>"Instances"</c> or
    /// <c>"MaxInstanceCount"</c> is a template: one remote per instance (see <see cref="RemotePartyTemplate"/>).
    /// </summary>
    public IReadOnlyDictionary<string, RemotePartyConfiguration> Remotes { get; init; } = ImmutableDictionary<string, RemotePartyConfiguration>.Empty;

    /// <summary>
    /// Gets the tenant domains of the application, keyed by their party name (without '$'): the last part of their
    /// domain, <c>"{the domain of the application}/{key}"</c> unless they write it. An entry with <c>"InstanceCount"</c>,
    /// <c>"Instances"</c> or <c>"MaxInstanceCount"</c> is a template: one tenant domain per instance (see
    /// <see cref="TenantDomainTemplate"/>).
    /// </summary>
    public IReadOnlyDictionary<string, TenantConfiguration> Tenants { get; init; } = ImmutableDictionary<string, TenantConfiguration>.Empty;

    /// <summary>
    /// Gets the file storage root path. When not configured, the store is private: the <see cref="DefaultStoreRootPath"/>,
    /// or the "#Dev/Store" of the solution for a host in Development that runs from a solution. A relative path is
    /// resolved against the content root of the host (a private store); a fully qualified path is a shared store whose
    /// permissions are managed by the operator (see <c>IApplicationIdentityService.StoreRootPath</c>).
    /// </summary>
    public string? StoreRootPath { get; init; }

    /// <summary>
    /// Gets how long trashed files are kept in the trash bins: a <see cref="TimeSpan"/> like "7.00:00:00" or "12:00:00"
    /// (0 deletes the trashed files at the next purge). Defaults to <see cref="DefaultTrashBinRetention"/>.
    /// </summary>
    public TimeSpan TrashBinRetention { get; init; } = DefaultTrashBinRetention;

    /// <summary>
    /// Gets whether the configuration must be strictly checked: warnings are errors. When not configured, it is true
    /// except in the "#Dev" environment.
    /// </summary>
    public bool? StrictConfigurationMode { get; init; }

    /// <inheritdoc />
    public void Validate( IConfigurationValidationContext context )
    {
        if( TrashBinRetention < TimeSpan.Zero )
        {
            context.Error( $"Invalid '{context.Path}:TrashBinRetention': '{TrashBinRetention}' must be a positive TimeSpan (like \"7.00:00:00\" for 7 days)." );
        }
    }

    /// <summary>
    /// Gets or sets the default store path that is by default "<see cref="Environment.SpecialFolder.LocalApplicationData"/>/CK-AppIdentity".
    /// <para>
    /// This is primarily intended for tests and must be set prior to any access to this property: once this property is accessed or set,
    /// its value is settled and setting a different value throws an <see cref="InvalidOperationException"/>.
    /// </para>
    /// <para>
    /// The value must be a valid fully qualified path (otherwise an <see cref="ArgumentException"/> is thrown).
    /// </para>
    /// </summary>
    public static NormalizedPath DefaultStoreRootPath
    {
        get
        {
            var p = Volatile.Read( ref _defaultStoreRootPath );
            if( p == null )
            {
                lock( _defaultStoreRootPathLock )
                {
                    p = _defaultStoreRootPath;
                    if( p == null )
                    {
                        p = Environment.GetFolderPath( Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify );
                        p = new NormalizedPath( Path.Combine( p, "CK-AppIdentity" ) ).Path;
                        Volatile.Write( ref _defaultStoreRootPath, p );
                    }
                }
            }
            return p;
        }
        set
        {
            Throw.CheckArgument( "The default store root path must be a valid fully qualified path.",
                                 FileUtil.IndexOfInvalidPathChars( value.Path ) < 0 && Path.IsPathFullyQualified( value.Path ) );
            lock( _defaultStoreRootPathLock )
            {
                var p = _defaultStoreRootPath;
                if( p == null )
                {
                    Volatile.Write( ref _defaultStoreRootPath, value.Path );
                    _defaultStoreRootPathSet = true;
                }
                else if( p != value.Path )
                {
                    Throw.InvalidOperationException( $"The DefaultStoreRootPath is already settled to '{p}', it can't be changed to '{value}'." );
                }
            }
        }
    }

    // Whether the DefaultStoreRootPath has been set (by tests): the "#Dev/Store" of the solution is not used.
    internal static bool IsDefaultStoreRootPathSet => _defaultStoreRootPathSet;

    // A string (not a NormalizedPath struct) so that it is read and written atomically.
    static string? _testDevStoreRootPath;

    /// <summary>
    /// Gets or sets the development store that a test gives to a host in Development, instead of the "#Dev/Store" of the
    /// solution: for the test helpers only (CK.Testing.AppIdentity's <c>AppIdentityTestHelper.DevStoreRootPath</c>).
    /// </summary>
    public static string? TestDevStoreRootPath
    {
        get => Volatile.Read( ref _testDevStoreRootPath );
        set => Volatile.Write( ref _testDevStoreRootPath, value );
    }

    /// <summary>
    /// Reads a configuration from an "AppIdentity" section (its description built by reflection): for the tests and the
    /// tools. An application receives its configured singleton.
    /// </summary>
    /// <param name="monitor">The monitor that receives the errors.</param>
    /// <param name="configuration">The "AppIdentity" section.</param>
    /// <returns>The configuration or null on error.</returns>
    public static AppIdentityConfiguration? Create( IActivityMonitor monitor, IConfigurationSection configuration )
    {
        Throw.CheckNotNullArgument( monitor );
        Throw.CheckNotNullArgument( configuration );
        // The section is read below a root (as the generated code reads it below the root of the host's configuration):
        // the resolution finds the "AppIdentity" section from its parties (the "Defaults" report, the dynamic parties). An
        // immutable section keeps its own tree; another one is read below an anonymous root.
        var section = configuration as ImmutableConfigurationSection
                      ?? new ImmutableConfigurationSection( new RootSection( configuration ) ).GetChildren()[0];
        var collector = new UserMessageCollector( new CurrentCultureInfo( new TranslationService(), NormalizedCultureInfo.CodeDefault ) );
        ConfigurationModelReader.TryRead<AppIdentityConfiguration>( [section], section.Path, collector, out var model );
        collector.DumpLogs( monitor );
        return model;
    }

    /// <summary>
    /// Reads a configuration from an "AppIdentity" section that is set up by a callback (see <see cref="Create(IActivityMonitor, IConfigurationSection)"/>):
    /// for the tests.
    /// </summary>
    /// <param name="monitor">The monitor that receives the errors.</param>
    /// <param name="configuration">Configures the "AppIdentity" section.</param>
    /// <returns>The configuration or null on error.</returns>
    public static AppIdentityConfiguration? Create( IActivityMonitor monitor, Action<MutableConfigurationSection> configuration )
    {
        Throw.CheckNotNullArgument( configuration );
        var c = new MutableConfigurationSection( "AppIdentity" );
        configuration( c );
        return Create( monitor, c );
    }

    // An anonymous root that holds a section: the section is a child of a section (its lookup parent).
    sealed class RootSection( IConfigurationSection child ) : IConfigurationSection
    {
        public string Key => string.Empty;

        public string Path => string.Empty;

        public string? Value { get => null; set => Throw.NotSupportedException(); }

        public string? this[string key] { get => null; set => Throw.NotSupportedException(); }

        public IEnumerable<IConfigurationSection> GetChildren() => [child];

        public IConfigurationSection GetSection( string key ) => Throw.NotSupportedException<IConfigurationSection>();

        public Microsoft.Extensions.Primitives.IChangeToken GetReloadToken() => Util.NoChangeToken;
    }
}
