using CK.Core;
using Microsoft.Extensions.Configuration;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CK.AppIdentity;

/// <summary>
/// Reads the parties of a configuration: the local parties, the remotes and the tenant domains, the instances of their
/// templates. The full names are unique regardless of the case.
/// </summary>
sealed class PartyReader
{
    readonly IActivityMonitor _monitor;
    readonly AppIdentityModels _models;
    // The full names and the path of the party that has it.
    readonly Dictionary<string, string> _fullNames;

    public PartyReader( IActivityMonitor monitor, AppIdentityModels models )
    {
        _monitor = monitor;
        _models = models;
        _fullNames = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
    }

    public IActivityMonitor Monitor => _monitor;

    public AppIdentityModels Models => _models;

    public void AddFullName( NormalizedPath fullName, string path ) => _fullNames.Add( fullName, path );

    // Checks the full name unicity in this whole configuration (only when the names have been successfully read).
    bool CheckFullName( NormalizedPath fullName, string path )
    {
        if( _fullNames.TryGetValue( fullName, out var exists ) )
        {
            _monitor.Error( $"Duplicate party definition '{path}': '{fullName}' is already defined by '{exists}'." );
            return false;
        }
        _fullNames.Add( fullName, path );
        return true;
    }

    /// <summary>
    /// Reads a model from its section (the instance of a template, a dynamic remote): the structure, without "Defaults".
    /// </summary>
    public T? ReadModel<T>( ConfigurationModelDescription description, ImmutableConfigurationSection section ) where T : class
    {
        var collector = new UserMessageCollector( new CurrentCultureInfo( new TranslationService(), NormalizedCultureInfo.CodeDefault ) );
        var model = (T?)ConfigurationModelReader.TryRead( description, [section], section.Path, collector );
        collector.DumpLogs( _monitor );
        return model;
    }

    // A section for a model created by code (no section): its path, no lookup parent.
    static ImmutableConfigurationSection EmptySection( string path ) => new ImmutableConfigurationSection( new MutableConfigurationSection( path ) );

    /// <summary>
    /// Gets the parent section of a section that has its lookup parents (a section of the configuration below its root).
    /// </summary>
    public static ImmutableConfigurationSection? GetParent( ImmutableConfigurationSection s )
    {
        var parentPath = ConfigurationPath.GetParentPath( s.Path );
        if( parentPath == null ) return null;
        var key = ConfigurationPath.GetSectionKey( parentPath );
        return s.LookupAllSection( key, skipSectionsOnThisPath: false ).FirstOrDefault( p => p.Path == parentPath );
    }

    public ResolvedLocal? ReadLocal( LocalPartyConfiguration local, string levelPath )
    {
        // The "Local" section, even missing: the "Defaults" above it apply.
        var anchor = local.Features.Owner ?? EmptySection( ConfigurationPath.Combine( levelPath, "Local" ) );
        var assemblies = AssemblyConfiguration.Resolve( _monitor, anchor );
        return assemblies != null ? new ResolvedLocal( local, anchor, assemblies ) : null;
    }

    public bool ReadRemotes( IReadOnlyDictionary<string, RemotePartyConfiguration> remotes,
                             string levelPath,
                             string domainName,
                             string environmentName,
                             List<ResolvedRemote> collector,
                             List<RemotePartyTemplate> templates )
    {
        bool success = true;
        foreach( var (key, r) in remotes )
        {
            var path = r.Features.Owner?.Path ?? ConfigurationPath.Combine( levelPath, "Remotes", key );
            if( !CheckKey( key, path, "remote" ) )
            {
                success = false;
                continue;
            }
            success &= r.IsTemplate
                        ? RemotePartyTemplate.Read( this, key, r, path, domainName, environmentName, collector, templates )
                        : ReadRemote( key, r, path, domainName, environmentName, null, null, null, collector );
        }
        return success;
    }

    // The key of a remote or a tenant is its party name, without '$': the keys that start with '$' are the markers of the
    // files ("$LOCK", "$PER_DEPLOYMENT").
    bool CheckKey( string key, string path, string kind )
    {
        if( key.StartsWith( '$' ) )
        {
            _monitor.Error( $"Invalid '{path}': the key of a {kind} is its party name without '$' (\"{key.Substring( 1 )}\")." );
            return false;
        }
        return true;
    }

