using CK.AppIdentity;
using CK.Core;
using CK.TypeCache;
using CK.TypeSet;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CK.Setup;

/// <summary>
/// The build time checks of the party that the configuration of an App declares (its section in the configuration that
/// the run receives, <see cref="AppGenContext.Configuration"/>: the "ckonf.json" as the Builder read it). Without a
/// configuration (a test, a "CKSetup.xml") or when the App is not a party, there is nothing to check. The party is read
/// as the App builder reads it (<see cref="PartyDeclaration"/>): a fleet App is checked for each of its instances.
/// <list type="bullet">
///   <item>
///   The types drive: a key that declares a party component must name a member of the type set of its party (or of its
///   client); an option enabled in a feature's section must be a member too. A key doesn't bring its type in.
///   <c>false</c> is fine, an unknown key is left to the run time (a warning).
///   </item>
///   <item>
///   The scopes: the drivers that a local party has (its declared members and the ones that are not optional and not
///   turned off) and the features that a client has (the same, with the drivers of its party as its outer scope) follow
///   the rules of <see cref="PartyComponentDirectory.CheckScope(IActivityMonitor, string, IReadOnlyCollection{PartyComponentInfo}, Func{Type, bool}, Func{Type, bool})"/>:
///   a required component or abstraction is there, a unique abstraction is implemented at most once. The uniqueness
///   applies to the declared scope, not to the set (a set that nothing restricts has all the implementations).
///   </item>
/// </list>
/// A value that an App builder contributor deduces and projects in the host's "appsettings.json"
/// (<c>AppConfiguration.ProjectValue</c>) is not in the configuration of the App: it is not checked here.
/// </summary>
static class PartyConfigurationCheck
{
    sealed record Option( string Name, Type Owner, Type Type, IReadOnlyList<Type> RequiredFeatures );

    public static bool Run( IActivityMonitor monitor, AppGenContext app, PartyComponentAnalysis.Result result )
    {
        var group = app.Group;
        if( group.TypeSets.Count == 0 || app.Configuration is not { } configuration ) return true;
        // The name of the App: its "Name" or, for the single "App" that doesn't write it, the name of its BinPath (its
        // project without ".App": only its party, the last segment, is used here).
        var appName = configuration["Name"]?.Trim();
        if( string.IsNullOrEmpty( appName ) ) appName = group.Configurations[0].Name;
        var hostProjectPath = group.Configurations[0].ProjectPath;
        if( !PartyDeclaration.TryRead( monitor, configuration, appName, app.ToString(), hostProjectPath.IsEmptyPath ? null : hostProjectPath.Path, out var declaration ) )
        {
            return false;
        }
        if( declaration == null ) return true;
        bool success = true;
        foreach( var (i, c) in declaration.Parties )
        {
            using( monitor.OpenTrace( $"Checking the type sets of the party of {app}{(i != null ? $" for its {i}" : "")}." ) )
            {
                success &= Check( monitor, group, result, c );
            }
        }
        return success;
    }

