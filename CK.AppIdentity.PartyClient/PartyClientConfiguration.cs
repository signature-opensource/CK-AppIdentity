using CK.Core;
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
    /// Gets the client features of the client: a feature is declared by <c>true</c> or by its section.
    /// </summary>
    [ConfigurationSectionKinds( "Client" )]
    public ConfigurationSlots Features { get; init; } = ConfigurationSlots.Empty;
}
