using CK.Core;
using Microsoft.Extensions.Configuration;
using System.Collections.Generic;

namespace CK.AppIdentity;

/// <summary>
/// The configuration of a remote party: an entry of <c>"Remotes"</c>, keyed by its party name. Its keys that are not
/// described here are its features (its <see cref="Features"/>).
/// <para>
/// A remote is in the domain and the environment of its level (the application or its tenant domain) unless it writes
/// them. An external party is in the domain "External": it may have an <see cref="Address"/> or not, its environment is
/// mostly irrelevant.
/// </para>
/// <para>
/// An entry with <see cref="InstanceCount"/>, <see cref="Instances"/> or <see cref="MaxInstanceCount"/> is a template:
/// one remote per instance, its placeholders resolved (see <see cref="RemotePartyTemplate"/>). The configuration of an
/// instance is the one of its template, resolved.
/// </para>
/// </summary>
public sealed class RemotePartyConfiguration : IConfigurationModel
{
    /// <summary>
    /// Gets the full name of the remote: <c>"Domain/$Party/#Environment"</c>. When it is written, <see cref="DomainName"/>
    /// can't be, nor the parts it gives.
    /// </summary>
    [ConfigurationNoDefaults]
    public string? FullName { get; init; }

    /// <summary>
    /// Gets the domain name of the remote, when <see cref="FullName"/> doesn't give it. Defaults to the domain of its level.
    /// </summary>
    [ConfigurationNoDefaults]
    public string? DomainName { get; init; }

    /// <summary>
    /// Gets the party name of the remote, when it differs from its key (a template: "$Worker-{Name}").
    /// </summary>
    [ConfigurationNoDefaults]
    public string? PartyName { get; init; }

    /// <summary>
    /// Gets the environment name of the remote, when <see cref="FullName"/> doesn't give it. Defaults to the environment
    /// of its level.
    /// </summary>
    [ConfigurationNoDefaults]
    public string? EnvironmentName { get; init; }

    /// <summary>
    /// Gets the address of the remote: where it can be reached. The party that declares the address initiates the
    /// communication (the client), the other side listens (the server). Null if this application can't reach the remote
    /// (it is a server that accepts the remote as a client). Each deployment writes it.
    /// </summary>
    [ConfigurationNoDefaults]
    [ConfigurationPerDeployment]
    public string? Address { get; init; }

    /// <summary>
    /// Gets the default assembly of the party: see the <c>AssemblyConfiguration</c> of CK.Configuration.
    /// </summary>
    public string? DefaultAssembly { get; init; }

    /// <summary>
    /// Gets the allowed assemblies of the party: see the <c>AssemblyConfiguration</c> of CK.Configuration.
    /// </summary>
    public IConfiguration? Assemblies { get; init; }

    /// <summary>
    /// Gets the number of instances of a template: "{Index}" is 1 to this count.
    /// </summary>
    [ConfigurationNoDefaults]
    public int? InstanceCount { get; init; }

    /// <summary>
    /// Gets the names of the instances of a template: "{Name}" is each name ("{Index}" its position).
    /// </summary>
    [ConfigurationNoDefaults]
    public IReadOnlyList<string>? Instances { get; init; }

    /// <summary>
    /// Gets the maximal number of instances of an Opened template: its dynamic instances, after the configured ones, are
    /// accepted up to this count.
    /// </summary>
    [ConfigurationNoDefaults]
    public int? MaxInstanceCount { get; init; }

    /// <summary>
    /// Gets whether this entry is a template: it has <see cref="InstanceCount"/>, <see cref="Instances"/> or
    /// <see cref="MaxInstanceCount"/>.
    /// </summary>
    public bool IsTemplate => InstanceCount.HasValue || Instances != null || MaxInstanceCount.HasValue;

    /// <summary>
    /// Gets the features declared by the remote itself: its keys that are the keys of the party features of the App (the
    /// symmetric features and the Remote side of the asymmetric ones, "XXXRemote"). Their owner is the anchor of their
    /// readings: a feature is also pulled from the "Defaults" above the remote.
    /// </summary>
    [ConfigurationSectionKinds( "Party", "Remote" )]
    public ConfigurationSlots Features { get; init; } = ConfigurationSlots.Empty;
}
