using CK.AppIdentity;
using CK.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;

[assembly: CK.Setup.AppBuilderContributor( typeof( CK.Setup.AppIdentityAppBuilderContributor ) )]
// The root keys of the central configuration that the contributor reads (see ProjectFromCentral): the address of a link
// is the one of a deployment, each one writes its own.
// ("Domain" and "GlobalDomainPrefix" are keys of the central configuration itself: the domain of the solution.)
[assembly: CentralConfigurationKey( "Environment" )]
[assembly: CentralConfigurationKey( "Links", PerDeployment = ["[*]:Link:Address"] )]

namespace CK.Setup;

/// <summary>
/// Reads the party of each App of the builder ("ckonf.json"): its <c>"AppIdentity"</c> section (the one of the host's
/// "appsettings.json": the <see cref="AppIdentityConfiguration"/>), validated at build time as the run time resolves it
/// (an invalid configuration is a build error).
/// <list type="bullet">
///   <item>Each local party (the root, the tenant domains) and each client declared by the root party
///   ("Local:PartyClient:{Name}", read by its model <see cref="PartyClientConfiguration"/>) has its type set (<see cref="TypeSetConfiguration"/> of the App's BinPath): the
///   "Types" and "ExcludedTypes" of its section ("AppIdentity:Local" for a party), compile time keys. A party's set is named after
///   the party ("$Front"), a client's after the client ("MiniApp"). The exclusions of a party apply to its clients.</item>
///   <item>The other keys of a client are its features ("NgApp", "Hosting"...). Its build feature ("NgApp") is handled by
///   the contributor of its package (<see cref="DeclaredClient.SetHandled(string)"/>): a client that no contributor builds
///   is an error.</item>
///   <item>The model of a feature (see <see cref="PartyComponentAnalysis.TryGetModelType"/>, the feature found by its
///   name among the <see cref="AppConfiguration.ConfigurableTypes"/>) that has <see cref="ConfigurationLevel.Compile"/>
///   values is read from its section, its options reserved: its Compile view (what the build sees, see
///   <c>ConfigurationModelReader.TryReadCompileView</c>). Its Compile keys are burnt
///   (<see cref="AppConfiguration.AddCompileValue(string)"/>): the run time reads them from the generated code. The
///   contributors receive the Compile view (<see cref="DeclaredClient.GetCompileView{TModel}(string)"/>,
///   <see cref="GetPartyCompileView{TModel}(AppConfiguration, string)"/>) and never read the section.</item>
/// </list>
/// </summary>
public sealed class AppIdentityAppBuilderContributor : IAppBuilderContributor
{
    readonly List<DeclaredClient> _clients = new();
    // The Compile views of the models of the party features of the root party of each App, by feature name.
    readonly Dictionary<AppConfiguration, Dictionary<string, object>> _partyCompileModels = new();

    /// <summary>
    /// A client declared by the root party of an App.
    /// </summary>
    public sealed class DeclaredClient
    {
        internal readonly Dictionary<string, object> _compileModels;
        string? _buildFeature;

        internal DeclaredClient( AppConfiguration app, string name, ClientConfiguration model, TypeSetConfiguration typeSet )
        {
            App = app;
            Name = name;
            Model = model;
            // The owner of the slots of an entry is its own section.
            Configuration = model.Features.Owner!;
            TypeSet = typeSet;
            _compileModels = new Dictionary<string, object>( StringComparer.OrdinalIgnoreCase );
        }

        /// <summary>
        /// Gets the Compile view of the model of a feature of this client (read from its section: its
        /// <see cref="ConfigurationLevel.Compile"/> values, the others at their defaults): null when the client doesn't
        /// have the feature, or when its model has no Compile value.
        /// </summary>
        /// <typeparam name="TModel">The model type (or one of its base types).</typeparam>
        /// <param name="featureName">The feature name ("TypeScript").</param>
        /// <returns>The model or null.</returns>
        public TModel? GetCompileView<TModel>( string featureName ) where TModel : class => _compileModels.GetValueOrDefault( featureName ) as TModel;

