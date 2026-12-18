using CK.Core;
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace CK.AppIdentity;

/// <summary>
/// A tenant template: an entry of <c>"Tenants"</c> with <c>"InstanceCount"</c>, <c>"Instances"</c> or <c>"MaxInstanceCount"</c>
/// (see <see cref="ConfigurationTemplate"/>): one tenant domain per instance. Its key is the party name of its instances,
/// with its placeholders (<c>"Shop-{Name}"</c>). The qualifier of its placeholders is <see cref="QualifierName"/>
/// (<c>"{Tenant.Name}"</c>, <c>"{Tenant.Index}"</c>) in its inner templates.
/// <para>
/// A Closed template is expanded at start: its instances are configured tenant domains. An Opened one
/// (<see cref="ConfigurationTemplateInstances.IsOpened"/>) is kept: its configured instances are expanded, and its
/// run-time instances are created by the application, each one named by its creator
/// (<see cref="ConfigurationTemplateInstances.CreateDynamic(int, string)"/>): its party is <c>{DomainPrefix}/{Name}/${Name}</c>.
/// </para>
/// <para>
/// An Opened tenant template is keyed <c>"{Name}"</c>, with a <c>"DomainName"</c> that ends with <c>"/{Name}"</c> (the
/// default domain <c>"{the domain of the application}/{Name}"</c> does), not a <c>"FullName"</c>: the template owns its
/// <see cref="DomainPrefix"/>, no other party of the System has its domain directly under it.
/// </para>
/// </summary>
public sealed class TenantDomainTemplate
{
    /// <summary>
    /// The qualifier of the placeholders of a tenant template in its inner templates: "Tenant" ("{Tenant.Index}").
    /// </summary>
    public const string QualifierName = "Tenant";

    // A placeholder of the index of the tenant: "{Tenant.Index}" or "{n+Tenant.Index}".
    static readonly Regex _tenantIndex = new Regex( @"\{(?:-?\d+\+)?Tenant\.Index\}", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase );

    readonly TenantConfiguration _configuration;
    readonly ImmutableConfigurationSection _section;
    readonly ImmutableConfigurationSection? _lookupParent;
    readonly AppIdentityModels _models;
    readonly ConfigurationTemplateInstances _instances;
    readonly string _key;
    readonly string _domainPrefix;
    readonly string _appDomainName;
    readonly string _environmentName;

    TenantDomainTemplate( TenantConfiguration configuration,
                          ImmutableConfigurationSection section,
                          ImmutableConfigurationSection? lookupParent,
                          AppIdentityModels models,
                          ConfigurationTemplateInstances instances,
                          string key,
                          string domainPrefix,
                          string appDomainName,
                          string environmentName )
    {
        _configuration = configuration;
        _section = section;
        _lookupParent = lookupParent;
        _models = models;
        _instances = instances;
        _key = key;
        _domainPrefix = domainPrefix;
        _appDomainName = appDomainName;
        _environmentName = environmentName;
    }

    /// <summary>
    /// Gets the configuration of the template, with its placeholders.
    /// </summary>
    public TenantConfiguration Configuration => _configuration;

    /// <summary>
    /// Gets the configured instances and the bound of the run-time ones.
    /// </summary>
    public ConfigurationTemplateInstances Instances => _instances;

    /// <summary>
    /// Gets the domain under which the tenant domains of this template are: "Sample/Auth3/Customers" for the domain
    /// "Sample/Auth3/Customers/{Name}". It names the template in its application (and in its System: see
    /// <see cref="TenantDomainTemplate"/>).
    /// </summary>
    public string DomainPrefix => _domainPrefix;

    /// <summary>
    /// Gets the party name of the template, with its placeholders: "${Name}". It names the type set of its tenant domains
    /// (one set per template): a tenant domain of this template uses it, never a set found by its own name.
    /// </summary>
    public string PartyNamePattern => '$' + _key;

    /// <summary>
    /// Gets the environment of the tenant domains of this template.
    /// </summary>
    public string EnvironmentName => _environmentName;

    /// <summary>
    /// Gets the full name of the tenant domain of an instance name: <c>{DomainPrefix}/{name}/${name}/{EnvironmentName}</c>.
    /// </summary>
    /// <param name="name">The name of the instance.</param>
    /// <returns>The full name of its tenant domain.</returns>
    public NormalizedPath GetFullName( string name ) => $"{_domainPrefix}/{name}/${name}/{_environmentName}";

    /// <summary>
    /// Creates the resolved tenant domain of an instance of this template: its placeholders resolved.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="instance">The instance (a configured or a run-time one).</param>
    /// <returns>The tenant domain or null on error.</returns>
    public ResolvedTenant? CreateInstance( IActivityMonitor monitor, ConfigurationInstance instance )
    {
        Throw.CheckNotNullArgument( monitor );
        Throw.CheckNotNullArgument( instance );
        return ReadInstance( monitor, new PartyReader( _models ), instance );
    }

