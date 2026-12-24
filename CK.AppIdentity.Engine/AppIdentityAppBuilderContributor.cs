using CK.AppIdentity;
using CK.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;

[assembly: CK.Setup.AppBuilderContributor( typeof( CK.Setup.AppIdentityAppBuilderContributor ) )]
// The root key of the central configuration that the contributor reads (see ProjectFromCentral).
// ("Domain" and "GlobalDomainPrefix" are keys of the central configuration itself: the domain of the solution.)
[assembly: CentralConfigurationKey( "Environment" )]

namespace CK.Setup;

/// <summary>
/// Reads the party of each App of the builder ("ckonf.jsonc"): its <c>"AppIdentity"</c> section (the one of the host's
/// "appsettings.json": the <see cref="AppIdentityConfiguration"/>), validated at build time as the run time resolves it
/// (an invalid configuration is a build error).
/// <list type="bullet">
///   <item>A local party (the root, the tenant domains) has no "Types": its set is written with names only, computed by
///   the engine from its configuration (see <see cref="PartyConfigurationCheck"/>). The types of the App are its own
///   "Types" and "ExcludedTypes".</item>
///   <item>The root party of each App is exposed (<see cref="Parties"/>), with the helpers of its components (<see cref="AddTypeSet"/>,
///   <see cref="ReadCompileViews"/>, <see cref="AppendComponents"/>): the plugins of the AppIdentity engine build on it
///   (the clients of the root party: the contributor of CK.AppIdentity.PartyClient.Engine takes this one).</item>
///   <item>The model of a feature of a party (see <see cref="PartyComponentAnalysis.TryGetModelType"/>, the feature found
///   by its name among the <see cref="AppConfiguration.ConfigurableTypes"/>) that has <see cref="ConfigurationLevel.Compile"/>
///   values is read for every party (see <see cref="PartySection"/>) along its levels (its section, then the "Defaults"
///   above it), its options reserved: its Compile view (what the build sees). Its Compile values are burnt where they
///   are written (<see cref="AppConfiguration.AddCompileValue(string)"/>), a "Defaults" included: the run time reads them
///   from the generated code. The contributors receive the Compile views (<see cref="DeclaredParty.CompileViews"/>,
///   <see cref="GetPartyCompileView{TModel}(AppConfiguration, string)"/>) and never read the sections.</item>
/// </list>
/// </summary>
public sealed class AppIdentityAppBuilderContributor : IAppBuilderContributor
{
    // The keys of a fleet App (at its root) that a remote of it receives (it is a remote template).
    static readonly string[] FleetKeys = [ConfigurationTemplate.InstanceCountKey, ConfigurationTemplate.InstancesKey, ConfigurationTemplate.MaxInstanceCountKey];

    readonly List<DeclaredParty> _parties = new();
    // The Compile views of the models of the party features of the root party of each App, by feature name.
    readonly Dictionary<AppConfiguration, Dictionary<string, object>> _partyCompileModels = new();

    /// <summary>
    /// The root party of an App: the plugins of the AppIdentity engine build on it (the clients of the party, see
    /// CK.AppIdentity.PartyClient.Engine).
    /// </summary>
    public sealed class DeclaredParty
    {
        internal DeclaredParty( AppConfiguration app,
                                AppIdentityResolution resolution,
                                ImmutableConfigurationSection local,
                                IReadOnlyList<PartyCompileView> compileViews )
        {
            App = app;
            Resolution = resolution;
            Local = local;
            CompileViews = compileViews;
        }

        /// <summary>
        /// Gets the App.
        /// </summary>
        public AppConfiguration App { get; }

        /// <summary>
        /// Gets the resolved configuration of the party: the first instance of a fleet App (its instances share their type
        /// sets and the components of their root party).
        /// </summary>
        public AppIdentityResolution Resolution { get; }

        /// <summary>
        /// Gets the "AppIdentity:Local" section of the App (the one of the App's section: the instances of a fleet share it).
        /// </summary>
        public ImmutableConfigurationSection Local { get; }

        /// <summary>
        /// Gets the Compile views of the features of the parties that the App declares (see <see cref="PartySection.GetAll"/>):
        /// its root party first, its remotes, its tenant domains and their remotes, the templates.
        /// </summary>
        public IReadOnlyList<PartyCompileView> CompileViews { get; }

        /// <inheritdoc />
        public override string ToString() => $"party '{Resolution.Names.PartyName}' of {App}";
    }

    /// <summary>
    /// The Compile views of the features of a party (see <see cref="PartySection"/>): the features that it has (declared
    /// by its section or by a "Defaults" above it, or opt-out and not turned off) and whose model has
    /// <see cref="ConfigurationLevel.Compile"/> values, read along their levels (its section, then the "Defaults" above
    /// it, the nearest wins). The other values of a model keep their defaults.
    /// </summary>
    public sealed class PartyCompileView
    {
        readonly Dictionary<string, object> _models;

        internal PartyCompileView( PartySection party, Dictionary<string, object> models )
        {
            Party = party;
            _models = models;
        }

        /// <summary>
        /// Gets the party.
        /// </summary>
        public PartySection Party { get; }

        /// <summary>
        /// Gets the keys of the features that have a Compile view (the key of the Remote side of an asymmetric feature
        /// is its name followed by "Remote").
        /// </summary>
        public IReadOnlyCollection<string> FeatureKeys => _models.Keys;

        /// <summary>
        /// Gets the Compile view of the model of a feature: null when the party doesn't have the feature, or when its
        /// model has no Compile value.
        /// </summary>
        /// <typeparam name="TModel">The model type (or one of its base types).</typeparam>
        /// <param name="featureKey">The key of the feature.</param>
        /// <returns>The model or null.</returns>
        public TModel? Get<TModel>( string featureKey ) where TModel : class => _models.GetValueOrDefault( featureKey ) as TModel;

        internal IReadOnlyDictionary<string, object> Models => _models;

        /// <inheritdoc />
        public override string ToString() => Party.ToString();
    }

    /// <summary>
    /// Gets the root party of each App that is a party.
    /// </summary>
    public IReadOnlyList<DeclaredParty> Parties => _parties;

    /// <summary>
    /// Gets the Compile view of the model of a party feature of the root party of an App (read from its
    /// "AppIdentity:Local:{FeatureName}" section: its <see cref="ConfigurationLevel.Compile"/> values, the others at their defaults):
    /// null when the party doesn't declare the feature, or when its model has no Compile value.
    /// </summary>
    /// <typeparam name="TModel">The model type (or one of its base types).</typeparam>
    /// <param name="app">The App.</param>
    /// <param name="featureName">The feature name.</param>
    /// <returns>The model or null.</returns>
    public TModel? GetPartyCompileView<TModel>( AppConfiguration app, string featureName ) where TModel : class
        => _partyCompileModels.GetValueOrDefault( app )?.GetValueOrDefault( featureName ) as TModel;

