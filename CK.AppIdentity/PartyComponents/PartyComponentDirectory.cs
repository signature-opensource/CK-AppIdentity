using CK.Core;
using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Linq;
using System.Text.RegularExpressions;

namespace CK.AppIdentity;

/// <summary>
/// The concrete party components of the application (the feature drivers, the client features...), computed by the
/// engine: their requirements (<c>[Requires&lt;T&gt;]</c>), the abstractions they implement
/// (<see cref="IPartyComponentAbstraction"/>) and their order (a required component comes before the components that
/// require it; a required abstraction, after all its implementations). No runtime reflection.
/// <para>
/// Its content is generated: the engine (CK.AppIdentity.Engine) emits the code that creates the directory of the App
/// (<see cref="Create"/>) and provides it to the services, before anyone gets it.
/// </para>
/// </summary>
[PartyComponentDirectoryEngine]
public sealed class PartyComponentDirectory : ISingletonAutoService
{
    readonly IReadOnlyList<PartyComponentInfo> _components;
    readonly Dictionary<Type, PartyComponentInfo> _byType;
    readonly IReadOnlySet<Type> _multipleAbstractions;
    readonly IReadOnlyDictionary<string, IReadOnlySet<Type>> _typeSets;
    // The sets of the templates ("$Trolley-{Name}"), and the resolved names found by them.
    readonly (Regex Pattern, IReadOnlySet<Type> Set)[] _templateSets;
    readonly ConcurrentDictionary<string, IReadOnlySet<Type>?> _instanceSets;

    // A placeholder of ConfigurationTemplate (CK.Configuration): "{Index}", "{Name}", "{n+Index}", "{Trolley.Name}"...
    static readonly Regex _placeholder = new Regex( @"\{(?:-?\d+\+)?(?:[A-Za-z_][\w.\-]*\.)?(?:Index|Name)\}",
                                                    RegexOptions.CultureInvariant | RegexOptions.IgnoreCase );

    /// <summary>
    /// Initializes an empty directory. The directory of an App is created by its generated code
    /// (<see cref="Create"/>), with its components.
    /// </summary>
    public PartyComponentDirectory()
        : this( [], new HashSet<Type>(), new Dictionary<string, IReadOnlySet<Type>>() )
    {
    }

    /// <summary>
    /// Creates a directory with its components and the ones that are members of the type sets of the application (a
    /// local party's set is named after its party name, a client's set after the client's name). Called by the generated
    /// code of the App (a test creates the directory of its components with it).
    /// </summary>
    /// <param name="components">The components, in their order.</param>
    /// <param name="multipleAbstractions">The abstractions that can be implemented more than once in a scope.</param>
    /// <param name="typeSets">
    /// The components that are members of each type set, by the name of the set (case insensitive). Without them, all the
    /// components apply to every party and to every client.
    /// </param>
    /// <returns>The directory.</returns>
    public static PartyComponentDirectory Create( IReadOnlyList<PartyComponentInfo> components,
                                                  IReadOnlySet<Type> multipleAbstractions,
                                                  IReadOnlyDictionary<string, IReadOnlySet<Type>>? typeSets = null )
    {
        Throw.CheckNotNullArgument( components );
        Throw.CheckNotNullArgument( multipleAbstractions );
        return new PartyComponentDirectory( components, multipleAbstractions, typeSets ?? new Dictionary<string, IReadOnlySet<Type>>() );
    }

    PartyComponentDirectory( IReadOnlyList<PartyComponentInfo> components,
                             IReadOnlySet<Type> multipleAbstractions,
                             IReadOnlyDictionary<string, IReadOnlySet<Type>> typeSets )
    {
        _components = components;
        _byType = components.ToDictionary( c => c.ComponentType );
        _multipleAbstractions = multipleAbstractions;
        _typeSets = typeSets.ToDictionary( kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase );
        // The most specific template first (see FindTypeSetName).
        _templateSets = _typeSets.Where( kv => _placeholder.IsMatch( kv.Key ) )
                                 .OrderByDescending( kv => LiteralLength( kv.Key ) )
                                 .ThenBy( kv => kv.Key, StringComparer.Ordinal )
                                 .Select( kv => (ToPattern( kv.Key ), kv.Value) )
                                 .ToArray();
        _instanceSets = new ConcurrentDictionary<string, IReadOnlySet<Type>?>( StringComparer.OrdinalIgnoreCase );
    }