    static bool Check( IActivityMonitor monitor, BinPathTypeGroup group, PartyComponentAnalysis.Result result, AppIdentityResolution c )
    {
        // The readings of the build are not tracked (the run time reports the "Defaults" that nobody reads).
        var tracker = new ConfigurationAccessTracker();
        var sets = group.TypeSets.ToDictionary( kv => kv.Key, kv => kv.Value.Select( t => t.Type ).ToHashSet(), StringComparer.OrdinalIgnoreCase );
        var drivers = result.Components.Where( i => typeof( IApplicationIdentityFeatureDriver ).IsAssignableFrom( i.ComponentType ) ).ToList();
        var clientFeatures = result.Components.Where( i => !typeof( IApplicationIdentityFeatureDriver ).IsAssignableFrom( i.ComponentType ) ).ToList();
        var options = CollectOptions( monitor, group );
        if( options == null ) return false;
        var partyDrivers = new Dictionary<string, HashSet<Type>>( StringComparer.OrdinalIgnoreCase );
        bool success = true;

        CheckParty( c.Names.PartyName, c.Local, c.Remotes );
        // A tenant domain of a template uses the set of its template (as at run time: see ApplicationIdentityFeatureDriver).
        foreach( var t in c.Tenants ) CheckParty( t.Template?.PartyNamePattern ?? t.Names.PartyName, t.Local, t.Remotes );
        // The clients are declared by the root party only (read by their model, as the run time reads them).
        if( !PartyDeclaration.TryReadClients( monitor, c.Local.Anchor, out var clients ) ) return false;
        if( clients != null )
        {
            var outer = partyDrivers[c.Names.PartyName];
            foreach( var (clientName, client) in clients.Clients )
            {
                var features = client.Features;
                var scope = clientFeatures.Where( f => IsMember( clientName, f.ComponentType ) && IsActive( f, features.TryGetSlot( f.FeatureName ) ) ).ToList();
                success &= PartyComponentDirectory.CheckScope( monitor, $"the client '{clientName}'", scope, result.MultipleAbstractions.Contains, outer.Contains );
                // An option of a client feature may require a party feature or another feature of the client.
                var active = outer.Concat( scope.Select( f => f.ComponentType ) ).ToHashSet();
                foreach( var k in features.Values )
                {
                    if( IsFalse( k ) ) continue;
                    var f = clientFeatures.FirstOrDefault( i => string.Equals( i.FeatureName, k.Key, StringComparison.OrdinalIgnoreCase ) );
                    if( f == null ) continue;
                    if( !IsMember( clientName, f.ComponentType ) )
                    {
                        Error( k.Path, $"the client feature '{f.ComponentType:N}' is not a member of the type set of the client '{clientName}'" );
                    }
                    else if( k.Value == null )
                    {
                        CheckOptions( f.ComponentType, clientName, name => k.TryGetSection( name ), active );
                    }
                }
            }
        }
        return success;

        void CheckParty( string partyName, ResolvedLocal resolvedLocal, IEnumerable<ResolvedRemote> remotes )
        {
            var local = new PartyFeatureConfiguration( resolvedLocal.Anchor, resolvedLocal.Configuration.Features, tracker );
            var scope = drivers.Where( d => IsMember( partyName, d.ComponentType ) && IsActive( d, local.GetDeclaration( d.FeatureName ) ) ).ToList();
            partyDrivers[partyName] = scope.Select( d => d.ComponentType ).ToHashSet();
            CheckKeys( partyName, local, isLocal: true );
            foreach( var r in remotes ) CheckKeys( partyName, new PartyFeatureConfiguration( r.Anchor, r.Configuration.Features, tracker ), isLocal: false );
            success &= PartyComponentDirectory.CheckScope( monitor, $"the party '{partyName}'", scope, result.MultipleAbstractions.Contains, _ => false );
        }

        // The keys of a party (and of the "Defaults" above it): the drivers that read a key; it is fine when one of them
        // is a member (the two sides of an asymmetric feature read "XXXRemote").
        void CheckKeys( string setName, PartyFeatureConfiguration p, bool isLocal )
        {
            foreach( var key in p.GetFeatureKeys() )
            {
                // A LocalOnly feature is no key of a remote: left to the run time (an error there).
                var readers = drivers.Where( d => (isLocal || !d.LocalOnly) && string.Equals( ConfigurationKey( d, isLocal ), key, StringComparison.OrdinalIgnoreCase ) ).ToList();
                if( readers.Count == 0 ) continue;
                var declaration = p.GetDeclaration( key );
                if( declaration == null || IsFalse( declaration ) ) continue;
                var member = readers.FirstOrDefault( d => IsMember( setName, d.ComponentType ) );
                if( member == null )
                {
                    Error( declaration.Path, $"the feature '{readers[0].FeatureName}' ('{readers.Select( d => d.ComponentType.ToCSharpName() ).Concatenate( "', '" )}') is not a member of the type set of the party '{setName}'" );
                }
                else
                {
                    // The features of a remote are the ones of its local party (the party of the options).
                    CheckOptions( member.ComponentType, setName, name => p.GetSections( key, name ).FirstOrDefault( s => s != null ), partyDrivers[setName] );
                }
            }
        }

        // The options enabled in the section of an owner (true or a section) must be members of the set, and the party
        // features they require must be active in the party ("only with it": an explicit option without them is an error;
        // an option enabled by default is disabled with them at run time).
        void CheckOptions( Type owner, string setName, Func<string, ImmutableConfigurationSection?> find, IReadOnlySet<Type> activeDrivers )
        {
            foreach( var o in options.Where( o => o.Owner.IsAssignableFrom( owner ) ) )
            {
                if( find( o.Name ) is not { } s || IsFalse( s ) ) continue;
                if( !IsMember( setName, o.Type ) )
                {
                    Error( s.Path, $"the option '{o.Type:N}' is not a member of the type set of '{setName}'" );
                    continue;
                }
                foreach( var r in o.RequiredFeatures )
                {
                    if( !activeDrivers.Contains( r ) )
                    {
                        var required = result.Components.FirstOrDefault( d => d.ComponentType == r );
                        var name = required?.FeatureName ?? r.ToCSharpName();
                        monitor.Error( typeof( IApplicationIdentityFeatureDriver ).IsAssignableFrom( r )
                                        ? $"\"{s.Path}\": the option '{o.Name}' requires the party feature '{name}' that is not active in the party '{setName}'."
                                        : $"\"{s.Path}\": the option '{o.Name}' requires the client feature '{name}' that is not active in the client '{setName}'." );
                        success = false;
                    }
                }
            }
        }

        // The set of an instance of a template is the set of the template (see PartyComponentDirectory.FindTypeSetName).
        bool IsMember( string setName, Type t ) => PartyComponentDirectory.FindTypeSetName( sets.Keys, setName ) is not string n || sets[n].Contains( t );

        // The paths are the ones of the configuration of the App ("ckonf:App:Local:...").
        void Error( string path, string text )
        {
            monitor.Error( $"\"{path}\": {text}. The types drive: a key doesn't bring its type in, add it to the \"Types\" of the set." );
            success = false;
        }
    }

