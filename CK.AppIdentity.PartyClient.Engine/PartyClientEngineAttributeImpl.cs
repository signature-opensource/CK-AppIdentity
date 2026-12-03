using CK.AppIdentity;
using CK.Core;
using CK.Engine.ReaDI;
using CK.TypeCache;
using System;
using System.Linq;

namespace CK.Setup;

/// <summary>
/// The engine of the "PartyClient" feature (through the <see cref="PartyClientEngineAttribute"/> of
/// <see cref="PartyClientFeatureDriver"/>): checks the clients that the root party of the App declares, with the
/// <see cref="PartyConfigurationCheck"/> of the App (the product of the engine of CK.AppIdentity).
/// <list type="bullet">
///   <item>
///   The types drive: a key that declares a client feature must name a member of the type set of its client; an option
///   enabled in a feature's section must be a member too. A key doesn't bring its type in.
///   </item>
///   <item>
///   The scopes: the features that a client has (its declared members and the ones that are not optional and not turned
///   off), with the drivers of its party as their outer scope, follow the rules of
///   <see cref="PartyComponentDirectory.CheckScope(IActivityMonitor, string, System.Collections.Generic.IReadOnlyCollection{PartyComponentInfo}, Func{Type, bool}, Func{Type, bool})"/>.
///   </item>
/// </list>
/// </summary>
[ReaDI]
public sealed class PartyClientEngineAttributeImpl : EngineAttributeImpl<ICachedType, PartyClientEngineAttribute>
{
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
        foreach( var party in check.Parties )
        {
            using( monitor.OpenTrace( $"Checking the clients of the party of {app}{(party.Instance != null ? $" for its {party.Instance}" : "")}." ) )
            {
                // The clients are declared by the root party only (read by their model, as the run time reads them).
                if( !PartyClientAppBuilderContributor.TryReadClients( monitor, party.Resolution.Local.Anchor, out var clients ) || clients == null ) continue;
                foreach( var (clientName, client) in clients.Clients )
                {
                    var features = client.Features;
                    var scope = clientFeatures.Where( f => check.IsMember( clientName, f.ComponentType )
                                                           && PartyConfigurationCheck.IsActive( f, features.TryGetSlot( f.FeatureName ) ) )
                                              .ToList();
                    PartyComponentDirectory.CheckScope( monitor, $"the client '{clientName}'", scope, check.Analysis.MultipleAbstractions.Contains, party.RootDrivers.Contains );
                    // An option of a client feature may require a party feature or another feature of the client.
                    var active = party.RootDrivers.Concat( scope.Select( f => f.ComponentType ) ).ToHashSet();
                    foreach( var k in features.Values )
                    {
                        if( PartyConfigurationCheck.IsFalse( k ) ) continue;
                        var f = clientFeatures.FirstOrDefault( i => string.Equals( i.FeatureName, k.Key, StringComparison.OrdinalIgnoreCase ) );
                        if( f == null ) continue;
                        if( !check.IsMember( clientName, f.ComponentType ) )
                        {
                            PartyConfigurationCheck.TypesDriveError( monitor, k.Path, $"the client feature '{f.ComponentType:N}' is not a member of the type set of the client '{clientName}'" );
                        }
                        else if( k.Value == null )
                        {
                            check.CheckOptions( monitor, f.ComponentType, clientName, name => k.TryGetSection( name ), active );
                        }
                    }
                }
            }
        }
    }
}