    /// <summary>
    /// Projects the parties of the central configuration in the Apps of the AppContext. It reads the domain of the
    /// solution (<see cref="CentralConfiguration.Domain"/>) and handles one root key:
    /// <list type="bullet">
    ///   <item>"Environment" (defaults to "#Dev"): the "AppIdentity:FullName" of an App that doesn't write it is
    ///   "{Domain}/{Party}/{Environment}". The name of an App is its party name ("$Front"), possibly after the segments
    ///   of its domain relative to the domain of the solution ("Customers.$Acme" is "{Domain}/Customers/$Acme").</item>
    /// </list>
    /// A remote (of an App or of one of its tenant domains) whose party name is the one of an App of the solution is that
    /// App, unless it writes another domain ("DomainName", "FullName"): an App is not a remote of its own parties, the
    /// keys of a fleet ("InstanceCount", "Instances", "MaxInstanceCount") are the ones of the App (a remote of a fleet is
    /// a remote template), and the domain of the App is written when it is not the one of the level of the remote. Such
    /// a remote can't be in the central "Defaults:App": every App would have it, the App itself included.
    /// A connection between two Apps has two sides: the App that a remote is must have the party of this remote (the App,
    /// or its tenant domain) in its own "Remotes".
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="context">The projection context.</param>
    /// <returns>True on success, false on error.</returns>
    public bool ProjectFromCentral( IActivityMonitor monitor, CentralProjectionContext context )
    {
        // The root keys are claimed by the [assembly: CentralConfigurationKey] of this engine.
        var file = context.Central.File;
        var central = context.Central.Configuration;
        bool success = true;
        var domain = context.Central.Domain;
        if( domain != null && !CoreApplicationIdentity.IsValidDomainName( domain ) )
        {
            monitor.Error( $"Invalid \"Domain\" '{domain}' in '{file}'." );
            success = false;
        }
        var environment = central["Environment"] ?? CoreApplicationIdentity.DefaultEnvironmentName;
        if( !CoreApplicationIdentity.IsValidEnvironmentName( environment ) )
        {
            monitor.Error( $"Invalid \"Environment\" '{environment}' in '{file}' (\"#Dev\" by default: it starts with a '#')." );
            success = false;
        }
        if( !success ) return false;
        // The party of each App: its name is its party name, after the segments of its domain relative to the "Domain".
        var parties = new Dictionary<string, CentralApp>( StringComparer.OrdinalIgnoreCase );
        var appDomains = new Dictionary<CentralApp, string?>();
        foreach( var a in context.Central.AllApps )
        {
            if( !CheckAppName( monitor, file, a, domain, out var nameParty, out var appDomain ) )
            {
                success = false;
                continue;
            }
            appDomains.Add( a, appDomain );
            // A fleet App (a template: "InstanceCount" or "Instances") names its party with a placeholder: "$Trolley-{Name}".
            var partyName = RawPartyName( a.Configuration.GetSection( PartyDeclaration.SectionName ) )
                            ?? (ConfigurationTemplate.IsTemplate( a.Configuration ) ? $"{nameParty}-{{Name}}" : nameParty);
            if( !parties.TryAdd( partyName, a ) )
            {
                monitor.Error( $"The party '{partyName}' of {a} is also the party of {parties[partyName]} in '{file}'." );
                success = false;
            }
        }
        success &= CheckTenantTemplates( monitor, context.Central, domain, appDomains );
        success &= CheckDefaultRemotes( monitor, context.Central, parties, appDomains );
        if( !success ) return false;
        success &= CheckReverseRemotes( monitor, context.Central, parties, appDomains );
        foreach( var a in context.Apps )
        {
            bool needsFullName = appDomains[a.App] is string && a.App.Configuration[$"{PartyDeclaration.SectionName}:FullName"] == null;
            if( needsFullName )
            {
                if( !TryGetObject( monitor, file, a.App, a.Node, PartyDeclaration.SectionName, out var identity ) )
                {
                    success = false;
                    continue;
                }
                var partyName = parties.First( kv => kv.Value == a.App ).Key;
                identity.Insert( 0, "FullName", $"{appDomains[a.App]}/{partyName}/{environment}" );
            }
            // The remotes that are Apps of the solution: the ones of the App and of its tenant domains.
            if( a.Node[PartyDeclaration.SectionName] is not JsonObject appIdentity ) continue;
            var appDomain = appDomains[a.App];
            var configuration = a.App.Configuration.GetSection( PartyDeclaration.SectionName );
            success &= CompleteRemotes( appIdentity, configuration, appDomain );
            if( appIdentity["Tenants"] is JsonObject tenants )
            {
                foreach( var (key, tenant) in tenants )
                {
                    if( key.Equals( "Defaults", StringComparison.OrdinalIgnoreCase ) || tenant is not JsonObject t ) continue;
                    var c = configuration.GetSection( $"Tenants:{key}" );
                    success &= CompleteRemotes( t, c, TenantDomain( c, appDomain ) );
                }
            }

            // LK2-LK3: a remote whose party name is the one of an App of the solution is that App, unless it writes another
            // domain. The fleet keys of the App are copied (a remote of a fleet is a remote template) and its domain is
            // written when it is not the one of the level of the remote.
            bool CompleteRemotes( JsonObject level, IConfigurationSection levelConfiguration, string? levelDomain )
            {
                if( level["Remotes"] is not JsonObject remotes ) return true;
                bool ok = true;
                foreach( var key in remotes.Select( kv => kv.Key ).ToList() )
                {
                    if( key.Equals( "Defaults", StringComparison.OrdinalIgnoreCase ) || key.StartsWith( '$' ) ) continue;
                    var node = remotes[key];
                    if( node is not JsonObject && node?.GetValueKind() != JsonValueKind.True ) continue;
                    var r = levelConfiguration.GetSection( $"Remotes:{key}" );
                    if( FindApp( key, r, parties, appDomains ) is not { } target ) continue;
                    if( target == a.App )
                    {
                        monitor.Error( $"The remote \"{r.Path}\" of {a.App} in '{file}' is the App itself: an App is not a remote of its own parties." );
                        ok = false;
                        continue;
                    }
                    var written = FleetKeys.FirstOrDefault( k => r[k] != null || r.GetSection( k ).GetChildren().Any() );
                    if( written != null )
                    {
                        monitor.Error( $"The remote \"{r.Path}\" of {a.App} in '{file}' is the App {target}: its \"{written}\" is the one of the App (its fleet), it can't be written." );
                        ok = false;
                        continue;
                    }
                    var entry = node as JsonObject;
                    if( entry == null ) remotes[key] = entry = new JsonObject();
                    // A remote of a fleet is a remote template: one remote per instance of the fleet.
                    var fleet = target.Configuration;
                    if( fleet[ConfigurationTemplate.InstanceCountKey] is string count )
                    {
                        entry[ConfigurationTemplate.InstanceCountKey] = int.Parse( count, System.Globalization.CultureInfo.InvariantCulture );
                    }
                    else if( fleet.TryGetSection( ConfigurationTemplate.InstancesKey ) is { } names )
                    {
                        entry[ConfigurationTemplate.InstancesKey] = new JsonArray( names.GetChildren().Select( n => (JsonNode?)JsonValue.Create( n.Value ) ).ToArray() );
                    }
                    // A remote of an Opened fleet is an Opened remote template: its dynamic instances are accepted (by approval).
                    if( fleet[ConfigurationTemplate.MaxInstanceCountKey] is string max )
                    {
                        entry[ConfigurationTemplate.MaxInstanceCountKey] = int.Parse( max, System.Globalization.CultureInfo.InvariantCulture );
                    }
                    // A remote is in the domain of its level unless it writes it.
                    var targetDomain = appDomains[target];
                    if( targetDomain != null
                        && r["DomainName"] == null
                        && DomainOf( r["FullName"] ) == null
                        && !targetDomain.Equals( levelDomain, StringComparison.OrdinalIgnoreCase ) )
                    {
                        entry["DomainName"] = targetDomain;
                    }
                }
                return ok;
            }
        }
        return success;

        // The object at a key of a node, created when it is missing. A section that is true (enabled with its defaults, the
        // way the configurator adds it) becomes an object at its place.
        static bool TryGetObject( IActivityMonitor monitor, NormalizedPath file, CentralApp app, JsonObject node, string key, out JsonObject o )
        {
            if( node[key] is JsonObject existing )
            {
                o = existing;
                return true;
            }
            o = null!;
            if( node.ContainsKey( key ) && node[key]?.GetValueKind() != JsonValueKind.True )
            {
                monitor.Error( $"\"{key}\" of {app} in '{file}' must be an object (or true: enabled with its defaults)." );
                return false;
            }
            o = new JsonObject();
            node[key] = o;
            return true;
        }

        // The tenant templates of the System (the central configuration sees all its Apps): an Opened tenant template owns
        // its domain prefix (its run-time tenants are named by their creator), so no other party of the System has its
        // domain directly under it, and no other tenant template has the same prefix. (A fleet App has no tenants: each
        // process of a fleet is one party, see PartyDeclaration.)
        static bool CheckTenantTemplates( IActivityMonitor monitor, CentralConfiguration central, string? domain, Dictionary<CentralApp, string?> appDomains )
        {
            bool success = true;
            var file = central.File;
            var prefixes = new List<(string Prefix, string Path)>();
            var domains = new List<(string Domain, string Path)>();
            if( domain != null ) domains.Add( (domain, "Domain") );
            foreach( var a in central.AllApps )
            {
                // The domain of the App: the one of its "FullName", or the one its name derives.
                var identity = a.Configuration.GetSection( PartyDeclaration.SectionName );
                string? appDomain = DomainOf( identity["FullName"] );
                if( appDomain != null ) domains.Add( (appDomain, $"{identity.Path}:FullName") );
                else if( (appDomain = appDomains.GetValueOrDefault( a )) != null ) domains.Add( (appDomain, $"{a.Configuration.Path} ({a})") );
                CollectRemotes( identity.GetSection( "Remotes" ), domains );
                foreach( var t in identity.GetSection( "Tenants" ).GetChildren() )
                {
                    var d = TenantDomain( t, appDomain );
                    if( ConfigurationTemplate.IsTemplate( t ) )
                    {
                        if( t[ConfigurationTemplate.MaxInstanceCountKey] != null
                            && d != null
                            && d.EndsWith( "/{Name}", StringComparison.OrdinalIgnoreCase ) )
                        {
                            prefixes.Add( (d.Substring( 0, d.Length - 7 ), t.Path) );
                        }
                        continue;
                    }
                    if( d != null ) domains.Add( (d, t.Path) );
                    CollectRemotes( t.GetSection( "Remotes" ), domains );
                }
            }
            for( int i = 0; i < prefixes.Count; ++i )
            {
                var (prefix, path) = prefixes[i];
                for( int j = i + 1; j < prefixes.Count; ++j )
                {
                    if( prefixes[j].Prefix.Equals( prefix, StringComparison.OrdinalIgnoreCase ) )
                    {
                        monitor.Error( $"The Opened tenant templates '{path}' and '{prefixes[j].Path}' of '{file}' have the same domain prefix '{prefix}': a tenant template owns its prefix." );
                        success = false;
                    }
                }
                foreach( var (d, dPath) in domains )
                {
                    if( d.Length > prefix.Length + 1
                        && d.StartsWith( prefix, StringComparison.OrdinalIgnoreCase )
                        && d[prefix.Length] == '/'
                        && d.IndexOf( '/', prefix.Length + 1 ) < 0 )
                    {
                        monitor.Error( $"The domain '{d}' of '{dPath}' is under the domain prefix '{prefix}' of the Opened tenant template '{path}' in '{file}': a tenant template owns its prefix (its run-time tenants are named by their creator)." );
                        success = false;
                    }
                }
            }
            return success;

            // The remotes that write their domain (the others are in the domain of their level).
            static void CollectRemotes( Microsoft.Extensions.Configuration.IConfigurationSection remotes, List<(string Domain, string Path)> domains )
            {
                foreach( var r in remotes.GetChildren() )
                {
                    if( (r["DomainName"] ?? DomainOf( r["FullName"] )) is string d ) domains.Add( (d, r.Path) );
                }
            }
        }

        // LK4: a remote of the central "Defaults:App" (merged in every App after the projection) can't be an App of the
        // solution: every App would have it, the App itself included.
        static bool CheckDefaultRemotes( IActivityMonitor monitor,
                                         CentralConfiguration central,
                                         Dictionary<string, CentralApp> parties,
                                         Dictionary<CentralApp, string?> appDomains )
        {
            bool success = true;
            var identity = central.Configuration.GetSection( $"Defaults:App:{PartyDeclaration.SectionName}" );
            var levels = identity.GetSection( "Tenants" ).GetChildren()
                                 .Where( t => !t.Key.Equals( "Defaults", StringComparison.OrdinalIgnoreCase ) )
                                 .Prepend( identity );
            foreach( var level in levels )
            {
                foreach( var r in level.GetSection( "Remotes" ).GetChildren() )
                {
                    if( r.Key.Equals( "Defaults", StringComparison.OrdinalIgnoreCase ) || r.Key.StartsWith( '$' ) ) continue;
                    if( FindApp( r.Key, r, parties, appDomains ) is { } target )
                    {
                        monitor.Error( $"The remote \"{r.Path}\" in '{central.File}' is the App {target}: write it in the \"Remotes\" of the Apps that use it (\"Defaults:App\" gives it to every App, {target} included)." );
                        success = false;
                    }
                }
            }
            return success;
        }

        // OS1: a connection between two Apps has two sides. The App that a remote is must have the party that declares it as
        // a remote: the App of the remote or its tenant domain (a party of its own, in its domain). A party outside the
        // solution is not concerned.
        static bool CheckReverseRemotes( IActivityMonitor monitor,
                                         CentralConfiguration central,
                                         Dictionary<string, CentralApp> parties,
                                         Dictionary<CentralApp, string?> appDomains )
        {
            bool success = true;
            foreach( var (partyName, a) in parties )
            {
                var identity = a.Configuration.GetSection( PartyDeclaration.SectionName );
                CheckLevel( a, identity, partyName, appDomains[a], isTenant: false );
                foreach( var t in identity.GetSection( "Tenants" ).GetChildren() )
                {
                    if( t.Key.Equals( "Defaults", StringComparison.OrdinalIgnoreCase ) || t.Key.StartsWith( '$' ) ) continue;
                    // The run-time tenants of an Opened tenant template have free names: no remote can be them (a dynamic
                    // instance of a remote is named by its index, and the template owns its domain prefix).
                    if( ConfigurationTemplate.IsTemplate( t ) && t[ConfigurationTemplate.MaxInstanceCountKey] != null ) continue;
                    // The party of a tenant domain is its key.
                    CheckLevel( a, t, '$' + t.Key, TenantDomain( t, appDomains[a] ), isTenant: true );
                }
            }
            return success;

            void CheckLevel( CentralApp a, IConfigurationSection level, string partyName, string? domain, bool isTenant )
            {
                foreach( var r in ActiveRemotes( level ) )
                {
                    // An App that is a remote of itself is another error.
                    if( FindApp( r.Key, r, parties, appDomains ) is not { } target || target == a ) continue;
                    var targetDomain = appDomains[target];
                    if( ActiveRemotes( target.Configuration.GetSection( PartyDeclaration.SectionName ) ).Any( IsReverse ) ) continue;
                    var reverse = $"\"{partyName.Substring( 1 )}\"";
                    if( isTenant ) reverse += $" (\"DomainName\": \"{domain}\")";
                    monitor.Error( $"The remote \"{r.Path}\" of {a} in '{central.File}' is {target} that doesn't have the remote {reverse}: a connection between two Apps is declared on both sides." );
                    success = false;

                    bool IsReverse( IConfigurationSection o )
                        => PartyNameOf( o.Key, o ).Equals( partyName, StringComparison.OrdinalIgnoreCase )
                           && (isTenant
                                ? string.Equals( o["DomainName"] ?? DomainOf( o["FullName"] ) ?? targetDomain, domain, StringComparison.OrdinalIgnoreCase )
                                : FindApp( o.Key, o, parties, appDomains ) == a);
                }
            }

            // The remotes of a level: its "Defaults", its "$" keys and a remote that is false are not remotes.
            static IEnumerable<IConfigurationSection> ActiveRemotes( IConfigurationSection level )
                => level.GetSection( "Remotes" ).GetChildren()
                        .Where( r => !r.Key.Equals( "Defaults", StringComparison.OrdinalIgnoreCase )
                                     && !r.Key.StartsWith( '$' )
                                     && (string.IsNullOrEmpty( r.Value ) || r.Value.Equals( "true", StringComparison.OrdinalIgnoreCase )) );
        }

        // The domain of a tenant is "{the App's domain}/{key}" unless it writes it.
        static string? TenantDomain( IConfigurationSection tenant, string? appDomain )
            => tenant["DomainName"] ?? DomainOf( tenant["FullName"] ) ?? (appDomain != null ? $"{appDomain}/{tenant.Key}" : null);

        // The domain of a full name, written with or without its environment (null when there is no "$Party" part).
        static string? DomainOf( string? fullName )
        {
            if( fullName == null ) return null;
            var parts = fullName.Split( '/' );
            int iParty = Array.FindIndex( parts, p => p.StartsWith( '$' ) );
            return iParty > 0 ? string.Join( '/', parts, 0, iParty ) : null;
        }

        // The party name of a remote: its "PartyName", the party of its "FullName" or "$" and its key.
        static string PartyNameOf( string key, IConfigurationSection remote )
            => remote["PartyName"] is string p && !string.IsNullOrWhiteSpace( p )
                ? (p[0] == '$' ? p : '$' + p)
                : remote["FullName"]?.Split( '/' ).FirstOrDefault( part => part.StartsWith( '$' ) ) ?? '$' + key;

        // The App of the solution that a remote is (LK2): its party name (its "PartyName", the party of its "FullName" or
        // "$" and its key; a fleet by its pattern) is the one of an App, and it doesn't write another domain.
        static CentralApp? FindApp( string key,
                                    IConfigurationSection remote,
                                    Dictionary<string, CentralApp> parties,
                                    Dictionary<CentralApp, string?> appDomains )
        {
            if( !parties.TryGetValue( PartyNameOf( key, remote ), out var target ) ) return null;
            var written = remote["DomainName"] ?? DomainOf( remote["FullName"] );
            return written == null || written.Equals( appDomains[target], StringComparison.OrdinalIgnoreCase ) ? target : null;
        }
    }

