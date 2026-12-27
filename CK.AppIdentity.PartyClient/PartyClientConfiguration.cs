using CK.Core;
using System;
using System.Collections.Generic;

namespace CK.AppIdentity;

/// <summary>
/// The configuration of the "PartyClient" feature of a local party: its clients, by name. A party declares its own
/// clients: they are read on its own section only (a "Defaults" can't declare a client).
/// <para>
/// The engine of the feature (CK.AppIdentity.PartyClient.Engine) reads it at build time (the type sets of the clients,
/// the contributors that build them) as the run time does.
/// </para>
/// </summary>
[ConfigurationModel( Defaults = DefaultsMode.None )]
public sealed class PartyClientConfiguration : IConfigurationModel
{
    /// <summary>
    /// The name of the feature: the key of its section in a local party ("Local:PartyClient").
    /// </summary>
    public const string FeatureName = "PartyClient";

    /// <summary>
    /// Gets the clients of the party: each key of the "PartyClient" section is a client.
    /// </summary>
    [ConfigurationEntries]
    public IReadOnlyDictionary<string, ClientConfiguration> Clients { get; init; } = new Dictionary<string, ClientConfiguration>();
}

/// <summary>
/// The configuration of a client of a local party: its type set and its client features (the other keys of its section).
/// </summary>
[ConfigurationModel]
public sealed class ClientConfiguration : IConfigurationModel
{
    /// <summary>
    /// Gets the types of the client (its type set): the build reads them (a host ignores them). A single string is one
    /// assembly qualified type name.
    /// </summary>
    [ConfigurationTypeNames]
    public IReadOnlyList<string>? Types { get; init; }

    /// <summary>
    /// Gets the types excluded from the type set of the client: the build reads them (a host ignores them). A single string
    /// is one assembly qualified type name.
    /// </summary>
    [ConfigurationTypeNames]
    public IReadOnlyList<string>? ExcludedTypes { get; init; }

    /// <summary>
    /// Gets the client features that are written: a feature is declared by <c>true</c> or by its section. The client has also
    /// the features that they require (see <see cref="GetEnabledFeatures(Func{string, IEnumerable{string}})"/>).
    /// </summary>
    [ConfigurationSectionKinds( "Client" )]
    public ConfigurationSlots Features { get; init; } = ConfigurationSlots.Empty;

    /// <summary>
    /// Gets the features that the client has: the written ones that are not <c>false</c> and, transitively, the client
    /// features that they require: "NgApp" is enough to have "TypeScript". A required feature that is written <c>false</c>
    /// is not enabled: the check of the requirements reports it.
    /// <para>
    /// This is the only definition of the features of a client: the build and the run time use it.
    /// </para>
    /// </summary>
    /// <param name="getRequired">
    /// Gives the names of the client features that a feature requires (its <c>[Requires&lt;T&gt;]</c> to a client feature:
    /// never a party feature nor an abstraction). Empty for an unknown name.
    /// </param>
    /// <returns>
    /// The names of the features. The value is null for a written one, the name of the feature that requires it otherwise.
    /// </returns>
    public IReadOnlyDictionary<string, string?> GetEnabledFeatures( Func<string, IEnumerable<string>> getRequired )
    {
        Throw.CheckNotNullArgument( getRequired );
        var result = new Dictionary<string, string?>( StringComparer.OrdinalIgnoreCase );
        var queue = new Queue<string>();
        foreach( var s in Features.Values )
        {
            if( !string.Equals( s.Value, "false", StringComparison.OrdinalIgnoreCase ) && result.TryAdd( s.Key, null ) ) queue.Enqueue( s.Key );
        }
        while( queue.TryDequeue( out var name ) )
        {
            foreach( var r in getRequired( name ) )
            {
                // A written one is already here, or it is false.
                if( Features.TryGetSlot( r ) == null && result.TryAdd( r, name ) ) queue.Enqueue( r );
            }
        }
        return result;
    }
}
