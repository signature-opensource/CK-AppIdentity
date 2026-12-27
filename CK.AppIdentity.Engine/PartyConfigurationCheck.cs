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
/// the run receives, <see cref="AppGenContext.Configuration"/>: the "ckonf.jsonc" as the Builder read it). Without a
/// configuration (a test, a "CKSetup.xml") or when the App is not a party, there is nothing to check
/// (<see cref="Parties"/> is empty). The party is read as the App builder reads it (<see cref="PartyDeclaration"/>): a
/// fleet App is checked for each of its instances.
/// <list type="bullet">
///   <item>
///   The set of a local party is written with names only (no "Types"): its members are the feature drivers of the App
///   that are opt-out and not turned off (<c>"Name": false</c>, looked up through the "Defaults" above it), or opt-in and
///   declared (<c>true</c> or a section) by the party or by one of its remotes (the remote side of an asymmetric feature);
///   the options of its member features; the other party components (the client features: their clients have their own
///   sets). A remote has the set of its local party: <c>false</c> on the local party removes a feature for all its
///   remotes. The instances of a template (a fleet, a tenant template) share the set of the template.
///   </item>
///   <item>
///   The types drive: a key that declares a party component must name a member of the type set of its party (a type of
///   the App); an option enabled in a feature's section must be a member too. A key doesn't bring its type in.
///   <c>false</c> is fine, an unknown key is left to the run time (a warning).
///   </item>
///   <item>
///   The scopes: the drivers that a local party has (its declared members and the ones that are not optional and not
///   turned off) follow the rules of <see cref="PartyComponentDirectory.CheckScope(IActivityMonitor, string, IReadOnlyCollection{PartyComponentInfo}, Func{Type, bool}, Func{Type, bool})"/>:
///   a required component or abstraction is there, a unique abstraction is implemented at most once. The uniqueness
///   applies to the declared scope, not to the set (a set that nothing restricts has all the implementations). A remote
///   is a scope too: its drivers are the members of the set of its local party that it has (not <see cref="PartyComponentInfo.LocalOnly"/>,
///   declared by its "XXX" or "XXXRemote" key, or opt-out and not turned off), the ones of its local party don't count. The
///   options of its features require its own drivers and their options, as the run time selects them.
///   </item>
/// </list>
/// It is the product of the engine of <see cref="PartyComponentDirectory"/> in each App: the engines of the plugins check
/// their own scopes with it (the clients of the root party, CK.AppIdentity.PartyClient.Engine), with the drivers of their
/// party as their outer scope (<see cref="CheckedParty.RootScope"/>).
/// <para>
/// A value that an App builder contributor deduces and projects in the host's "appsettings.json"
/// (<c>AppConfiguration.ProjectValue</c>) is not in the configuration of the App: it is not checked here.
/// </para>
/// </summary>
public sealed class PartyConfigurationCheck
{
    sealed record Option( string Name, bool OptOut, Type Owner, Type Type, IReadOnlyList<Type> Requires );

    readonly Dictionary<string, HashSet<Type>> _sets;
    readonly HashSet<string> _partySetNames = new( StringComparer.OrdinalIgnoreCase );
    readonly List<Option> _options;
    readonly PartyComponentOptionDirectory _optionDirectory;
    readonly List<CheckedParty> _parties;

    /// <summary>
    /// A party that is checked: the party of the App or, for a fleet App, one of its checked instances.
    /// </summary>
    public sealed class CheckedParty
    {
        internal CheckedParty( ConfigurationInstance? instance, AppIdentityResolution resolution, IReadOnlyDictionary<Type, Func<string, ImmutableConfigurationSection?>> rootScope )
        {
            Instance = instance;
            Resolution = resolution;
            RootScope = rootScope;
        }

        /// <summary>
        /// Gets the instance of a fleet App. Null when the App is not a fleet.
        /// </summary>
        public ConfigurationInstance? Instance { get; }