    /// <inheritdoc />
    public bool Contribute( IActivityMonitor monitor, AppBuilderContext context )
    {
        bool success = true;
        foreach( var a in context.Apps )
        {
            // The party that the App declares, validated (a fleet App: for each of its instances). An App without its
            // "AppIdentity" section is not a party. The relative paths (StoreRootPath) are the host's: its content root
            // is its project folder.
            success &= PartyDeclaration.TryRead( monitor, a.Configuration, a.Name, a.ToString(), a.HostProjectPath, out var declaration );
            if( declaration == null ) continue;
            var section = declaration.Section;
            if( declaration.Parties.Count == 0 ) continue;
            // The first instance of a fleet: the instances share the components of their root party.
            var configuration = declaration.Parties[0].Resolution;
            // The configuration levels: the party is read at start (Init), a "$LOCK" can restrict it; the parties are
            // the anchors of the "$LOCK" and of the packages' restrictions (their values may come from the "Defaults"
            // above them).
            a.DeclareInitSection( PartyDeclaration.SectionName );
            DeclareSectionKinds( a, configuration );
            // A host built for a deployment burns the full name of its party: CK.AppHost reads its environment before
            // anything else (the .NET environment of the host follows it).
            if( context.Deployment != null && section["FullName"] != null )
            {
                a.AddLock( new ConfigurationLockEntry( section.Path, "FullName", nameof( ConfigurationLevel.Compile ) ) );
            }
            // The sets of the local parties are written with names only: the engine computes them (PartyConfigurationCheck).
            var local = section.GetSection( "Local" );
            foreach( var l in section.GetSection( "Tenants" ).GetChildren().Select( t => t.GetSection( "Local" ) ).Prepend( local ) )
            {
                foreach( var key in TypeSetConfiguration.Keys )
                {
                    if( l.TryGetSection( key ) is { } k )
                    {
                        monitor.Error( $"\"{k.Path}\": a local party has no \"{key}\". Its set is written with names only (its features, true or false): the types of {a} are its own \"Types\" and \"ExcludedTypes\"." );
                        success = false;
                    }
                }
            }
            // The Compile views of the features of every party, read along their levels.
            var views = new List<PartyCompileView>();
            foreach( var p in PartySection.GetAll( configuration ) )
            {
                var models = new Dictionary<string, object>( StringComparer.OrdinalIgnoreCase );
                success &= ReadCompileViews( monitor, a, p, models );
                views.Add( new PartyCompileView( p, models ) );
            }
            if( views[0].Models.Count > 0 ) _partyCompileModels[a] = (Dictionary<string, object>)views[0].Models;
            // The plugins build on the root party (the instances of a fleet share it: read on the App's section).
            _parties.Add( new DeclaredParty( a, configuration, local, views ) );
            AddArchitecture( a, configuration, local );
        }
        return success;
    }

