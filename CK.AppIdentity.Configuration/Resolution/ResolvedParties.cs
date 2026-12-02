using CK.Core;
using System.Collections.Generic;

namespace CK.AppIdentity;

/// <summary>
/// A local party, resolved: its configuration and the anchor of the readings of its features (its "Local" section, even
/// missing: the "Defaults" above it apply).
/// </summary>
sealed class ResolvedLocal
{
    public ResolvedLocal( LocalPartyConfiguration configuration, ImmutableConfigurationSection anchor, AssemblyConfiguration assemblies )
    {
        Configuration = configuration;
        Anchor = anchor;
        Assemblies = assemblies;
    }

    public LocalPartyConfiguration Configuration { get; }

    public ImmutableConfigurationSection Anchor { get; }

    public AssemblyConfiguration Assemblies { get; }
}

/// <summary>
/// A remote, resolved: its configuration (the one of its instance for a template), its names and the anchor of the
/// readings of its features (its section).
/// </summary>
sealed class ResolvedRemote
{
    public ResolvedRemote( RemotePartyConfiguration configuration,
                           PartyNames names,
                           ImmutableConfigurationSection anchor,
                           AssemblyConfiguration assemblies,
                           RemotePartyTemplate? template,
                           ConfigurationInstance? instance )
    {
        Configuration = configuration;
        Names = names;
        Anchor = anchor;
        Assemblies = assemblies;
        Template = template;
        Instance = instance;
    }

    public RemotePartyConfiguration Configuration { get; }

    public PartyNames Names { get; }

    public ImmutableConfigurationSection Anchor { get; }

    public AssemblyConfiguration Assemblies { get; }

    public RemotePartyTemplate? Template { get; }

    public ConfigurationInstance? Instance { get; }

    public override string ToString() => Names.FullName;
}

/// <summary>
/// A tenant domain, resolved: its configuration (the one of its instance for a template), its names, its local party and
/// its remotes.
/// </summary>
sealed class ResolvedTenant
{
    public ResolvedTenant( TenantConfiguration configuration,
                           PartyNames names,
                           ResolvedLocal local,
                           List<ResolvedRemote> remotes,
                           List<RemotePartyTemplate> remoteTemplates,
                           TenantDomainTemplate? template,
                           ConfigurationInstance? instance )
    {
        Configuration = configuration;
        Names = names;
        Local = local;
        Remotes = remotes;
        RemoteTemplates = remoteTemplates;
        Template = template;
        Instance = instance;
    }

    public TenantConfiguration Configuration { get; }

    public PartyNames Names { get; }

    public ResolvedLocal Local { get; }

    public List<ResolvedRemote> Remotes { get; }

    public List<RemotePartyTemplate> RemoteTemplates { get; }

    public TenantDomainTemplate? Template { get; }

    public ConfigurationInstance? Instance { get; }

    public override string ToString() => Names.FullName;
}
