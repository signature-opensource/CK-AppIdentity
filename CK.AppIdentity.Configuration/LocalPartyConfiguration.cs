using CK.Core;
using Microsoft.Extensions.Configuration;

namespace CK.AppIdentity;

/// <summary>
/// The configuration of a local party: the <c>"Local"</c> section of the application or of a tenant domain. Its keys
/// that are not described here are its features (its <see cref="Features"/>): <c>true</c> or its section declares a
/// feature, <c>false</c> turns off a feature that is allowed by default.
/// </summary>
public sealed class LocalPartyConfiguration : IConfigurationModel
{
    /// <summary>
    /// Gets the public URL of the local party: the one it states in its description (<c>PartyDescription.PublicUrl</c>),
    /// when its HTTP endpoints are not reached directly (a reverse proxy). A public URL is the one of its party: it can't be
    /// in a "Defaults".
    /// </summary>
    [ConfigurationNoDefaults]
    public string? PublicUrl { get; init; }

    /// <summary>
    /// Gets the default assembly of the party: see the <c>AssemblyConfiguration</c> of CK.Configuration (combined along
    /// the "Defaults" above the party).
    /// </summary>
    public string? DefaultAssembly { get; init; }

    /// <summary>
    /// Gets the allowed assemblies of the party: see the <c>AssemblyConfiguration</c> of CK.Configuration (combined along
    /// the "Defaults" above the party).
    /// </summary>
    public IConfiguration? Assemblies { get; init; }

    /// <summary>
    /// Gets the features declared by the party itself: its keys that are the keys of the party features of the App (the
    /// symmetric features and the Local side of the asymmetric ones). Their owner is the anchor of their readings: a feature
    /// is also pulled from the "Defaults" above the party.
    /// </summary>
    [ConfigurationSectionKinds( "Party", "Local" )]
    public ConfigurationSlots Features { get; init; } = ConfigurationSlots.Empty;
}