        /// <summary>
        /// Gets the resolved configuration of the party.
        /// </summary>
        public AppIdentityResolution Resolution { get; }

        /// <summary>
        /// Gets the feature drivers that the root party has: its declared members and the ones that are not optional
        /// and not turned off. They are the outer scope of the components of the root party (its clients). Each one finds
        /// the declaration of one of its options by its name.
        /// </summary>
        public IReadOnlyDictionary<Type, Func<string, ImmutableConfigurationSection?>> RootScope { get; }
    }

    PartyConfigurationCheck( PartyComponentAnalysis.Result analysis, Dictionary<string, HashSet<Type>> sets, List<Option> options )
    {
        Analysis = analysis;
        _sets = sets;
        _options = options;
        _optionDirectory = CreateOptionDirectory( analysis.Components, options );
        _parties = new List<CheckedParty>();
    }

    /// <summary>
    /// Gets the party components of the App.
    /// </summary>
    public PartyComponentAnalysis.Result Analysis { get; }

    /// <summary>
    /// Gets the checked parties: empty when the App is not a party (or when there is no configuration to check).
    /// </summary>
    public IReadOnlyList<CheckedParty> Parties => _parties;

    /// <summary>
    /// Gets the type sets of the App, by name: the ones of its local parties (computed from their configuration) and the
    /// ones of its clients (from the App's BinPath). A party or a client without a set has every type.
    /// </summary>
    public IReadOnlyDictionary<string, HashSet<Type>> TypeSets => _sets;

    /// <summary>
    /// An App without party components (a unified pure App): nothing to check.
    /// </summary>
    internal static PartyConfigurationCheck CreateEmpty() => new PartyConfigurationCheck( new PartyComponentAnalysis.Result( [], new HashSet<Type>() ), new(), new() );

    /// <summary>
    /// Checks the party of an App: null on error (errors are logged).
    /// </summary>
    internal static PartyConfigurationCheck? Run( IActivityMonitor monitor, AppGenContext app, PartyComponentAnalysis.Result result )
    {
        var group = app.Group;
        // The named sets of the BinPath are the clients' ones: the sets of the local parties are computed below.
        var sets = group.TypeSets.ToDictionary( kv => kv.Key, kv => kv.Value.Select( t => t.Type ).ToHashSet(), StringComparer.OrdinalIgnoreCase );
        var options = CollectOptions( monitor, group );
        if( options == null ) return null;
        var check = new PartyConfigurationCheck( result, sets, options );
        if( app.Configuration is not { } configuration ) return check;
        // The name of the App: its "Name" or, for the single "App" that doesn't write it, the name of its BinPath (its
        // project without ".App": only its party, the last segment, is used here).
        var appName = configuration["Name"]?.Trim();
        if( string.IsNullOrEmpty( appName ) ) appName = group.Configurations[0].Name;
        var hostProjectPath = group.Configurations[0].ProjectPath;
        if( !PartyDeclaration.TryRead( monitor, configuration, appName, app.ToString(), hostProjectPath.IsEmptyPath ? null : hostProjectPath.Path, out var declaration ) )
        {
            return null;
        }
        if( declaration == null || declaration.Parties.Count == 0 ) return check;
        // The sets of the local parties: the ones of the first instance (the instances of a template share its set).
        if( !check.AddPartySets( monitor, declaration.Parties[0].Resolution, declaration.RootSetName ) ) return null;
        bool success = true;
        foreach( var (i, c) in declaration.Parties )
        {
            using( monitor.OpenTrace( $"Checking the type sets of the party of {app}{(i != null ? $" for its {i}" : "")}." ) )
            {
                var rootScope = check.Check( monitor, c );
                if( rootScope == null ) success = false;
                else check._parties.Add( new CheckedParty( i, c, rootScope ) );
            }
        }
        return success ? check : null;
    }

