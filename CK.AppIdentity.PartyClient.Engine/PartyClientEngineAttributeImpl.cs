using CK.AppIdentity;
using CK.Core;
using CK.Engine.ReaDI;
using CK.TypeCache;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace CK.Setup;

/// <summary>
/// The engine of the "PartyClient" feature (through the <see cref="PartyClientEngineAttribute"/> of
/// <see cref="PartyClientFeatureDriver"/>): checks the clients that the root party of the App declares, with the
/// <see cref="PartyConfigurationCheck"/> of the App (the product of the engine of CK.AppIdentity).
/// <list type="bullet">
///   <item>
///   A key that declares a client feature is a root of the type set of its client (with its enabled options): it must be a
///   member (an excluded one is an error); an option enabled in a feature's section must be a member too.
///   </item>
///   <item>
///   The scopes: the features that a client has (<see cref="GetEnabledFeatures"/>: its declared members and the client
///   features that they require), with the drivers of its party as their outer scope, follow the rules of
///   <see cref="PartyComponentDirectory.CheckScope(IActivityMonitor, string, System.Collections.Generic.IReadOnlyCollection{PartyComponentInfo}, Func{Type, bool}, Func{Type, bool})"/>.
///   </item>
///   <item>
///   The "Types" of a client: a type in a space (see <see cref="ISpaceKindAttribute"/>) must be in the spaces of its
///   declared features (<see cref="PartyClientFeatureAttribute.Space"/>): all of them, when it is in several. A client
///   feature there is redundant (a warning: its key declares it). Anything else is an error: a Poco type (it travels by
///   the frontier of the client, or a package of the client registers it), a service, a real object, a party feature, a
///   package in no space (a client uses the services of its App). The
///   <see cref="PartyClientFeatureAttribute.Space"/> of a client feature must be a space kind.
///   </item>
///   <item>
///   The "ExcludedTypes" of a client: a service or a real object is an error (they are its App's, not its own), a Poco
///   type too (it travels by the frontier: exclude it there).
///   </item>
/// </list>
/// </summary>
[ReaDI]
public sealed class PartyClientEngineAttributeImpl : EngineAttributeImpl<ICachedType, PartyClientEngineAttribute>
{
    /// <summary>
    /// Gets the features that a client has: the written ones that are not false and the client features that they require
    /// (see <see cref="ClientConfiguration.GetEnabledFeatures"/>).
    /// </summary>
    /// <param name="check">The check of the party of the App: it knows the client features and their requirements.</param>
    /// <param name="client">The client.</param>
    /// <returns>The names of the features. The value is null for a written one, the name of the feature that requires it otherwise.</returns>
    public static IReadOnlyDictionary<string, string?> GetEnabledFeatures( PartyConfigurationCheck check, ClientConfiguration client )
    {
        var all = check.Analysis.Components.Where( i => typeof( IPartyClientFeature ).IsAssignableFrom( i.ComponentType ) ).ToList();
        return client.GetEnabledFeatures( name => all.Where( i => string.Equals( i.FeatureName, name, StringComparison.OrdinalIgnoreCase ) )
                                                     .SelectMany( i => i.Requires )
                                                     .Select( r => all.FirstOrDefault( i => i.ComponentType == r )?.FeatureName )
                                                     .Where( n => n != null )! );
    }