    // The section of the "architecture.md" of the host: the party (its remotes and tenants, its configured features, their
    // options and compile time choices). The plugins add theirs (the clients of the party).
    void AddArchitecture( AppConfiguration a, AppIdentityResolution c, ImmutableConfigurationSection local )
    {
        var b = new System.Text.StringBuilder();
        b.Append( "- Full name: `" ).Append( c.Names.FullName ).Append( '`' ).Append( '\n' );
        if( c.Remotes.Count > 0 ) b.Append( "- Remotes: " ).Append( string.Join( ", ", c.Remotes.Select( r => $"`{r.Names.PartyName}`" ) ) ).Append( '\n' );
        if( c.Tenants.Count > 0 ) b.Append( "- Tenant domains: " ).Append( string.Join( ", ", c.Tenants.Select( t => $"`{t.Names.FullName}`" ) ) ).Append( '\n' );
        AppendComponents( b, a, local, typeof( IApplicationIdentityFeatureDriver ), "Feature", _partyCompileModels.GetValueOrDefault( a ) );
        a.AddArchitecture( $"The party '{c.Names.PartyName}'", b.ToString() );
    }

    /// <summary>
    /// Appends the configured components of a section to a section of the "architecture.md" of the host: their package,
    /// their enabled options, the Compile view of their model (its values, the defaults marked).
    /// </summary>
    /// <param name="b">The text of the architecture section.</param>
    /// <param name="a">The App.</param>
    /// <param name="section">The section of the components (a party's "Local", a client's section).</param>
    /// <param name="componentKind">The kind of the components (<see cref="IApplicationIdentityFeatureDriver"/>, the interface of the client features).</param>
    /// <param name="heading">The heading of a component ("Feature", "Client feature").</param>
    /// <param name="models">The Compile views of the models of the components (see <see cref="ReadCompileViews"/>).</param>
    public static void AppendComponents( System.Text.StringBuilder b,
                                         AppConfiguration a,
                                         ImmutableConfigurationSection section,
                                         Type componentKind,
                                         string heading,
                                         IReadOnlyDictionary<string, object>? models )
    {
        foreach( var k in section.GetChildren() )
        {
            if( TypeSetConfiguration.Keys.Contains( k.Key ) ) continue;
            var t = FindComponent( a.ConfigurableTypes, k.Key, componentKind );
            if( t == null ) continue;
            b.Append( '\n' ).Append( "### " ).Append( heading ).Append( " `" ).Append( k.Key ).Append( '`' ).Append( '\n' ).Append( '\n' );
            b.Append( "Package: `" ).Append( t.Assembly.GetName().Name ).Append( '`' );
            if( k.Value != null && bool.TryParse( k.Value, out var on ) && !on )
            {
                b.Append( " (turned off)" ).Append( '\n' );
                continue;
            }
            b.Append( '\n' );
            var options = OptionNames( a.ConfigurableTypes, t ).Where( o => k.TryGetSection( o ) is { } os && !string.Equals( os.Value, "false", StringComparison.OrdinalIgnoreCase ) ).ToList();
            if( options.Count > 0 ) b.Append( '\n' ).Append( "Options: " ).Append( string.Join( ", ", options.Select( o => $"`{o}`" ) ) ).Append( '\n' );
            if( models != null && models.TryGetValue( k.Key, out var model ) && ConfigurationModelDescription.TryGet( model.GetType(), out var description, out _ ) )
            {
                b.Append( '\n' ).Append( "Build time:" ).Append( '\n' ).Append( '\n' );
                ConfigurationModelMarkdown.AppendTable( b, description, model, k.Value == null ? k.GetChildren().Select( c => c.Key ) : [], compileView: true );
            }
        }
    }