    // Adds the sets of the local parties of a party (its root and its tenant domains), named as the run time names them
    // (ApplicationIdentityFeatureDriver.TypeSetName): the party name, the pattern of a template. False when a client has
    // the name of a local party.
    bool AddPartySets( IActivityMonitor monitor, AppIdentityResolution c, string? rootSetName )
    {
        // The readings of the build are not tracked (the run time reports the "Defaults" that nobody reads).
        var tracker = new ConfigurationAccessTracker();
        bool success = Add( rootSetName ?? c.Names.PartyName, c.Local, WithTemplates( c.Remotes, c.RemoteTemplates ) );
        foreach( var t in c.Tenants )
        {
            success &= Add( t.Template?.PartyNamePattern ?? t.Names.PartyName, t.Local, WithTemplates( t.Remotes, t.RemoteTemplates ) );
        }
        return success;

        // A remote template declares for the remotes to come: a dynamic instance of each template that can still grow is
        // read, as the run time probes it (AppIdentityAgent). Its configured instances are already in the remotes.
        static IEnumerable<ResolvedRemote> WithTemplates( IEnumerable<ResolvedRemote> remotes, IEnumerable<RemotePartyTemplate> templates )
        {
            foreach( var r in remotes ) yield return r;
            var silent = new ActivityMonitor( ActivityMonitorOptions.SkipAutoConfiguration );
            foreach( var t in templates )
            {
                var instances = t.Instances;
                if( instances.Count >= instances.MaxInstanceCount ) continue;
                if( t.CreateInstance( silent, instances.CreateDynamic( instances.Count + 1 ) ) is { } probe ) yield return probe;
            }
        }

        bool Add( string setName, ResolvedLocal local, IEnumerable<ResolvedRemote> remotes )
        {
            if( _sets.ContainsKey( setName ) )
            {
                // A tenant template is read once per instance by the resolution: its set is computed once.
                if( !_partySetNames.Contains( setName ) )
                {
                    monitor.Error( $"The client '{setName}' has the name of a local party: a client and a party are distinct." );
                    return false;
                }
                return true;
            }
            _partySetNames.Add( setName );
            _sets.Add( setName, ComputeMembers( local, remotes, tracker ) );
            return true;
        }
    }

    // The members of the set of a local party (see the remarks of the class).
    HashSet<Type> ComputeMembers( ResolvedLocal resolvedLocal, IEnumerable<ResolvedRemote> remotes, ConfigurationAccessTracker tracker )
    {
        var local = new PartyFeatureConfiguration( resolvedLocal.Anchor, resolvedLocal.Configuration.Features, tracker );
        var remoteConfigurations = remotes.Select( r => new PartyFeatureConfiguration( r.Anchor, r.Configuration.Features, tracker ) ).ToList();
        var members = new HashSet<Type>();
        foreach( var i in Analysis.Components )
        {
            if( !typeof( IApplicationIdentityFeatureDriver ).IsAssignableFrom( i.ComponentType ) )
            {
                // A client feature: the set of its client decides.
                members.Add( i.ComponentType );
                continue;
            }
            var declaration = local.GetDeclaration( i.FeatureName );
            if( IsActive( i, declaration ) )
            {
                members.Add( i.ComponentType );
            }
            else if( declaration == null
                     && !i.LocalOnly
                     && remoteConfigurations.Any( r => r.GetDeclaration( ConfigurationKey( i, isLocal: false ) ) is { } d && !IsFalse( d ) ) )
            {
                // An opt-in feature that a remote declares (the remote side of an asymmetric feature): the remotes use it.
                members.Add( i.ComponentType );
            }
        }
        // The options follow their feature.
        foreach( var o in _options )
        {
            if( members.Any( o.Owner.IsAssignableFrom ) ) members.Add( o.Type );
        }
        return members;
    }

