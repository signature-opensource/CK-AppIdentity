using CK.Core;
using System.Collections.Generic;
using System.Linq;

namespace CK.AppIdentity;

/// <summary>
/// A remote template: an entry of <c>"Remotes"</c> with <c>"InstanceCount"</c>, <c>"Instances"</c> or <c>"MaxInstanceCount"</c>
/// (see <see cref="ConfigurationTemplate"/>), one remote per instance. Its configured instances are expanded at start
/// (they are remotes of their local party, with this template as their template).
/// <para>
/// An Opened template (<see cref="ConfigurationTemplateInstances.IsOpened"/>) also accepts dynamic instances, numbered
/// after the configured ones up to <see cref="ConfigurationTemplateInstances.MaxInstanceCount"/> and named by their
/// index: an unknown caller whose full name matches the template is a candidate (it is trusted only by an approval), and
/// a dynamic instance whose identity is pinned in the store is created again at start.
/// </para>
/// </summary>
public sealed class RemotePartyTemplate
{
    readonly RemotePartyConfiguration _configuration;
    readonly ImmutableConfigurationSection _section;
    readonly ImmutableConfigurationSection? _lookupParent;
    readonly AppIdentityModels _models;
    readonly ConfigurationTemplateInstances _instances;
    readonly string _key;
    readonly string _partyNamePattern;
    readonly string _domainName;
    readonly string _environmentName;

    RemotePartyTemplate( RemotePartyConfiguration configuration,
                         ImmutableConfigurationSection section,
                         ImmutableConfigurationSection? lookupParent,
                         AppIdentityModels models,
                         ConfigurationTemplateInstances instances,
                         string key,
                         string partyNamePattern,
                         string domainName,
                         string environmentName )
    {
        _configuration = configuration;
        _section = section;
        _lookupParent = lookupParent;
        _models = models;
        _instances = instances;
        _key = key;
        _partyNamePattern = partyNamePattern;
        _domainName = domainName;
        _environmentName = environmentName;
    }

    /// <summary>
    /// Gets the configuration of the template, with its placeholders.
    /// </summary>
    public RemotePartyConfiguration Configuration => _configuration;

    /// <summary>
    /// Gets the address of the template (with its placeholders, resolved for each instance), null when it has none.
    /// </summary>
    public string? Address => _configuration.Address;

    /// <summary>
    /// Gets the configured instances and the bound of the dynamic ones.
    /// </summary>
    public ConfigurationTemplateInstances Instances => _instances;

    /// <summary>
    /// Gets the party name of the template, with its placeholders: "$Worker-{Name}".
    /// </summary>
    public string PartyNamePattern => _partyNamePattern;

    /// <summary>
    /// Gets whether an instance is a dynamic one: its index is above the configured instances.
    /// </summary>
    /// <param name="instance">The instance.</param>
    /// <returns>True for a dynamic instance.</returns>
    public bool IsDynamic( ConfigurationInstance instance ) => _instances.IsDynamicIndex( instance.Index );

    /// <summary>
    /// Finds the dynamic instance that a full name names (its party name is the <see cref="PartyNamePattern"/> resolved
    /// by a dynamic index within the bound). The configuration of the instance must then have this full name.
    /// </summary>
    /// <param name="fullName">The full name of a party.</param>
    /// <returns>The dynamic instance or null.</returns>
    public ConfigurationInstance? MatchDynamic( NormalizedPath fullName )
    {
        if( !_instances.IsOpened || fullName.Parts.Count < 3 ) return null;
        return _instances.MatchDynamic( _partyNamePattern, fullName.Parts[^2] );
    }

    /// <summary>
    /// Creates the resolved remote of an instance of this template: its placeholders resolved.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="instance">The instance (a configured or a dynamic one).</param>
    /// <returns>The remote or null on error.</returns>
    public ResolvedRemote? CreateInstance( IActivityMonitor monitor, ConfigurationInstance instance )
    {
        Throw.CheckNotNullArgument( monitor );
        Throw.CheckNotNullArgument( instance );
        var collector = new List<ResolvedRemote>( 1 );
        return ReadInstance( monitor, new PartyReader( _models ), instance, collector ) ? collector[0] : null;
    }

    bool ReadInstance( IActivityMonitor monitor, PartyReader reader, ConfigurationInstance instance, List<ResolvedRemote> collector )
    {
        var section = ConfigurationTemplate.Instantiate( monitor, _section, instance, _lookupParent );
        if( section == null ) return false;
        var model = reader.ReadModel<RemotePartyConfiguration>( monitor, _models.Remote, section );
        if( model == null ) return false;
        if( !ConfigurationTemplate.TryResolve( monitor, _partyNamePattern, section.Path, instance, [], out var partyName ) ) return false;
        return reader.ReadRemote( monitor, _key, model, section.Path, _domainName, _environmentName, partyName, this, instance, collector );
    }

    // Reads a template entry of "Remotes": its configured instances are read into the collector; an Opened template is
    // also collected (its first dynamic instance is checked).
    internal static bool Read( IActivityMonitor monitor,
                               PartyReader reader,
                               string key,
                               RemotePartyConfiguration configuration,
                               string path,
                               string domainName,
                               string environmentName,
                               List<ResolvedRemote> collector,
                               List<RemotePartyTemplate> templates )
    {
        var section = configuration.Features.Owner;
        if( section == null )
        {
            monitor.Error( $"The template '{path}' has no configuration section: a template is configured." );
            return false;
        }
        if( !ConfigurationTemplate.TryReadInstances( monitor, section, null, out var instances ) ) return false;
        Throw.DebugAssert( instances != null );
        var pattern = RawPartyName( configuration ) ?? '$' + key;
        if( !ConfigurationTemplate.HasPlaceholder( pattern ) )
        {
            monitor.Error( $"The party name '{pattern}' of the template '{path}' must use the \"{{Name}}\" or \"{{Index}}\" placeholder: its instances are different parties." );
            return false;
        }
        var template = new RemotePartyTemplate( configuration, section, PartyReader.GetParent( section ), reader.Models, instances, key, pattern, domainName, environmentName );
        using var gLog = monitor.OpenInfo( instances.IsOpened
                                            ? $"Party template '{path}': {instances.Count} configured instance(s), at most {instances.MaxInstanceCount}."
                                            : $"Party template '{path}': {instances.Count} instance(s)." );
        bool success = true;
        foreach( var i in instances )
        {
            success &= template.ReadInstance( monitor, reader, i, collector );
        }
        if( !instances.IsOpened ) return success;
        // The dynamic instances differ only by their index: the first one is checked.
        if( instances.MaxInstanceCount > instances.Count
            && template.CreateInstance( monitor, instances.CreateDynamic( instances.Count + 1 ) ) == null )
        {
            monitor.Error( $"Invalid dynamic instance of the template '{path}'." );
            return false;
        }
        if( success ) templates.Add( template );
        return success;
    }

    // The party name written by a template: its "PartyName", or the party of its "FullName" (a template's name has
    // placeholders: it is not parsed as a full name).
    static string? RawPartyName( RemotePartyConfiguration c )
    {
        var p = c.PartyName;
        if( !string.IsNullOrWhiteSpace( p ) ) return p[0] == '$' ? p : '$' + p;
        return c.FullName?.Split( '/' ).FirstOrDefault( part => part.StartsWith( '$' ) );
    }

    /// <summary>
    /// Overridden to return the path of the template and its party name.
    /// </summary>
    /// <returns>A readable string.</returns>
    public override string ToString() => $"'{_partyNamePattern}' ({_section.Path})";
}