    // The parties of the App, by their kinds: "Party" and "Local" (a local party: the root's or a tenant's), "TenantDomain",
    // "TenantTemplate", "Remote", "RemoteTemplate", "OpenedRemoteTemplate". The instances of a template are configured by
    // the template: the template is the anchor.
    static void DeclareSectionKinds( AppConfiguration a, AppIdentityResolution c )
    {
        foreach( var p in PartySection.GetAll( c ) )
        {
            if( !IsInApp( a, p.Path ) ) continue;
            var relative = p.Path[(a.Configuration.Path.Length + 1)..];
            a.DeclareSectionKinds( relative, p.Kinds, Fallbacks( a, relative ) );
        }

        // The "Defaults" of the levels above the party, the nearest first.
        static IEnumerable<string> Fallbacks( AppConfiguration a, string relative )
        {
            var parts = relative.Split( ':' );
            var result = new List<string>();
            for( int n = parts.Length - 1; n >= 0; --n )
            {
                var level = string.Join( ':', parts, 0, n );
                var defaults = level.Length == 0 ? "Defaults" : $"{level}:Defaults";
                if( a.Configuration.TryGetSection( defaults ) != null ) result.Add( defaults );
            }
            return result;
        }
    }

    // The instances of a fleet that are checked: the configured ones and, for an Opened fleet, its first dynamic one (the
    // dynamic instances differ only by their index). Null when the App is not a fleet.
    internal static IReadOnlyList<ConfigurationInstance>? CheckedInstances( ConfigurationTemplateInstances? instances )
    {
        if( instances == null ) return null;
        if( !instances.IsOpened || instances.MaxInstanceCount == instances.Count ) return instances;
        return instances.Append( instances.CreateDynamic( instances.Count + 1 ) ).ToList();
    }

