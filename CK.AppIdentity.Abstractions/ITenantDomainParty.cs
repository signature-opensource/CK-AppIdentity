using CK.Core;
using Microsoft.Extensions.Configuration;
using System.Runtime.CompilerServices;

namespace CK.AppIdentity;

/// <summary>
/// A tenant domain party is both a <see cref="IOwnedParty"/> (owned by the root <see cref="IApplicationIdentityService"/>)
/// and a local party.
/// </summary>
public interface ITenantDomainParty : IOwnedParty, ILocalParty
{
    /// <summary>
    /// Gets the configuration of this tenant domain: its entry of "Tenants" (the one of its instance, resolved, for the
    /// instance of a template).
    /// </summary>
    TenantConfiguration Configuration { get; }

    /// <summary>
    /// Gets the template of this tenant domain when it is one of its instances, null otherwise.
    /// </summary>
    TenantDomainTemplate? Template { get; }

    /// <summary>
    /// Gets the instance of the <see cref="Template"/> that this tenant domain is, null when it is not the instance of a
    /// template.
    /// </summary>
    ConfigurationInstance? Instance { get; }

    /// <summary>
    /// Gets whether this tenant domain is a run-time instance of an Opened template: it is not configured, it has been
    /// created at run time (its index is kept in its store: see <see cref="TenantDomainTemplate"/>).
    /// </summary>
    bool IsDynamicInstance { get; }

    /// <summary>
    /// Gets the owner that is the root <see cref="IApplicationIdentityService"/>.
    /// </summary>
    new IApplicationIdentityService Owner { get; }

}