        /// <summary>
        /// Gets whether a feature of this client enables an option: the feature is declared (true or its section) and the
        /// option is declared in its section (true or its section), or is there by default (an opt-out option) unless it
        /// is turned off (false). The run time selects the options
        /// (their requirements are checked then): this is what the configuration says.
        /// </summary>
        /// <param name="featureName">The feature name ("NgApp").</param>
        /// <param name="optionType">The option type (its <see cref="IPartyComponentOptionAttribute"/> gives its name and whether it is opt-out).</param>
        /// <returns>True when the configuration enables the option.</returns>
        public bool IsOptionEnabled( string featureName, Type optionType )
        {
            Throw.CheckNotNullArgument( optionType );
            var attr = optionType.GetCustomAttributes( inherit: false ).OfType<IPartyComponentOptionAttribute>().FirstOrDefault();
            Throw.CheckArgument( "The type must be a party component option.", attr != null );
            if( Model.Features.TryGetSlot( featureName ) is not { } feature || IsFalse( feature ) ) return false;
            var option = feature.TryGetSection( attr.Name );
            if( option == null ) return attr.OptOut;
            return !IsFalse( option );

            static bool IsFalse( ImmutableConfigurationSection s ) => string.Equals( s.Value, "false", StringComparison.OrdinalIgnoreCase );
        }

        /// <summary>
        /// Gets the App whose root party declares this client.
        /// </summary>
        public AppConfiguration App { get; }

        /// <summary>
        /// Gets the client name: its key in "AppIdentity:Local:PartyClient".
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// Gets the model of this client: an entry of the <see cref="PartyClientConfiguration"/> of the root party.
        /// </summary>
        public ClientConfiguration Model { get; }

        /// <summary>
        /// Gets the section of this client ("AppIdentity:Local:PartyClient:{Name}" of the App): the owner of the slots of
        /// its <see cref="Model"/>.
        /// </summary>
        public ImmutableConfigurationSection Configuration { get; }

        /// <summary>
        /// Gets the sections of the features of this client by their name (case insensitive): the slots of its
        /// <see cref="Model"/> (the keys of its section but its type set, "Types" and "ExcludedTypes").
        /// </summary>
        public ConfigurationSlots Features => Model.Features;

        /// <summary>
        /// Gets the type set of this client (in the BinPath of its App): its "Types" and "ExcludedTypes", with the exclusions
        /// of its party.
        /// </summary>
        public TypeSetConfiguration TypeSet { get; }

        /// <summary>
        /// Gets the path of this client's section relative to its <see cref="AppConfiguration.Configuration"/>: the prefix
        /// of the compile time keys of the client (see <see cref="AppConfiguration.AddCompileKey(string)"/>).
        /// </summary>
        public string RelativePath => $"{PartyDeclaration.SectionName}:Local:{PartyClientConfiguration.FeatureName}:{Name}";

        /// <summary>
        /// Gets the name of the build feature of this client, once a contributor handled it.
        /// </summary>
        public string? BuildFeature => _buildFeature;

        /// <summary>
        /// Gets whether a contributor handled this client (its build feature).
        /// </summary>
        public bool IsHandled => _buildFeature != null;

        /// <summary>
        /// Called by the contributor that builds this client with its build feature ("NgApp" for instance). A client has
        /// one build feature: a second one is an error.
        /// </summary>
        /// <param name="buildFeature">The build feature.</param>
        /// <returns>True on success, false if another build feature handled this client.</returns>
        public bool SetHandled( string buildFeature )
        {
            Throw.CheckNotNullOrWhiteSpaceArgument( buildFeature );
            if( _buildFeature != null && !StringComparer.OrdinalIgnoreCase.Equals( _buildFeature, buildFeature ) ) return false;
            _buildFeature = buildFeature;
            return true;
        }

        /// <inheritdoc />
        public override string ToString() => $"client '{Name}' of {App}";
    }