    // "$Trolley-{Name}" matches "$Trolley-Red": a placeholder matches any non empty part of a name.
    static Regex ToPattern( string name )
    {
        var parts = _placeholder.Split( name ).Select( Regex.Escape );
        return new Regex( "^" + string.Join( "[^/]+", parts ) + "$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase );
    }

    // The number of characters of a set name that are not placeholders: the most specific template has the most.
    static int LiteralLength( string name ) => _placeholder.Replace( name, string.Empty ).Length;

    /// <summary>
    /// Finds the name of the type set of a party or a client among the names of the sets: the name itself, or the name
    /// of the template whose instance it is (the set of "$Trolley-Red" is "$Trolley-{Name}"). When several templates match,
    /// the most specific one wins (the most characters that are not placeholders: "$Worker-{Name}" before "${Name}"), then
    /// the ordinal order. A tenant domain of a template doesn't come here: it uses the set of its template.
    /// </summary>
    /// <param name="setNames">The names of the sets.</param>
    /// <param name="name">The name of the party or the client.</param>
    /// <returns>The name of its set, or null if it has no set.</returns>
    public static string? FindTypeSetName( IEnumerable<string> setNames, string name )
    {
        string? template = null;
        foreach( var n in setNames.OrderByDescending( LiteralLength ).ThenBy( n => n, StringComparer.Ordinal ) )
        {
            if( n.Equals( name, StringComparison.OrdinalIgnoreCase ) ) return n;
            if( template == null && _placeholder.IsMatch( n ) && ToPattern( n ).IsMatch( name ) ) template = n;
        }
        return template;
    }

    // The set of a name, or the set of the template (the set named with placeholders) whose instance it is.
    IReadOnlySet<Type>? FindSet( string typeSetName )
    {
        if( _typeSets.TryGetValue( typeSetName, out var set ) ) return set;
        if( _templateSets.Length == 0 ) return null;
        return _instanceSets.GetOrAdd( typeSetName, n => _templateSets.FirstOrDefault( t => t.Pattern.IsMatch( n ) ).Set );
    }

    /// <summary>
    /// Gets whether a party component is a member of a type set: the types drive, a component that is not a member of the
    /// set of a party (or of a client) doesn't apply to it. True when there is no such set (an application built without
    /// a "ckonf.jsonc", a test): all the components apply. A set that nothing restricts has all the components.
    /// </summary>
    /// <para>
    /// The set of a template (a fleet, a tenant template) is named with its placeholders ("$Trolley-{Name}"): the set of an
    /// instance ("$Trolley-Red") is the set of its template.
    /// </para>
    /// <param name="typeSetName">The name of the set: the party name of a local party, the name of a client.</param>
    /// <param name="componentType">The component type.</param>
    /// <returns>True when the component applies to the party or the client.</returns>
    public bool IsMember( string typeSetName, Type componentType )
    {
        var set = FindSet( typeSetName );
        return set == null || set.Contains( componentType );
    }

    /// <summary>
    /// Gets whether this directory knows the members of a type set (see <see cref="IsMember(string, Type)"/>).
    /// </summary>
    /// <param name="typeSetName">The name of the set.</param>
    /// <returns>True when the set is known.</returns>
    public bool HasTypeSet( string typeSetName ) => FindSet( typeSetName ) != null;

    /// <summary>
    /// Gets the components, in their order.
    /// </summary>
    public IReadOnlyList<PartyComponentInfo> Components => _components;

    /// <summary>
    /// Finds a component by its type.
    /// </summary>
    /// <param name="componentType">The concrete component type.</param>
    /// <returns>The component or null.</returns>
    public PartyComponentInfo? Find( Type componentType ) => _byType.GetValueOrDefault( componentType );

    /// <summary>
    /// Gets whether an abstraction can be implemented more than once in a scope (it is decorated with <c>[IsMultiple]</c>).
    /// </summary>
    /// <param name="abstraction">The abstraction.</param>
    /// <returns>True if it is multiple.</returns>
    public bool IsMultipleAbstraction( Type abstraction ) => _multipleAbstractions.Contains( abstraction );

    /// <summary>
    /// Gets the position of a component in the <see cref="Components"/> (-1 if it is unknown).
    /// </summary>
    /// <param name="componentType">The concrete component type.</param>
    /// <returns>Its index.</returns>
    public int IndexOf( Type componentType ) => _byType.TryGetValue( componentType, out var c ) ? IndexOf( c ) : -1;

    int IndexOf( PartyComponentInfo c )
    {
        for( int i = 0; i < _components.Count; ++i ) if( _components[i] == c ) return i;
        return -1;
    }

    /// <summary>
    /// Checks the requirements of the components of a scope (the features of a client for instance): each required
    /// abstraction is implemented in the scope (or in its outer scope), a unique abstraction is implemented at most once
    /// in the scope, and each required concrete component is in the scope or accepted by <paramref name="isOuterAvailable"/>
    /// (a feature driver allowed by the party of a client for instance).
    /// </summary>
    /// <param name="monitor">The monitor that receives the errors.</param>
    /// <param name="scopeName">The name of the scope, for the errors.</param>
    /// <param name="scope">The concrete component types of the scope.</param>
    /// <param name="isOuterAvailable">Whether a required type is available out of the scope.</param>
    /// <returns>True on success, false on error (errors are logged).</returns>
    public bool CheckScope( IActivityMonitor monitor, string scopeName, IReadOnlyCollection<Type> scope, Func<Type, bool> isOuterAvailable )
    {
        Throw.CheckNotNullArgument( monitor );
        Throw.CheckNotNullArgument( scope );
        Throw.CheckNotNullArgument( isOuterAvailable );
        bool success = true;
        var infos = new List<PartyComponentInfo>( scope.Count );
        foreach( var t in scope )
        {
            var i = Find( t );
            if( i == null )
            {
                monitor.Error( $"The component '{t:N}' of {scopeName} is not a known party component of the application." );
                success = false;
            }
            else infos.Add( i );
        }
        return CheckScope( monitor, scopeName, infos, IsMultipleAbstraction, isOuterAvailable ) && success;
    }

    /// <summary>
    /// Checks the requirements of the components of a scope (the drivers of a party, the features of a client): each
    /// required abstraction is implemented in the scope (or in its outer scope), a unique abstraction is implemented at
    /// most once in the scope, and each required concrete component is in the scope or accepted by <paramref name="isOuterAvailable"/>.
    /// The same rules apply at build time (the engine checks the scopes declared by the configuration of the parties)
    /// and at run time.
    /// </summary>
    /// <param name="monitor">The monitor that receives the errors.</param>
    /// <param name="scopeName">The name of the scope, for the errors.</param>
    /// <param name="infos">The components of the scope.</param>
    /// <param name="isMultipleAbstraction">Whether an abstraction can be implemented more than once in a scope.</param>
    /// <param name="isOuterAvailable">Whether a required type is available out of the scope.</param>
    /// <returns>True on success, false on error (errors are logged).</returns>
    public static bool CheckScope( IActivityMonitor monitor,
                                   string scopeName,
                                   IReadOnlyCollection<PartyComponentInfo> infos,
                                   Func<Type, bool> isMultipleAbstraction,
                                   Func<Type, bool> isOuterAvailable )
    {
        Throw.CheckNotNullArgument( monitor );
        Throw.CheckNotNullArgument( infos );
        Throw.CheckNotNullArgument( isMultipleAbstraction );
        Throw.CheckNotNullArgument( isOuterAvailable );
        bool success = true;
        foreach( var g in infos.SelectMany( i => i.Abstractions.Select( a => (Abstraction: a, Info: i) ) ).GroupBy( x => x.Abstraction ) )
        {
            if( g.Count() > 1 && !isMultipleAbstraction( g.Key ) )
            {
                monitor.Error( $"{scopeName} has more than one '{g.Key.Name}' ('{g.Select( x => x.Info.ComponentType.Name ).Concatenate( "', '" )}'): it can have at most one." );
                success = false;
            }
        }
        foreach( var i in infos )
        {
            foreach( var r in i.Requires )
            {
                bool inScope = r.IsInterface
                                ? infos.Any( o => o.Abstractions.Contains( r ) )
                                : infos.Any( o => o.ComponentType == r );
                if( !inScope && !isOuterAvailable( r ) )
                {
                    monitor.Error( $"'{i.ComponentType.Name}' of {scopeName} requires '{r.Name}' that {scopeName} doesn't have." );
                    success = false;
                }
            }
        }
        return success;
    }
}