    // Whether a component is active given its declaration (true or a section, not false) or, without declaration, whether
    // it is opt-out.
    static bool IsActive( PartyComponentInfo i, ImmutableConfigurationSection? declaration )
        => declaration != null ? !IsFalse( declaration ) : i.OptOut;

    // The key of a feature driver in a party: its feature name, "XXXRemote" for an asymmetric feature on a remote.
    static string ConfigurationKey( PartyComponentInfo d, bool isLocal ) => !isLocal && d.Side != FeatureSide.None ? d.FeatureName + "Remote" : d.FeatureName;

    static bool IsFalse( ImmutableConfigurationSection s ) => string.Equals( s.Value, "false", StringComparison.OrdinalIgnoreCase );

    // Returns null on error (an invalid relation of an option).
    static List<Option>? CollectOptions( IActivityMonitor monitor, BinPathTypeGroup group )
    {
        var options = new List<Option>();
        bool success = true;
        foreach( var cached in group.ConfiguredTypes.AllTypes )
        {
            var t = cached.Type;
            if( !t.IsClass || t.IsAbstract ) continue;
            var owner = t.GetInterfaces().FirstOrDefault( i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof( IPartyComponentOption<> ) )?.GetGenericArguments()[0];
            if( owner == null ) continue;
            // The option directory reports the invalid declarations.
            if( cached.TryGetConfigurableType( monitor, out var configurable ) && configurable != null )
            {
                // The party features it requires: its non optional [Requires] to a feature driver (the reader of the
                // ResourceSpace: the rules of the topology).
                var visitor = new RequiredFeatureCollector();
                success &= ResPackageRelationReader.Read( monitor, cached, ref visitor );
                options.Add( new Option( configurable.Name, owner, t, (IReadOnlyList<Type>?)visitor.Features ?? [] ) );
            }
        }
        return success ? options : null;
    }

    struct RequiredFeatureCollector : IResPackageRelationVisitor
    {
        public List<Type>? Features;

        public void OnPackage( ResPackageDescriptor.Ref package ) { }

        public void OnRelation( ResRelationKind kind, ResPackageDescriptor.Ref target )
        {
            if( kind == ResRelationKind.Requires
                && !target.IsOptional
                && target.AsType is { } t
                && typeof( ApplicationIdentityFeatureDriver ).IsAssignableFrom( t ) )
            {
                (Features ??= []).Add( t );
            }
        }
    }
}