    /// <summary>
    /// Gets the clients declared by the root party of each App.
    /// </summary>
    public IReadOnlyList<DeclaredClient> Clients => _clients;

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
    /// solution (<see cref="CentralConfiguration.Domain"/>) and handles two root keys:
    /// <list type="bullet">
    ///   <item>"Environment" (defaults to "#Dev"): the "AppIdentity:FullName" of an App that doesn't write it is
    ///   "{Domain}/{Party}/{Environment}". The name of an App is its party name ("$Front"), possibly after the segments
    ///   of its domain relative to the domain of the solution ("Customers.$Acme" is "{Domain}/Customers/$Acme").</item>
    ///   <item>"Links": the directed links between the parties, <c>{ "From": "$X", "To": "$Y", "Link": { ... } }</c>:
    ///   "Link" is the remote entry of X for Y, its "AppIdentity:Remotes:Y" (the key of a remote is its party name). A link
    ///   without its reverse is valid; a remote both linked and in the "Remotes" of the App is an error. The "Address" of a
    ///   link is a value per deployment (see <see cref="CentralDeployment"/>).</item>
    /// </list>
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
        var links = ReadLinks( monitor, context.Central, parties, ref success );
        success &= CheckTenantTemplates( monitor, context.Central, domain, appDomains );
        if( !success ) return false;
        foreach( var a in context.Apps )
        {
            var partyName = parties.First( kv => kv.Value == a.App ).Key;
            var outgoing = links.Where( l => l.From.Equals( partyName, StringComparison.OrdinalIgnoreCase ) ).ToList();
            bool needsFullName = appDomains[a.App] is string && a.App.Configuration[$"{PartyDeclaration.SectionName}:FullName"] == null;
            if( !needsFullName && outgoing.Count == 0 ) continue;
            if( !TryGetObject( monitor, file, a.App, a.Node, PartyDeclaration.SectionName, out var identity ) )
            {
                success = false;
                continue;
            }
            if( needsFullName ) identity.Insert( 0, "FullName", $"{appDomains[a.App]}/{partyName}/{environment}" );
            if( outgoing.Count == 0 ) continue;
            if( !TryGetObject( monitor, file, a.App, identity, "Remotes", out var remotes ) )
            {
                success = false;
                continue;
            }
            foreach( var l in outgoing )
            {
                // The key of a remote is its party name, without '$' (a fleet: its pattern, "Trolley-{Name}").
                var remoteKey = l.To.Substring( 1 );
                if( remotes.Any( r => r.Key.Equals( remoteKey, StringComparison.OrdinalIgnoreCase ) ) )
                {
                    monitor.Error( $"The remote '{l.To}' of {a.App} is linked (\"Links\" from '{l.From}' to '{l.To}') and in its \"{PartyDeclaration.SectionName}:Remotes\": in '{file}', it must be one or the other." );
                    success = false;
                    continue;
                }
                var entry = new JsonObject();
                // A link to a fleet is a remote template: one remote per instance of the fleet.
                var target = parties[l.To].Configuration;
                if( target[ConfigurationTemplate.InstanceCountKey] is string count )
                {
                    entry[ConfigurationTemplate.InstanceCountKey] = int.Parse( count, System.Globalization.CultureInfo.InvariantCulture );
                }
                else if( target.TryGetSection( ConfigurationTemplate.InstancesKey ) is { } names )
                {
                    entry[ConfigurationTemplate.InstancesKey] = new JsonArray( names.GetChildren().Select( n => (JsonNode?)JsonValue.Create( n.Value ) ).ToArray() );
                }
                // A link to an Opened fleet is an Opened remote template: its dynamic instances are accepted (by approval).
                if( target[ConfigurationTemplate.MaxInstanceCountKey] is string max )
                {
                    entry[ConfigurationTemplate.MaxInstanceCountKey] = int.Parse( max, System.Globalization.CultureInfo.InvariantCulture );
                }
                if( l.Link != null )
                {
                    foreach( var (key, value) in l.Link ) entry[key] = value?.DeepClone();
                }
                remotes.Add( remoteKey, entry );
            }
        }
        return success;