    /// <summary>
    /// Checks the clients of the root party of the App (for each instance of a fleet App).
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="app">The App.</param>
    /// <param name="check">The check of the party of the App. Null when the App has no party components.</param>
    [ReaDI]
    public void CheckClients( IActivityMonitor monitor, AppGenContext app, PartyConfigurationCheck? check = null )
    {
        if( check == null ) return;
        var clientFeatures = check.Analysis.Components.Where( i => typeof( IPartyClientFeature ).IsAssignableFrom( i.ComponentType ) ).ToList();
        var spaces = GetSpaces( monitor, clientFeatures );
        foreach( var party in check.Parties )
        {
            using( monitor.OpenTrace( $"Checking the clients of the party of {app}{(party.Instance != null ? $" for its {party.Instance}" : "")}." ) )
            {
                // The clients are declared by the root party only (read by their model, as the run time reads them).
                if( !PartyClientAppBuilderContributor.TryReadClients( monitor, party.Resolution.Local.Anchor, out var clients ) || clients == null ) continue;
                foreach( var (clientName, client) in clients.Clients )
                {
                    var features = client.Features;
                    var enabled = GetEnabledFeatures( check, client );
                    var scope = clientFeatures.Where( f => check.IsMember( clientName, f.ComponentType ) && enabled.ContainsKey( f.FeatureName ) ).ToList();
                    PartyComponentDirectory.CheckScope( monitor, $"the client '{clientName}'", scope, check.Analysis.MultipleAbstractions.Contains, party.RootScope.ContainsKey );
                    // An option of a client feature may require a party feature, another feature of the client or one of
                    // their options. A feature that another one requires may have no section.
                    var active = new Dictionary<Type, Func<string, ImmutableConfigurationSection?>>( party.RootScope );
                    foreach( var f in scope )
                    {
                        var section = features.TryGetSlot( f.FeatureName! );
                        active.Add( f.ComponentType, name => section?.TryGetSection( name ) );
                    }
                    foreach( var k in features.Values )
                    {
                        if( PartyConfigurationCheck.IsFalse( k ) ) continue;
                        var f = clientFeatures.FirstOrDefault( i => string.Equals( i.FeatureName, k.Key, StringComparison.OrdinalIgnoreCase ) );
                        if( f == null ) continue;
                        if( !check.IsMember( clientName, f.ComponentType ) )
                        {
                            // A declared feature is a root of the set of its client: it is excluded (by the client, its party or its App).
                            monitor.Error( $"\"{k.Path}\": the client feature '{f.ComponentType:N}' is not a member of the type set of the client '{clientName}': it is excluded (by the client, its party or its App)." );
                        }
                        else if( k.Value == null )
                        {
                            check.CheckOptions( monitor, f.ComponentType, clientName, name => k.TryGetSection( name ), active, $"the client '{clientName}'" );
                        }
                    }
                    CheckTypes( monitor, app, clientName, client, enabled, clientFeatures, spaces );
                    CheckExcludedTypes( monitor, clientName, client );
                }
            }
        }
    }

    // The space of each client feature that declares one (null when it is not a space kind: an error).
    static Dictionary<PartyComponentInfo, Type> GetSpaces( IActivityMonitor monitor, List<PartyComponentInfo> clientFeatures )
    {
        var spaces = new Dictionary<PartyComponentInfo, Type>();
        foreach( var f in clientFeatures )
        {
            var space = f.ComponentType.GetCustomAttribute<PartyClientFeatureAttribute>( inherit: false )?.Space;
            if( space == null ) continue;
            if( !IsSpaceKind( space ) )
            {
                monitor.Error( $"The client feature '{f.ComponentType:N}' declares the Space '{space:N}' that is not a space kind: it must be an interface that extends ISpaceKindAttribute (and only space kinds)." );
                continue;
            }
            spaces.Add( f, space );
        }
        return spaces;
    }

    static bool IsSpaceKind( Type t ) => CachedTypeExtensions.IsSpaceKind( t );