    /// <summary>
    /// Reads a remote (a configured one, the instance of a template or a dynamic one).
    /// </summary>
    /// <param name="key">Its key.</param>
    /// <param name="r">Its configuration.</param>
    /// <param name="path">Its path.</param>
    /// <param name="domainName">The domain of its level.</param>
    /// <param name="environmentName">The environment of its level.</param>
    /// <param name="defaultPartyName">The party name of the instance of a template (its pattern resolved), or null to use the key.</param>
    /// <param name="template">Its template.</param>
    /// <param name="instance">Its instance.</param>
    /// <param name="collector">The collector.</param>
    /// <returns>True on success, false on error.</returns>
    public bool ReadRemote( string key,
                            RemotePartyConfiguration r,
                            string path,
                            string domainName,
                            string environmentName,
                            string? defaultPartyName,
                            RemotePartyTemplate? template,
                            ConfigurationInstance? instance,
                            List<ResolvedRemote> collector )
    {
        bool success = PartyNames.TryRead( _monitor, path, r.FullName, r.DomainName, r.PartyName, r.EnvironmentName,
                                           domainName, defaultPartyName ?? key, environmentName, out var names );
        if( success ) success = CheckFullName( names.FullName, path );
        var anchor = r.Features.Owner ?? EmptySection( path );
        var assemblies = AssemblyConfiguration.Resolve( _monitor, anchor );
        if( assemblies == null ) success = false;
        if( success )
        {
            var p = new ResolvedRemote( r, names, anchor, assemblies!, template, instance );
            collector.Add( p );
            _monitor.Info( $"Found '{names.FullName}' {(names.DomainName == AppIdentityConfiguration.ExternalDomainName ? "external " : "")}remote party." );
        }
        return success;
    }

    public bool ReadTenants( IReadOnlyDictionary<string, TenantConfiguration> tenants,
                             string appDomainName,
                             string environmentName,
                             List<ResolvedTenant> collector,
                             List<TenantDomainTemplate> templates )
    {
        bool success = true;
        foreach( var (key, t) in tenants )
        {
            var path = ConfigurationPath.Combine( AppIdentityResolution.SectionName, "Tenants", key );
            if( !CheckKey( key, path, "tenant domain" ) )
            {
                success = false;
                continue;
            }
            success &= t.IsTemplate
                        ? TenantDomainTemplate.Read( this, key, t, path, appDomainName, environmentName, collector, templates )
                        : ReadTenant( key, t, path, appDomainName, environmentName, null, null, collector );
        }
        return success;
    }

    /// <summary>
    /// Reads a tenant domain (a configured one or the instance of a template): its names, its local party, its remotes.
    /// </summary>
    /// <param name="key">Its key (the pattern resolved for an instance): its party name, the last part of its domain.</param>
    /// <param name="t">Its configuration.</param>
    /// <param name="path">Its path.</param>
    /// <param name="appDomainName">The domain of the application.</param>
    /// <param name="environmentName">The environment of the application.</param>
    /// <param name="template">Its template.</param>
    /// <param name="instance">Its instance.</param>
    /// <param name="collector">The collector.</param>
    /// <returns>True on success, false on error.</returns>
    public bool ReadTenant( string key,
                            TenantConfiguration t,
                            string path,
                            string appDomainName,
                            string environmentName,
                            TenantDomainTemplate? template,
                            ConfigurationInstance? instance,
                            List<ResolvedTenant>? collector )
    {
        using var gLog = _monitor.OpenInfo( $"Found tenant domain '{path}'." );
        bool success = PartyNames.TryRead( _monitor, path, t.FullName, t.DomainName, null, t.EnvironmentName,
                                           $"{appDomainName}/{key}", key, environmentName, out var names );
        if( success )
        {
            // The party of a tenant domain is its key, the last part of its domain.
            var last = names.DomainName.AsSpan( names.DomainName.LastIndexOf( '/' ) + 1 );
            if( !names.PartyName.AsSpan( 1 ).Equals( key, StringComparison.OrdinalIgnoreCase )
                || !last.Equals( key, StringComparison.OrdinalIgnoreCase ) )
            {
                _monitor.Error( $"Invalid tenant domain '{path}': '{names.FullName}' must have the party '${key}', the last part of its domain (the key of a tenant domain is its party name)." );
                success = false;
            }
            else success = CheckFullName( names.FullName, path );
        }
        var local = ReadLocal( t.Local, path );
        success &= local != null;
        var remotes = new List<ResolvedRemote>();
        var remoteTemplates = new List<RemotePartyTemplate>();
        success &= ReadRemotes( t.Remotes, path, names.DomainName, names.EnvironmentName, remotes, remoteTemplates );
        if( success && collector != null )
        {
            collector.Add( new ResolvedTenant( t, names, local!, remotes, remoteTemplates, template, instance ) );
        }
        return success;
    }

    /// <summary>
    /// Reads a tenant domain into a new one (the instance of a template).
    /// </summary>
    public ResolvedTenant? ReadTenant( string key,
                                       TenantConfiguration t,
                                       string path,
                                       string appDomainName,
                                       string environmentName,
                                       TenantDomainTemplate template,
                                       ConfigurationInstance instance )
    {
        var c = new List<ResolvedTenant>( 1 );
        return ReadTenant( key, t, path, appDomainName, environmentName, template, instance, c ) ? c[0] : null;
    }
}