    ResolvedTenant? ReadInstance( IActivityMonitor monitor, PartyReader reader, ConfigurationInstance instance )
    {
        var section = ConfigurationTemplate.Instantiate( monitor, _section, instance, _lookupParent );
        if( section == null ) return null;
        var model = reader.ReadModel<TenantConfiguration>( monitor, _models.Tenant, section );
        if( model == null ) return null;
        if( !ConfigurationTemplate.TryResolve( monitor, _key, section.Path, instance, [], out var key ) ) return null;
        var tenant = reader.ReadTenant( monitor, key, model, section.Path, _appDomainName, _environmentName, this, instance );
        if( tenant == null ) return null;
        var expected = GetFullName( instance.Name );
        if( _instances.IsOpened && !tenant.Names.FullName.Path.Equals( expected.Path, StringComparison.OrdinalIgnoreCase ) )
        {
            monitor.Error( $"The {instance} of the tenant template '{_section.Path}' is '{tenant.Names.FullName}': '{expected}' is expected." );
            return null;
        }
        return tenant;
    }

    // Reads a tenant template entry of "Tenants": its configured instances are read into the collector; an Opened one is
    // also collected (its first run-time instance is checked).
    internal static bool Read( IActivityMonitor monitor,
                               PartyReader reader,
                               string key,
                               TenantConfiguration configuration,
                               string path,
                               string appDomainName,
                               string environmentName,
                               List<ResolvedTenant> collector,
                               List<TenantDomainTemplate> templates )
    {
        // The section of the entry: the parent of its "Local" (always read, even missing, when the entry has a section).
        var section = configuration.Local.Features.Owner is { } local ? PartyReader.GetParent( local ) : null;
        if( section == null )
        {
            monitor.Error( $"The tenant template '{path}' has no configuration section: a template is configured." );
            return false;
        }
        if( !ConfigurationTemplate.TryReadInstances( monitor, section, QualifierName, out var instances ) ) return false;
        Throw.DebugAssert( instances != null );
        using var gLog = monitor.OpenInfo( instances.IsOpened
                                            ? $"Tenant template '{path}': {instances.Count} configured instance(s), at most {instances.MaxInstanceCount}."
                                            : $"Tenant template '{path}': {instances.Count} instance(s)." );
        bool success = CheckInnerParties( monitor, configuration, path );
        // The domain with its placeholders.
        string rawDomain;
        if( configuration.FullName != null )
        {
            var parts = configuration.FullName.Split( '/' );
            int iParty = Array.FindIndex( parts, p => p.StartsWith( '$' ) );
            rawDomain = iParty > 0 ? string.Join( '/', parts, 0, iParty ) : configuration.FullName;
        }
        else
        {
            rawDomain = configuration.DomainName ?? $"{appDomainName}/{key}";
        }
        string domainPrefix = rawDomain.Contains( '/' ) ? rawDomain.Substring( 0, rawDomain.LastIndexOf( '/' ) ) : string.Empty;
        if( instances.IsOpened )
        {
            // The names of the run-time instances are free: the domain ends with the name, the party is the name.
            if( configuration.FullName != null
                || !key.Equals( "{Name}", StringComparison.OrdinalIgnoreCase )
                || !rawDomain.EndsWith( "/{Name}", StringComparison.OrdinalIgnoreCase ) )
            {
                monitor.Error( $"The Opened tenant template '{path}' must be keyed \"{{Name}}\" and have a domain that ends with \"/{{Name}}\" (not a \"FullName\"): its run-time instances are named by their creator." );
                return false;
            }
            if( !CoreApplicationIdentity.IsValidDomainName( domainPrefix ) )
            {
                monitor.Error( $"The domain of the Opened tenant template '{path}' must be under a valid domain: '{domainPrefix}' is not." );
                return false;
            }
        }
        var template = new TenantDomainTemplate( configuration, section, PartyReader.GetParent( section ), reader.Models, instances, key, domainPrefix, appDomainName, environmentName );
        foreach( var i in instances )
        {
            var tenant = template.ReadInstance( monitor, reader, i );
            if( tenant == null ) success = false;
            else collector.Add( tenant );
        }
        if( !instances.IsOpened ) return success;
        // The run-time instances differ only by their index and their name: the first one is checked.
        if( instances.MaxInstanceCount > instances.Count )
        {
            var check = instances.CreateDynamic( instances.Count + 1, instances.IsConfiguredName( "DynamicCheck" ) ? "DynamicCheckTenant" : "DynamicCheck" );
            if( template.CreateInstance( monitor, check ) == null )
            {
                monitor.Error( $"Invalid run-time instance of the tenant template '{path}'." );
                success = false;
            }
        }
        if( success ) templates.Add( template );
        return success;
    }

    // The name of a remote of a tenant template can't use the index of the tenant (it changes with SetTenantIndex: the
    // party would change).
    static bool CheckInnerParties( IActivityMonitor monitor, TenantConfiguration template, string path )
    {
        bool success = true;
        foreach( var (key, r) in template.Remotes )
        {
            foreach( var (name, v) in new[] { ("key", (string?)key), ("FullName", r.FullName), ("DomainName", r.DomainName), ("PartyName", r.PartyName) } )
            {
                if( v != null && _tenantIndex.IsMatch( v ) )
                {
                    monitor.Error( $"The {name} of '{path}:Remotes:{key}' uses the index of the tenant ('{v}'): a party name can't change with the index of its tenant. Use \"{{Tenant.Name}}\"." );
                    success = false;
                }
            }
        }
        return success;
    }

    /// <summary>
    /// Overridden to return the domain prefix and the path of the template.
    /// </summary>
    /// <returns>A readable string.</returns>
    public override string ToString() => $"'{_domainPrefix}/{{Name}}' ({_section.Path})";
}