    // The party name written by a party section: its "PartyName", or the party of its "FullName" (a template's name
    // has placeholders: it is not parsed as a full name).
    /// <summary>
    /// The root key of the central configuration that holds the prefix of its "Domain" that the names of the projects of
    /// the Apps leave out (see <see cref="CentralConfiguration.GlobalDomainPrefixKey"/>).
    /// </summary>
    public const string GlobalDomainPrefixKey = CentralConfiguration.GlobalDomainPrefixKey;

    // The party of an App: the last segment of its name ("Customers.$Acme" -> "$Acme").
    internal static string PartyOf( string appName ) => appName.Split( '.' )[^1];

    // The placeholder of a fleet App in its templates: its party without the '$' ("{Worker.Name}").
    internal static string PlaceholderName( string appName ) => PartyOf( appName ).TrimStart( '$' );

    // The name of an App of a central configuration is its party name ("$Front"), possibly after the segments of its
    // domain relative to the "Domain" ("Customers.$Acme": "{Domain}/Customers"). An explicit party name ("PartyName",
    // "FullName") must be its party (a fleet: "$Party-{Name}"), the domain of an explicit "FullName" must be its domain.
    // Without "Domain" and without segments, the domain of the App is the one of its "FullName" (null without it).
    static bool CheckAppName( IActivityMonitor monitor, NormalizedPath file, CentralApp a, string? domain, out string party, out string? appDomain )
    {
        var parts = a.Name.Split( '.' );
        party = parts[^1];
        var segments = string.Join( '/', parts[..^1] );
        var identity = a.Configuration.GetSection( PartyDeclaration.SectionName );
        var fullName = identity["FullName"];
        var explicitDomain = fullName != null ? string.Join( '/', fullName.Split( '/' ).TakeWhile( p => !p.StartsWith( '$' ) ) ) : null;
        appDomain = domain != null
                        ? (segments.Length == 0 ? domain : $"{domain}/{segments}")
                        : (segments.Length == 0 ? explicitDomain : segments);
        var raw = RawPartyName( identity );
        if( (explicitDomain != null && !explicitDomain.Equals( appDomain, StringComparison.OrdinalIgnoreCase ))
            || (raw != null && !raw.Equals( party, StringComparison.OrdinalIgnoreCase )
                            && !raw.StartsWith( party + "-{", StringComparison.OrdinalIgnoreCase )) )
        {
            monitor.Error( $"The \"{PartyDeclaration.SectionName}:FullName\" of {a} in '{file}' must be its party '{party}' in its domain '{appDomain}' (the name of an App is its party name, after the segments of its domain relative to the \"Domain\")." );
            return false;
        }
        return true;
    }

    internal static string? RawPartyName( IConfiguration s )
    {
        var p = s["PartyName"];
        if( !string.IsNullOrWhiteSpace( p ) ) return p[0] == '$' ? p : '$' + p;
        return s["FullName"]?.Split( '/' ).FirstOrDefault( part => part.StartsWith( '$' ) );
    }

    /// <summary>
    /// Adds the type set of a component of a party (a client: its section) to the BinPath of the App; its keys are compile
    /// time keys. The name of a set is unique in the App (the engine checks that no local party has it).
    /// </summary>
    /// <param name="monitor">The monitor that receives the errors.</param>
    /// <param name="a">The App.</param>
    /// <param name="name">The name of the set (a client name).</param>
    /// <param name="section">The section that holds the "Types" and "ExcludedTypes".</param>
    /// <param name="parent">The parent set, if any (null: the App).</param>
    /// <returns>The set, null on error.</returns>
    public static TypeSetConfiguration? AddTypeSet( IActivityMonitor monitor,
                                                    AppConfiguration a,
                                                    string name,
                                                    ImmutableConfigurationSection section,
                                                    TypeSetConfiguration? parent )
    {
        bool success = true;
        return CreateTypeSet( monitor, a, name, section, parent, ref success );
    }

    // The type set of a local party (its "Local" section) or of a component of a party: added to the BinPath of the App;
    // its keys are compile time keys.
    static TypeSetConfiguration? CreateTypeSet( IActivityMonitor monitor,
                                                AppConfiguration a,
                                                string name,
                                                ImmutableConfigurationSection s,
                                                TypeSetConfiguration? parent,
                                                ref bool success )
    {
        var set = TypeSetConfiguration.TryRead( monitor, name, s, parent );
        if( set == null )
        {
            success = false;
            return null;
        }
        foreach( var key in TypeSetConfiguration.Keys )
        {
            if( s.TryGetSection( key ) is { } list ) a.AddCompileKey( RelativePath( a, list ) );
        }
        if( a.BinPathConfiguration.FindTypeSet( name ) != null )
        {
            monitor.Error( $"The type set '{name}' is defined twice in {a}: two clients can't have the same name." );
            success = false;
            return null;
        }
        a.BinPathConfiguration.AddTypeSet( set );
        return set;
    }