        // The object at a key of a node, created when it is missing.
        static bool TryGetObject( IActivityMonitor monitor, NormalizedPath file, CentralApp app, JsonObject node, string key, out JsonObject o )
        {
            if( node[key] is JsonObject existing )
            {
                o = existing;
                return true;
            }
            o = null!;
            if( node.ContainsKey( key ) )
            {
                monitor.Error( $"\"{key}\" of {app} in '{file}' must be an object." );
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
                    // The domain of a tenant is "{the App's domain}/{key}" unless it writes it.
                    var d = t["DomainName"] ?? DomainOf( t["FullName"] ) ?? (appDomain != null ? $"{appDomain}/{t.Key}" : null);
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

        // The domain of a full name, written with or without its environment (null when there is no "$Party" part).
        static string? DomainOf( string? fullName )
        {
            if( fullName == null ) return null;
            var parts = fullName.Split( '/' );
            int iParty = Array.FindIndex( parts, p => p.StartsWith( '$' ) );
            return iParty > 0 ? string.Join( '/', parts, 0, iParty ) : null;
        }

        static List<(string From, string To, JsonObject? Link)> ReadLinks( IActivityMonitor monitor,
                                                                           CentralConfiguration central,
                                                                           Dictionary<string, CentralApp> parties,
                                                                           ref bool success )
        {
            var result = new List<(string From, string To, JsonObject? Link)>();
            var file = central.File;
            var json = central.GetJson( "Links" );
            if( json == null ) return result;
            if( json is not JsonArray links )
            {
                monitor.Error( $"\"Links\" in '{file}' must be an array of {{ \"From\": \"$X\", \"To\": \"$Y\", \"Link\": {{ ... }} }}." );
                success = false;
                return result;
            }
            for( int i = 0; i < links.Count; ++i )
            {
                var path = $"Links:{i}";
                if( links[i] is not JsonObject l )
                {
                    monitor.Error( $"\"{path}\" in '{file}' must be an object: {{ \"From\": \"$X\", \"To\": \"$Y\", \"Link\": {{ ... }} }}." );
                    success = false;
                    continue;
                }
                bool ok = true;
                foreach( var (key, _) in l )
                {
                    if( !(key.Equals( "From", StringComparison.OrdinalIgnoreCase )
                          || key.Equals( "To", StringComparison.OrdinalIgnoreCase )
                          || key.Equals( "Link", StringComparison.OrdinalIgnoreCase )) )
                    {
                        monitor.Error( $"Unknown key \"{path}:{key}\" in '{file}': a link has \"From\", \"To\" and \"Link\" (the remote entry of From for To)." );
                        ok = false;
                    }
                }
                var from = ReadParty( monitor, file, path, l, "From", parties, ref ok );
                var to = ReadParty( monitor, file, path, l, "To", parties, ref ok );
                JsonObject? link = null;
                var linkNode = l["Link"];
                if( linkNode != null )
                {
                    link = linkNode as JsonObject;
                    if( link == null )
                    {
                        monitor.Error( $"\"{path}:Link\" in '{file}' must be an object: the remote entry of From for To." );
                        ok = false;
                    }
                    else if( link.ContainsKey( "PartyName" ) )
                    {
                        monitor.Error( $"\"{path}:Link\" in '{file}' can't have a \"PartyName\": it is the party \"To\"." );
                        ok = false;
                    }
                }
                if( !ok )
                {
                    success = false;
                    continue;
                }
                if( from!.Equals( to, StringComparison.OrdinalIgnoreCase ) )
                {
                    monitor.Error( $"The link \"{path}\" in '{file}' links '{from}' to itself." );
                    success = false;
                    continue;
                }
                if( result.Any( r => r.From.Equals( from, StringComparison.OrdinalIgnoreCase ) && r.To.Equals( to, StringComparison.OrdinalIgnoreCase ) ) )
                {
                    monitor.Error( $"The link from '{from}' to '{to}' is defined twice in '{file}'." );
                    success = false;
                    continue;
                }
                result.Add( (from, to!, link) );
            }
            return result;
        }

        static string? ReadParty( IActivityMonitor monitor,
                                  NormalizedPath file,
                                  string path,
                                  JsonObject link,
                                  string key,
                                  Dictionary<string, CentralApp> parties,
                                  ref bool ok )
        {
            var name = link[key] is JsonValue v && v.TryGetValue<string>( out var s ) ? s : null;
            // The party of a fleet is its pattern ("$Trolley-{Name}").
            if( name == null || !name.StartsWith( '$' ) || !(CoreApplicationIdentity.IsValidPartyName( name ) || parties.ContainsKey( name )) )
            {
                monitor.Error( $"Invalid \"{path}:{key}\" in '{file}': a party name (\"$Name\") is expected." );
                ok = false;
                return null;
            }
            if( !parties.ContainsKey( name ) )
            {
                monitor.Error( $"The party '{name}' of \"{path}:{key}\" in '{file}' is not a party of the central configuration (its parties are: '{parties.Keys.Order().Concatenate( "', '" )}')." );
                ok = false;
                return null;
            }
            // The name as the party is named.
            return parties.Keys.First( k => k.Equals( name, StringComparison.OrdinalIgnoreCase ) );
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
            var rootSetName = declaration.RootSetName;
            if( declaration.Parties.Count == 0 ) continue;
            // The first instance of a fleet: the instances share the type sets.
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
            // The type sets of the local parties (the ones of the first instance: the instances share them).
            var local = section.GetSection( "Local" );
            var root = CreateTypeSet( monitor, a, rootSetName ?? configuration.Names.PartyName, local, null, ref success );
            foreach( var t in section.GetSection( "Tenants" ).GetChildren() )
            {
                // The instances of a tenant template share the set of the template, named by its unresolved party name
                // (the key of a tenant domain is its party name).
                CreateTypeSet( monitor, a, '$' + t.Key, t.GetSection( "Local" ), null, ref success );
            }
            // The Compile views of the models of the party features of the root party.
            {
                var models = new Dictionary<string, object>( StringComparer.OrdinalIgnoreCase );
                ReadCompileModels( monitor, a, local, isClient: false, models, ref success );
                if( models.Count > 0 ) _partyCompileModels[a] = models;
            }
            // The clients of the root party: read by their model, as the run time reads them (the instances of a fleet
            // share them: read on the App's section).
            if( !PartyDeclaration.TryReadClients( monitor, local, out var clients ) )
            {
                success = false;
            }
            else if( clients != null && root != null )
            {
                foreach( var (name, model) in clients.Clients )
                {
                    var c = model.Features.Owner!;
                    var set = CreateTypeSet( monitor, a, name, c, root, ref success );
                    if( set != null )
                    {
                        var client = new DeclaredClient( a, name, model, set );
                        ReadCompileModels( monitor, a, c, isClient: true, client._compileModels, ref success );
                        _clients.Add( client );
                    }
                    // A client is the anchor of the restrictions of the client features and their options.
                    a.DeclareSectionKinds( RelativePath( a, c ), ["Client"] );
                }
            }
            AddArchitecture( a, configuration, local );
        }
        return success;
    }

    // The sections of the "architecture.md" of the host: the party (its remotes and tenants, its configured features, their
    // options and compile time choices), then each of its clients (its type set, its features).
    void AddArchitecture( AppConfiguration a, AppIdentityResolution c, ImmutableConfigurationSection local )
    {
        var b = new System.Text.StringBuilder();
        b.Append( "- Full name: `" ).Append( c.Names.FullName ).Append( '`' ).Append( '\n' );
        if( c.Remotes.Count > 0 ) b.Append( "- Remotes: " ).Append( string.Join( ", ", c.Remotes.Select( r => $"`{r.Names.PartyName}`" ) ) ).Append( '\n' );
        if( c.Tenants.Count > 0 ) b.Append( "- Tenant domains: " ).Append( string.Join( ", ", c.Tenants.Select( t => $"`{t.Names.FullName}`" ) ) ).Append( '\n' );
        AppendComponents( b, a, local, isClient: false, _partyCompileModels.GetValueOrDefault( a ) );
        a.AddArchitecture( $"The party '{c.Names.PartyName}'", b.ToString() );
        foreach( var client in _clients.Where( x => x.App == a ) )
        {
            b.Clear();
            foreach( var key in TypeSetConfiguration.Keys )
            {
                if( client.Configuration.TryGetSection( key ) is not { } list ) continue;
                var items = list.Value != null ? [list.Value] : list.GetChildren().Select( i => i.Value ).Where( v => v != null ).ToList();
                b.Append( "- " ).Append( key ).Append( ": " ).Append( items.Count == 0 ? "*(none)*" : string.Join( ", ", items.Select( i => $"`{i}`" ) ) ).Append( '\n' );
            }
            AppendComponents( b, a, client.Configuration, isClient: true, client._compileModels );
            a.AddArchitecture( $"The client '{client.Name}' of '{c.Names.PartyName}'", b.ToString() );
        }

        // The configured features of a section: their package, their enabled options, the Compile view of their model (its
        // values, the defaults marked).
        static void AppendComponents( System.Text.StringBuilder b,
                                      AppConfiguration a,
                                      ImmutableConfigurationSection section,
                                      bool isClient,
                                      IReadOnlyDictionary<string, object>? models )
        {
            foreach( var k in section.GetChildren() )
            {
                if( TypeSetConfiguration.Keys.Contains( k.Key ) ) continue;
                var t = FindComponent( a.ConfigurableTypes, k.Key, isClient );
                if( t == null ) continue;
                b.Append( '\n' ).Append( "### " ).Append( isClient ? "Client feature" : "Feature" ).Append( " `" ).Append( k.Key ).Append( '`' ).Append( '\n' ).Append( '\n' );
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
    }

    // The parties of the App, by their kinds: "Party" and "Local" (a local party: the root's or a tenant's), "TenantDomain",
    // "TenantTemplate", "Remote", "RemoteTemplate", "OpenedRemoteTemplate". The instances of a template are configured by
    // the template: the template is the anchor.
    static void DeclareSectionKinds( AppConfiguration a, AppIdentityResolution c )
    {
        Declare( a, c.Local.Anchor.Path, "Party", "Local" );
        DeclareRemotes( a, c.Remotes, c.RemoteTemplates );
        foreach( var t in c.Tenants )
        {
            if( t.Template != null )
            {
                Declare( a, t.Template.Configuration.Local.Features.Owner?.Path, "Party", "Local", "TenantDomain", "TenantTemplate" );
            }
            else
            {
                Declare( a, t.Local.Anchor.Path, "Party", "Local", "TenantDomain" );
            }
            DeclareRemotes( a, t.Remotes, t.RemoteTemplates );
        }
        foreach( var t in c.TenantTemplates )
        {
            Declare( a, t.Configuration.Local.Features.Owner?.Path, "Party", "Local", "TenantDomain", "TenantTemplate" );
        }

        static void DeclareRemotes( AppConfiguration a, IEnumerable<ResolvedRemote> remotes, IEnumerable<RemotePartyTemplate> opened )
        {
            foreach( var r in remotes )
            {
                if( r.Template == null ) Declare( a, r.Anchor.Path, "Party", "Remote" );
                else if( r.Template.Instances.IsOpened ) Declare( a, r.Template.Configuration.Features.Owner?.Path, "Party", "Remote", "RemoteTemplate", "OpenedRemoteTemplate" );
                else Declare( a, r.Template.Configuration.Features.Owner?.Path, "Party", "Remote", "RemoteTemplate" );
            }
            foreach( var t in opened )
            {
                Declare( a, t.Configuration.Features.Owner?.Path, "Party", "Remote", "RemoteTemplate", "OpenedRemoteTemplate" );
            }
        }

        static void Declare( AppConfiguration a, string? path, params string[] kinds )
        {
            var prefix = a.Configuration.Path + ":";
            if( path == null || !path.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) ) return;
            var relative = path[prefix.Length..];
            a.DeclareSectionKinds( relative, kinds, Fallbacks( a, relative ) );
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

    // The type set of a local party (its "Local" section) or of a client (its section, the set of its party as parent):
    // added to the BinPath of the App; its keys are compile time keys.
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
            monitor.Error( $"The type set '{name}' is defined twice in {a}: a client can't have the name of a party." );
            success = false;
            return null;
        }
        a.BinPathConfiguration.AddTypeSet( set );
        return set;
    }

    static string RelativePath( AppConfiguration a, ImmutableConfigurationSection s )
    {
        var prefix = a.Configuration.Path + ":";
        return s.Path.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) ? s.Path[prefix.Length..] : s.Path;
    }

    // Reads the Compile views of the models of the features declared in a section (a client's section for the client
    // features, a party's "Local" for the party features): the feature is found by its name among the configurable types
    // of the App, a model without Compile value is skipped. Its options are reserved; its Compile keys are burnt, and the
    // section of the feature stays declared in the projection (written true when all its keys are burnt).
    static void ReadCompileModels( IActivityMonitor monitor,
                                   AppConfiguration a,
                                   ImmutableConfigurationSection section,
                                   bool isClient,
                                   Dictionary<string, object> models,
                                   ref bool success )
    {
        foreach( var k in section.GetChildren() )
        {
            if( TypeSetConfiguration.Keys.Contains( k.Key ) ) continue;
            var t = FindComponent( a.ConfigurableTypes, k.Key, isClient );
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

        // The Compile keys written in the section (a nested model is entered for its own Compile keys).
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
    }

    // A client feature (a party component that is not a feature driver) or a feature driver, by its configuration name.
    static Type? FindComponent( IReadOnlyCollection<Type> types, string name, bool isClient )
            => types.FirstOrDefault( t => t.IsClass
                                          && !t.IsAbstract
                                          && typeof( IPartyComponent ).IsAssignableFrom( t )
                                          && typeof( IApplicationIdentityFeatureDriver ).IsAssignableFrom( t ) != isClient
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
    /// (a local party: the root's or a tenant's), "TenantDomain", "TenantTemplate", "Remote", "RemoteTemplate",
    /// "OpenedRemoteTemplate" and "Client" (the clients of the root party).
    /// </summary>
    public IEnumerable<string> SectionKinds => _sectionKinds;

    static readonly string[] _sectionKinds = ["Party", "Local", "TenantDomain", "TenantTemplate", "Remote", "RemoteTemplate", "OpenedRemoteTemplate", "Client"];

    /// <summary>
    /// Resolves the configuration model of a party component (see <see cref="PartyComponentAnalysis.TryGetModelType"/>)
    /// and the section kind where it is read, the kind of the slots that its attribute declares
    /// (<see cref="IConfigurableTypeAttribute.ParentSectionKind"/>): a symmetric feature in every "Party", the Local side of an
    /// asymmetric feature and a LocalOnly feature in the "Local" parties, the Remote side in the "Remote" ones, a client
    /// feature in the "Client" anchors, an option where its owner is. The builder declares its secrets and its values per deployment there.
    /// </summary>
    /// <param name="configurableType">The configurable type.</param>
    /// <returns>The model and the kind of its anchors, null for a type without model or that is not a party component.</returns>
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
            if( !typeof( IPartyComponent ).IsAssignableFrom( t ) ) return null;
            // The kind of the slots that its attribute declares ([PartyFeature], [PartyClientFeature]). A base driver
            // without attribute: every party.
            return t.GetCustomAttributes( inherit: false ).OfType<IConfigurableTypeAttribute>().FirstOrDefault()?.ParentSectionKind
                   ?? (typeof( IApplicationIdentityFeatureDriver ).IsAssignableFrom( t ) ? "Party" : "Client");
        }
    }

    /// <inheritdoc />
    public bool OnContributed( IActivityMonitor monitor, AppBuilderContext context )
    {
        bool success = true;
        foreach( var c in _clients.Where( c => !c.IsHandled ) )
        {
            monitor.Error( $"No package builds the {c}: its build feature ('NgApp' for an Angular application, \"NgApp\": true without configuration: an empty object is no declaration) is missing, or its package is not referenced by the builder." );
            success = false;
        }
        return success;
    }
}