    // Checks a party: returns the drivers of its root party (with the declarations of their options), null on error.
    IReadOnlyDictionary<Type, Func<string, ImmutableConfigurationSection?>>? Check( IActivityMonitor monitor, AppIdentityResolution c )
    {
        // The readings of the build are not tracked (the run time reports the "Defaults" that nobody reads).
        var tracker = new ConfigurationAccessTracker();
        var drivers = Analysis.Components.Where( i => typeof( IApplicationIdentityFeatureDriver ).IsAssignableFrom( i.ComponentType ) ).ToList();
        var partyDrivers = new Dictionary<string, Dictionary<Type, Func<string, ImmutableConfigurationSection?>>>( StringComparer.OrdinalIgnoreCase );
        bool success = true;

        CheckParty( c.Names.PartyName, c.Local, c.Remotes );
        // A tenant domain of a template uses the set of its template (as at run time: see ApplicationIdentityFeatureDriver).
        foreach( var t in c.Tenants ) CheckParty( t.Template?.PartyNamePattern ?? t.Names.PartyName, t.Local, t.Remotes );
        return success ? partyDrivers[c.Names.PartyName] : null;

        void CheckParty( string partyName, ResolvedLocal resolvedLocal, IEnumerable<ResolvedRemote> remotes )
        {
            var local = new PartyFeatureConfiguration( resolvedLocal.Anchor, resolvedLocal.Configuration.Features, tracker );
            var scope = ScopeOf( partyName, local, isLocal: true );
            var scopeName = $"the party '{partyName}'";
            partyDrivers[partyName] = OwnersOf( scope, local, isLocal: true );
            CheckKeys( partyName, local, isLocal: true, partyDrivers[partyName], scopeName );
            success &= PartyComponentDirectory.CheckScope( monitor, scopeName, scope, Analysis.MultipleAbstractions.Contains, _ => false );
            foreach( var r in remotes )
            {
                // A remote is a scope of its own (the drivers allowed on it, see ApplicationIdentityFeatureDriver.IsAllowedFeature).
                var remote = new PartyFeatureConfiguration( r.Anchor, r.Configuration.Features, tracker );
                var remoteScope = ScopeOf( partyName, remote, isLocal: false );
                var remoteName = $"the remote '{r.Names.PartyName}' of the party '{partyName}'";
                CheckKeys( partyName, remote, isLocal: false, OwnersOf( remoteScope, remote, isLocal: false ), remoteName );
                success &= PartyComponentDirectory.CheckScope( monitor, remoteName, remoteScope, Analysis.MultipleAbstractions.Contains, _ => false );
            }
        }

        // The drivers that a party has: the members of the set of its local party that it declares (true or a section) or
        // that are opt-out and not turned off. A remote never has a LocalOnly feature, it reads "XXXRemote" for the two
        // sides of an asymmetric feature.
        List<PartyComponentInfo> ScopeOf( string setName, PartyFeatureConfiguration p, bool isLocal )
        {
            return drivers.Where( d => (isLocal || !d.LocalOnly)
                                       && IsMember( setName, d.ComponentType )
                                       && IsActive( d, p.GetDeclaration( ConfigurationKey( d, isLocal ) ) ) ).ToList();
        }

        // The drivers of a scope with the declarations of their options (the nearest ones).
        static Dictionary<Type, Func<string, ImmutableConfigurationSection?>> OwnersOf( List<PartyComponentInfo> scope, PartyFeatureConfiguration p, bool isLocal )
        {
            return scope.ToDictionary( d => d.ComponentType,
                                       d => (Func<string, ImmutableConfigurationSection?>)(name => p.GetSections( ConfigurationKey( d, isLocal ), name ).FirstOrDefault( s => s != null )) );
        }

        // The keys of a party (and of the "Defaults" above it): the drivers that read a key; it is fine when one of them
        // is a member (the two sides of an asymmetric feature read "XXXRemote"). The options of its features require
        // the drivers that it has (active).
        void CheckKeys( string setName, PartyFeatureConfiguration p, bool isLocal, IReadOnlyDictionary<Type, Func<string, ImmutableConfigurationSection?>> active, string scopeName )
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
                    TypesDriveError( monitor, declaration.Path, $"the feature '{readers[0].FeatureName}' ('{readers.Select( d => d.ComponentType.ToCSharpName() ).Concatenate( "', '" )}') is not a member of the type set of the party '{setName}'" );
                    success = false;
                }
                else
                {
                    success &= CheckOptions( monitor, member.ComponentType, setName, name => p.GetSections( key, name ).FirstOrDefault( s => s != null ), active, scopeName );
                }
            }
        }
    }

    /// <summary>
    /// Checks the options enabled in the section of an owner (true or a section): they must be members of the set, and
    /// what they require (components, options of the same owner or of another one) must be active ("only with it": an
    /// explicit option without them is an error; an option enabled by default is disabled without them at run time). The
    /// rule is the one of the run time (<see cref="PartyComponentOptionDirectory.FindMissingRequirement"/>).
    /// </summary>
    /// <param name="monitor">The monitor that receives the errors.</param>
    /// <param name="owner">The owner of the options (a feature driver, a client feature).</param>
    /// <param name="setName">The type set of the owner's scope (a party, a client).</param>
    /// <param name="find">Finds the section of an option by its name.</param>
    /// <param name="active">
    /// The active components (the drivers of a party, the features of a client with the drivers of its party). Each one
    /// finds the declaration of one of its options by its name.
    /// </param>
    /// <param name="scopeName">
    /// The scope of the owner in the errors ("the remote 'X' of the party 'P'", "the client 'C'").
    /// </param>
    /// <returns>True on success, false on error.</returns>
    public bool CheckOptions( IActivityMonitor monitor,
                              Type owner,
                              string setName,
                              Func<string, ImmutableConfigurationSection?> find,
                              IReadOnlyDictionary<Type, Func<string, ImmutableConfigurationSection?>> active,
                              string scopeName )
    {
        bool success = true;
        foreach( var o in _optionDirectory.GetOptions( owner ) )
        {
            if( find( o.Name ) is not { } s || IsFalse( s ) ) continue;
            if( !IsMember( setName, o.OptionType ) )
            {
                TypesDriveError( monitor, s.Path, $"the option '{o.OptionType:N}' is not a member of the type set of '{setName}'" );
                success = false;
                continue;
            }
            var missing = _optionDirectory.FindMissingRequirement( o,
                                                                   owner,
                                                                   active.GetValueOrDefault,
                                                                   t => Analysis.Components.FirstOrDefault( c => c.ComponentType == t ) );
            if( missing != null )
            {
                monitor.Error( $"\"{s.Path}\": the option '{o.Name}' requires {missing} that is not active in {scopeName}." );
                success = false;
            }
        }
        return success;
    }

    /// <summary>
    /// Gets the names of the options of an owner (a feature driver, a client feature) among the options of the App: they
    /// are keys of its section that are not its model's (the <c>reservedKeys</c> of the ConfigurationModelReader).
    /// </summary>
    /// <param name="owner">The owner of the options.</param>
    /// <returns>The names of its options.</returns>
    public IEnumerable<string> GetOptionNames( Type owner ) => _options.Where( o => o.Owner.IsAssignableFrom( owner ) ).Select( o => o.Name );

    /// <summary>
    /// Gets whether a type is a member of a type set of the App. The set of an instance of a template is the set of the
    /// template (see <see cref="PartyComponentDirectory.FindTypeSetName"/>); a set that the App doesn't have contains every type.
    /// </summary>
    /// <param name="setName">The name of the type set (a party, a client).</param>
    /// <param name="t">The type.</param>
    /// <returns>True when the type is a member of the set.</returns>
    public bool IsMember( string setName, Type t ) => PartyComponentDirectory.FindTypeSetName( _sets.Keys, setName ) is not string n || _sets[n].Contains( t );

    /// <summary>
    /// Logs the error of a key whose type is not a member of its type set: the types drive.
    /// </summary>
    /// <param name="monitor">The monitor.</param>
    /// <param name="path">The path of the key (the ones of the configuration of the App: "ckonf:App:Local:...").</param>
    /// <param name="text">The error, without its final period.</param>
    public static void TypesDriveError( IActivityMonitor monitor, string path, string text )
    {
        monitor.Error( $"\"{path}\": {text}. The types drive: a key doesn't bring its type in, add it to the \"Types\" of the set." );
    }

    /// <summary>
    /// Gets whether a component is active given its declaration (true or a section, not false) or, without declaration,
    /// whether it is opt-out.
    /// </summary>
    /// <param name="i">The component.</param>
    /// <param name="declaration">Its declaration.</param>
    /// <returns>True when the component is active.</returns>
    public static bool IsActive( PartyComponentInfo i, ImmutableConfigurationSection? declaration )
        => declaration != null ? !IsFalse( declaration ) : i.OptOut;

    /// <summary>
    /// Gets whether a declaration is false (it turns off a component).
    /// </summary>
    /// <param name="s">The declaration.</param>
    /// <returns>True when the value of the section is "false" (case insensitive).</returns>
    public static bool IsFalse( ImmutableConfigurationSection s ) => string.Equals( s.Value, "false", StringComparison.OrdinalIgnoreCase );

    // The key of a feature driver in a party: its feature name, "XXXRemote" for an asymmetric feature on a remote.
    static string ConfigurationKey( PartyComponentInfo d, bool isLocal ) => !isLocal && d.Side != FeatureSide.None ? d.FeatureName + "Remote" : d.FeatureName;

    // Returns null on error (an invalid relation of an option).
    static List<Option>? CollectOptions( IActivityMonitor monitor, BinPathTypeGroup group )
    {
        var options = new List<(ICachedType Type, IConfigurablePackageAttribute Attribute, Type Owner)>();
        foreach( var cached in group.ConfiguredTypes.AllTypes )
        {
            var t = cached.Type;
            if( !t.IsClass || t.IsAbstract ) continue;
            var owner = t.GetInterfaces().FirstOrDefault( i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof( IPartyComponentOption<> ) )?.GetGenericArguments()[0];
            if( owner == null ) continue;
            // The option directory reports the invalid declarations.
            if( cached.TryGetConfigurableType( monitor, out var configurable ) && configurable is IConfigurablePackageAttribute a )
            {
                options.Add( (cached, a, owner) );
            }
        }
        var requirements = PartyOptionRequirements.Read( monitor, options.Select( o => o.Type ).ToList() );
        return requirements != null
                ? options.Select( o => new Option( o.Attribute.Name, o.Attribute.OptOut, o.Owner, o.Type.Type, requirements[o.Type.Type] ) ).ToList()
                : null;
    }

    // The directory of the options of the App, as the run time has it: the requirements are checked by the same code. No
    // option is created from this one.
    static PartyComponentOptionDirectory CreateOptionDirectory( IEnumerable<PartyComponentInfo> components, List<Option> options )
    {
        var byOwner = new Dictionary<Type, IReadOnlyList<PartyComponentOptionInfo>>();
        foreach( var c in components )
        {
            var siblings = options.Where( o => o.Owner.IsAssignableFrom( c.ComponentType ) ).ToList();
            if( siblings.Count == 0 ) continue;
            byOwner.Add( c.ComponentType,
                         siblings.Select( o => new PartyComponentOptionInfo( o.Name,
                                                                             o.Type,
                                                                             o.OptOut,
                                                                             siblings.Where( s => o.Requires.Contains( s.Type ) ).Select( s => s.Name ).ToList(),
                                                                             ( _, _ ) => throw new NotSupportedException(),
                                                                             model: null,
                                                                             o.Requires.Where( r => !siblings.Any( s => s.Type == r ) ).ToList() ) ).ToList() );
        }
        return PartyComponentOptionDirectory.Create( byOwner );
    }
}
