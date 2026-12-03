using CK.Core;
using System.Collections.Generic;
using System.Collections.Immutable;

namespace CK.AppIdentity;

/// <summary>
/// The configuration of a tenant domain: an entry of <c>"Tenants"</c>, keyed by its party name, that is the last part of
/// its domain (<c>"Acme"</c> is <c>"{the domain of the application}/Acme/$Acme"</c> unless it writes its domain). A
/// tenant domain is a local party (its <see cref="Local"/>) with its own remotes; its <c>"Defaults"</c> are pulled by the
/// parties below it. A tenant below a tenant is written in the <c>"Tenants"</c> of the application, with its domain.
/// <para>
/// An entry with <see cref="InstanceCount"/>, <see cref="Instances"/> or <see cref="MaxInstanceCount"/> is a template:
/// one tenant domain per instance (see <see cref="TenantDomainTemplate"/>).
/// </para>
/// </summary>
public sealed class TenantConfiguration : IConfigurationModel
{
    /// <summary>
    /// Gets the full name of the tenant domain: <c>"Domain/$Party/#Environment"</c> (its party is the last part of its
    /// domain). When it is written, <see cref="DomainName"/> can't be.
    /// </summary>
    [ConfigurationNoDefaults]
    public string? FullName { get; init; }

    /// <summary>
    /// Gets the domain name of the tenant domain: its last part is its party name. Defaults to
    /// <c>"{the domain of the application}/{key}"</c>.
    /// </summary>
    [ConfigurationNoDefaults]
    public string? DomainName { get; init; }

    /// <summary>
    /// Gets the environment name, when <see cref="FullName"/> doesn't give it. Defaults to the environment of the
    /// application.
    /// </summary>
    [ConfigurationNoDefaults]
    public string? EnvironmentName { get; init; }

    /// <summary>
    /// Gets the configuration of the local party of the tenant domain.
    /// </summary>
    public LocalPartyConfiguration Local { get; init; } = new LocalPartyConfiguration();

    /// <summary>
    /// Gets the remotes of the tenant domain, keyed by their party name: they are in its domain and its environment unless
    /// they write them.
    /// </summary>
    public IReadOnlyDictionary<string, RemotePartyConfiguration> Remotes { get; init; } = ImmutableDictionary<string, RemotePartyConfiguration>.Empty;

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
    /// Gets the maximal number of instances of an Opened template: its run-time instances are created by the
    /// application, each one named by its creator.
    /// </summary>
    [ConfigurationNoDefaults]
    public int? MaxInstanceCount { get; init; }

    /// <summary>
    /// Gets whether this entry is a template: it has <see cref="InstanceCount"/>, <see cref="Instances"/> or
    /// <see cref="MaxInstanceCount"/>.
    /// </summary>
    public bool IsTemplate => InstanceCount.HasValue || Instances != null || MaxInstanceCount.HasValue;
}