    // The "Types" of a client (P4): a type in a space must be in the spaces of the declared features of the client (a
    // space kind covers the ones that it extends); a client feature is redundant with its key; anything else is an error
    // (CT3-b: a Poco type too, a client's "Types" are packages). A "*, Assembly" brings the types of the assembly in the spaces (the type set).
    static void CheckTypes( IActivityMonitor monitor,
                            AppGenContext app,
                            string clientName,
                            ClientConfiguration client,
                            IReadOnlyDictionary<string, string?> enabled,
                            List<PartyComponentInfo> clientFeatures,
                            Dictionary<PartyComponentInfo, Type> spaces )
    {
        if( client.Types is not { Count: > 0 } types ) return;
        var covered = new HashSet<Type>();
        foreach( var name in enabled.Keys )
        {
            var f = clientFeatures.FirstOrDefault( i => string.Equals( i.FeatureName, name, StringComparison.OrdinalIgnoreCase ) );
            if( f != null && spaces.TryGetValue( f, out var space ) )
            {
                covered.Add( space );
                covered.UnionWith( space.GetInterfaces().Where( IsSpaceKind ) );
            }
        }
        var path = client.Features.Owner?.Path is string p ? $"{p}:Types" : $"the \"Types\" of the client '{clientName}'";
        foreach( var name in types )
        {
            if( IsAssemblyGlob( name ) ) continue;
            // An unknown name is an error of the type set.
            var type = SimpleTypeFinder.WeakResolver( name, throwOnError: false );
            if( type == null ) continue;
            var feature = clientFeatures.FirstOrDefault( f => f.ComponentType == type );
            if( feature != null )
            {
                var declared = enabled.ContainsKey( feature.FeatureName );
                monitor.Warn( $"\"{path}\": the client feature '{type:N}' is a root of the client '{clientName}' by its key \"{feature.FeatureName}\": " +
                              (declared ? "remove it." : $"declare \"{feature.FeatureName}\" and remove it.") );
                continue;
            }
            var kinds = app.Group.TypeCache.Get( type ).GetSpaceKinds();
            if( kinds.Count == 0 )
            {
                if( typeof( IPoco ).IsAssignableFrom( type ) )
                {
                    monitor.Error( $"\"{path}\": the Poco type '{type:N}' is not a type of the client '{clientName}' (its \"Types\" are packages): " +
                                   $"a Poco travels by the frontier of the client (add it to its frontier) or a package of the client registers it: remove it." );
                    continue;
                }
                monitor.Error( $"\"{path}\": the type '{type:N}' is in no space of a client feature (a {Describe( type )}): a client uses the services of its App, " +
                               $"its types are the types of the spaces of its features (and what they include): remove it." );
                continue;
            }
            var missing = kinds.Where( k => !covered.Contains( k ) ).ToList();
            if( missing.Count == 0 ) continue;
            var features = spaces.Where( kv => missing.Contains( kv.Value ) ).Select( kv => $"\"{kv.Key.FeatureName}\"" ).Distinct().Order( StringComparer.Ordinal ).ToList();
            monitor.Error( $"\"{path}\": the type '{type:N}' is in the space of {string.Join( ", ", missing.Select( k => k.Name ).Order( StringComparer.Ordinal ) )} " +
                           $"that the declared features of the client '{clientName}' don't cover: " +
                           (features.Count > 0 ? $"declare {string.Join( ", ", features )} or remove it." : "remove it.") );
        }
    }

    // The "ExcludedTypes" of a client (P5): its packages, its features and options; a service or a real object is its
    // App's; a Poco travels by the frontier.
    static void CheckExcludedTypes( IActivityMonitor monitor, string clientName, ClientConfiguration client )
    {
        if( client.ExcludedTypes is not { Count: > 0 } types ) return;
        var path = client.Features.Owner?.Path is string p ? $"{p}:ExcludedTypes" : $"the \"ExcludedTypes\" of the client '{clientName}'";
        foreach( var name in types )
        {
            // An unknown name (or a "*, Assembly") is an error of the type set.
            var type = SimpleTypeFinder.WeakResolver( name, throwOnError: false );
            if( type == null || IsPackage( type ) ) continue;
            if( typeof( IPoco ).IsAssignableFrom( type ) )
            {
                monitor.Error( $"\"{path}\": the Poco type '{type:N}' travels by the frontier of the client '{clientName}': exclude it from its frontier." );
            }
            else if( typeof( IRealObject ).IsAssignableFrom( type ) || typeof( IAutoService ).IsAssignableFrom( type ) )
            {
                monitor.Error( $"\"{path}\": the {Describe( type )} '{type:N}' is not a type of the client '{clientName}' (a client uses the services of its App): remove it." );
            }
        }
    }

    static bool IsAssemblyGlob( string name ) => name.IndexOf( ',' ) is int comma && comma > 0 && name[..comma].Trim() == "*";

    static bool IsPackage( Type t ) => t.IsClass && !t.IsAbstract && typeof( IResourceGroup ).IsAssignableFrom( t );

    static string Describe( Type t ) => IsPackage( t )
                                        ? (typeof( IPartyComponent ).IsAssignableFrom( t ) ? "party feature" : "package")
                                        : typeof( IRealObject ).IsAssignableFrom( t )
                                            ? "real object"
                                            : typeof( IAutoService ).IsAssignableFrom( t ) ? "service" : "type";
}