    /// <summary>
    /// Gets the path of a section of an App relative to its <see cref="AppConfiguration.Configuration"/>: the prefix of the
    /// compile time keys (see <see cref="AppConfiguration.AddCompileKey(string)"/>), the path of an anchor (see
    /// <see cref="AppConfiguration.DeclareSectionKinds"/>).
    /// </summary>
    /// <param name="a">The App.</param>
    /// <param name="s">A section of the App.</param>
    /// <returns>The relative path.</returns>
    public static string RelativePath( AppConfiguration a, ImmutableConfigurationSection s )
    {
        var prefix = a.Configuration.Path + ":";
        return s.Path.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) ? s.Path[prefix.Length..] : s.Path;
    }

    // Whether a configuration path is in the configuration of an App (below its root).
    static bool IsInApp( AppConfiguration a, string path ) => path.Length > a.Configuration.Path.Length + 1
                                                               && path[a.Configuration.Path.Length] == ':'
                                                               && path.StartsWith( a.Configuration.Path, StringComparison.OrdinalIgnoreCase );

    // Reads the Compile views of the features of a party, along their levels (its section, then the "Defaults" above it,
    // as the run time reads them): the features that it has (declared by the nearest level, or opt-out and not turned
    // off) whose model has Compile values, the drivers of its side (a remote never has a LocalOnly feature nor the Local
    // side of an asymmetric one, a local party never has the Remote side). Every Compile value written at a level is
    // burnt as written, and the section of the feature at that level stays declared in the projection (written true when
    // all its keys are burnt).
    static bool ReadCompileViews( IActivityMonitor monitor, AppConfiguration a, PartySection party, Dictionary<string, object> models )
    {
        bool success = true;
        foreach( var t in a.ConfigurableTypes )
        {
            if( !t.IsClass || t.IsAbstract || !typeof( IApplicationIdentityFeatureDriver ).IsAssignableFrom( t ) ) continue;
            var attr = t.GetCustomAttributes( inherit: false ).OfType<PartyFeatureAttribute>().FirstOrDefault();
            var key = t.GetCustomAttributes( inherit: false ).OfType<IConfigurableTypeAttribute>().FirstOrDefault()?.Name;
            if( attr == null || key == null ) continue;
            if( party.IsLocal ? attr.Side == FeatureSide.Remote : (attr.Side == FeatureSide.Local || attr.LocalOnly) ) continue;
            if( !PartyComponentAnalysis.TryGetModelType( monitor, t, out var modelType ) )
            {
                success = false;
                continue;
            }
            if( modelType == null ) continue;
            if( !ConfigurationModelDescription.TryGet( modelType, out var description, out var error ) )
            {
                monitor.Error( $"Invalid configuration model of '{t.ToCSharpName()}'. {error}" );
                success = false;
                continue;
            }
            // Nothing for the build in a model without Compile value.
            if( !HasCompileValue( description, [] ) ) continue;
            // A feature is declared by true or by its section (false turns it off), at the nearest level.
            var declaration = party.Features.GetDeclaration( key );
            if( declaration != null && declaration.Value != null && !declaration.GetChildren().Any() )
            {
                if( !bool.TryParse( declaration.Value, out var declared ) )
                {
                    monitor.Error( $"Invalid \"{declaration.Path}\" = '{declaration.Value}': a feature is declared by true or by its section (false turns off a feature that is there by default)." );
                    success = false;
                    continue;
                }
                if( !declared ) continue;
            }
            else if( declaration == null && !attr.OptOut ) continue;
            var model = party.Features.ReadModel( monitor, description, key, OptionNames( a.ConfigurableTypes, t ), lenient: false, compileView: true );
            if( model == null )
            {
                success = false;
                continue;
            }
            models[key] = model;
            foreach( var level in party.Features.GetLevels( key ) )
            {
                if( level == null || !IsInApp( a, level.Path ) ) continue;
                BurnCompileValues( a, description, level );
                a.AddDeclarationKey( RelativePath( a, level ) );
            }
        }
        return success;
    }

    // The Compile keys written in a section (a nested model is entered for its own Compile keys).
    static void BurnCompileValues( AppConfiguration a, ConfigurationModelDescription d, ImmutableConfigurationSection s )
    {
        foreach( var p in d.Properties )
        {
            if( s.TryGetSection( p.Name ) is not { } v ) continue;
            if( p.Level == ConfigurationLevel.Compile ) a.AddCompileValue( RelativePath( a, v ) );
            else if( p.Kind == ConfigurationPropertyKind.Model && p.Model != null ) BurnCompileValues( a, p.Model, v );
        }
    }

    static bool HasCompileValue( ConfigurationModelDescription d, HashSet<Type> visited )
    {
        if( !visited.Add( d.ModelType ) ) return false;
        return d.Properties.Any( p => p.Level == ConfigurationLevel.Compile
                                      || (p.Kind == ConfigurationPropertyKind.Model && p.Model != null && HasCompileValue( p.Model, visited )) );
    }

    /// <summary>
    /// Reads the Compile views of the models of the components declared in a section (a client's section for the client
    /// features): the component is found by its name among the configurable types of the App, a model without Compile
    /// value is skipped. Its options are reserved; its Compile keys are burnt, and the section of the component stays
    /// declared in the projection (written true when all its keys are burnt). The features of the parties are read along
    /// their levels by the contributor (see <see cref="DeclaredParty.CompileViews"/>).
    /// </summary>
    /// <param name="monitor">The monitor that receives the errors.</param>
    /// <param name="a">The App.</param>
    /// <param name="section">The section of the components.</param>
    /// <param name="componentKind">The kind of the components (the interface of the client features).</param>
    /// <param name="models">Collects the Compile views by component name.</param>
    /// <returns>True on success, false on error.</returns>
    public static bool ReadCompileViews( IActivityMonitor monitor,
                                         AppConfiguration a,
                                         ImmutableConfigurationSection section,
                                         Type componentKind,
                                         Dictionary<string, object> models )
    {
        bool success = true;
        foreach( var k in section.GetChildren() )
        {
            if( TypeSetConfiguration.Keys.Contains( k.Key ) ) continue;
            var t = FindComponent( a.ConfigurableTypes, k.Key, componentKind );
            if( t == null ) continue;
            if( !PartyComponentAnalysis.TryGetModelType( monitor, t, out var modelType ) )
            {
                success = false;
                continue;
            }
            if( modelType == null ) continue;
            // A feature is declared by true or by its section (false turns it off).
            if( k.Value != null )
            {
                if( !bool.TryParse( k.Value, out var declared ) )
                {
                    monitor.Error( $"Invalid \"{k.Path}\" = '{k.Value}': a feature is declared by true or by its section (false turns off a feature that is there by default)." );
                    success = false;
                }
                if( !declared ) continue;
            }
            if( !ConfigurationModelDescription.TryGet( modelType, out var description, out var error ) )
            {
                monitor.Error( $"Invalid configuration model of '{t.ToCSharpName()}'. {error}" );
                success = false;
                continue;
            }
            // Nothing for the build in a model without Compile value.
            if( !HasCompileValue( description, [] ) ) continue;
            var collector = new UserMessageCollector( new CurrentCultureInfo( new TranslationService(), NormalizedCultureInfo.CodeDefault ) );
            var model = ConfigurationModelReader.TryRead( description,
                                                          [k.Value == null ? k : null],
                                                          k.Path,
                                                          collector,
                                                          OptionNames( a.ConfigurableTypes, t ),
                                                          compileView: true );
            collector.DumpLogs( monitor );
            if( model == null )
            {
                success = false;
                continue;
            }
            models[k.Key] = model;
            if( k.Value == null ) BurnCompileValues( a, description, k );
            a.AddDeclarationKey( RelativePath( a, k ) );
        }
        return success;
    }

    // A party component of a kind (a feature driver, a client feature), by its configuration name.
    static Type? FindComponent( IReadOnlyCollection<Type> types, string name, Type componentKind )
            => types.FirstOrDefault( t => t.IsClass
                                          && !t.IsAbstract
                                          && typeof( IPartyComponent ).IsAssignableFrom( t )
                                          && componentKind.IsAssignableFrom( t )
                                          && string.Equals( t.GetCustomAttributes( inherit: false ).OfType<IConfigurableTypeAttribute>().FirstOrDefault()?.Name,
                                                            name,
                                                            StringComparison.OrdinalIgnoreCase ) );

    // The names of the options of an owner (an option of a base owner applies to it).
    static IEnumerable<string> OptionNames( IReadOnlyCollection<Type> types, Type owner )
            => types.Where( o => o.GetInterfaces().Any( i => i.IsGenericType
                                                             && i.GetGenericTypeDefinition() == typeof( IPartyComponentOption<> )
                                                             && i.GetGenericArguments()[0].IsAssignableFrom( owner ) ) )
                    .Select( o => o.GetCustomAttributes( inherit: false ).OfType<IPartyComponentOptionAttribute>().FirstOrDefault()?.Name )
                    .Where( n => n != null )
                    .Select( n => n! );

    /// <summary>
    /// Resolves the sections of an option (<see cref="IPartyComponentOption{TOwner}"/>): the section of the option in the
    /// one of each concrete owner of the App ("HttpEndpoint:ForwardedHeaders"), relative to a party for the options of
    /// a feature, to a client for the options of a client feature. The features and the client features are their
    /// configurable name (null: the default).
    /// </summary>
    /// <param name="configurableType">The configurable type.</param>
    /// <param name="appTypes">The configurable types of the App.</param>
    /// <returns>The sections of an option, null for another type.</returns>
    public IEnumerable<string>? ResolveSections( Type configurableType, IReadOnlyCollection<Type> appTypes )
    {
        var owner = configurableType.GetInterfaces()
                                    .Where( i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof( IPartyComponentOption<> ) )
                                    .Select( i => i.GetGenericArguments()[0] )
                                    .FirstOrDefault();
        if( owner == null ) return null;
        var name = configurableType.GetCustomAttributes( inherit: false ).OfType<IPartyComponentOptionAttribute>().FirstOrDefault()?.Name;
        if( name == null ) return null;
        // An option of a base owner applies to every concrete owner.
        return appTypes.Where( t => t.IsClass && !t.IsAbstract && owner.IsAssignableFrom( t ) )
                       .Select( t => t.GetCustomAttributes( inherit: false ).OfType<IConfigurableTypeAttribute>().FirstOrDefault()?.Name )
                       .Where( n => n != null )
                       .Select( n => $"{n}:{name}" )
                       .Distinct( StringComparer.OrdinalIgnoreCase )
                       .ToList();
    }

    /// <summary>
    /// Gets the section kinds that this contributor declares (see <see cref="DeclareSectionKinds"/>): "Party" and "Local"
    /// (a local party: the root's or a tenant's), "TenantDomain", "TenantTemplate", "Remote", "RemoteTemplate" and
    /// "OpenedRemoteTemplate".
    /// </summary>
    public IEnumerable<string> SectionKinds => _sectionKinds;

    static readonly string[] _sectionKinds = ["Party", "Local", "TenantDomain", "TenantTemplate", "Remote", "RemoteTemplate", "OpenedRemoteTemplate"];

    /// <summary>
    /// Resolves the configuration model of a feature driver or of one of its options (see
    /// <see cref="PartyComponentAnalysis.TryGetModelType"/>) and the section kind where it is read, the kind of the slots
    /// that its attribute declares (<see cref="IConfigurableTypeAttribute.ParentSectionKind"/>): a symmetric feature in
    /// every "Party", the Local side of an asymmetric feature and a LocalOnly feature in the "Local" parties, the Remote
    /// side in the "Remote" ones, an option where its owner is. The builder declares its secrets and its values per
    /// deployment there. The other party components are the plugins' (the client features).
    /// </summary>
    /// <param name="configurableType">The configurable type.</param>
    /// <returns>The model and the kind of its anchors, null for a type without model or that is not a feature driver or one of its options.</returns>
    public (Type Model, string Kind)? ResolveModel( Type configurableType )
    {
        var kind = KindOf( configurableType );
        if( kind == null ) return null;
        Type? model = null;
        if( typeof( IApplicationIdentityFeatureDriver ).IsAssignableFrom( configurableType ) )
        {
            for( var b = configurableType.BaseType; b != null && model == null; b = b.BaseType )
            {
                if( b.IsGenericType
                    && (b.GetGenericTypeDefinition() == typeof( ApplicationIdentityFeatureDriver<> )
                        || b.GetGenericTypeDefinition() == typeof( ApplicationIdentityStaticFeatureDriver<> )) )
                {
                    model = b.GetGenericArguments()[0];
                }
            }
        }
        // An invalid declaration is the engine's error (PartyComponentAnalysis.TryGetModelType).
        else if( !ConfigurationOwner.TryGet( configurableType, out model, out _ ) ) return null;
        return model != null ? (model, kind) : null;

        static string? KindOf( Type t )
        {
            var owner = t.GetInterfaces()
                         .Where( i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof( IPartyComponentOption<> ) )
                         .Select( i => i.GetGenericArguments()[0] )
                         .FirstOrDefault();
            if( owner != null ) return KindOf( owner );
            if( !typeof( IApplicationIdentityFeatureDriver ).IsAssignableFrom( t ) ) return null;
            // The kind of the slots that its attribute declares ([PartyFeature]). A base driver without attribute: every party.
            return t.GetCustomAttributes( inherit: false ).OfType<IConfigurableTypeAttribute>().FirstOrDefault()?.ParentSectionKind ?? "Party";
        }
    }
}
