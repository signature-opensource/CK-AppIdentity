using CK.AppIdentity;
using CK.Core;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CK.Setup;

/// <summary>
/// A party as the configuration of an App declares it: a local party (the root party, a tenant domain), a remote, or a
/// template of them (its instances are configured by it: the template is the party here). Its features are read along
/// their levels (its own section, then the "Defaults" above it), as the run time reads them.
/// <para>
/// The App builder declares the kinds of the sections of the parties (<see cref="Kinds"/>, see
/// <c>AppConfiguration.DeclareSectionKinds</c>) and reads the Compile views of their features with it; the engines read
/// the configuration of the parties with it (see <see cref="PartyConfigurationCheck.CheckedParty.Resolution"/>).
/// </para>
/// </summary>
public sealed class PartySection
{
    PartySection( PartyFeatureConfiguration features, string[] kinds )
    {
        Features = features;
        Kinds = kinds;
    }

    /// <summary>
    /// Gets the configuration of the features of the party: its section (the anchor), its own feature keys and the
    /// "Defaults" above it.
    /// </summary>
    public PartyFeatureConfiguration Features { get; }

    /// <summary>
    /// Gets the configuration path of the party's section.
    /// </summary>
    public string Path => Features.Path;

    /// <summary>
    /// Gets the kinds of the party's section: "Party", then "Local" for a local party (with "TenantDomain" for a tenant
    /// domain, "TenantTemplate" for a tenant template) or "Remote" for a remote (with "RemoteTemplate" for a remote
    /// template, "OpenedRemoteTemplate" for an Opened one).
    /// </summary>
    public IReadOnlyList<string> Kinds { get; }

    /// <summary>
    /// Gets whether the party is a local party (the root party, a tenant domain or a tenant template). Otherwise, it is a
    /// remote (or a remote template).
    /// </summary>
    public bool IsLocal => Kinds.Contains( "Local" );

    /// <summary>
    /// Gets whether the party is a template (a tenant template, a remote template).
    /// </summary>
    public bool IsTemplate => Kinds.Contains( "TenantTemplate" ) || Kinds.Contains( "RemoteTemplate" );

    /// <summary>
    /// Gets the parties that a resolved configuration declares, each section once: its root party first, its remotes
    /// and remote templates, then each tenant domain (or tenant template) with its remotes. A template without section
    /// is skipped (it is not configured).
    /// </summary>
    /// <param name="c">The resolved configuration.</param>
    /// <param name="tracker">The tracker of the readings (a new one by default: the build doesn't report them).</param>
    /// <returns>The parties.</returns>
    public static IReadOnlyList<PartySection> GetAll( AppIdentityResolution c, ConfigurationAccessTracker? tracker = null )
    {
        Throw.CheckNotNullArgument( c );
        tracker ??= new ConfigurationAccessTracker();
        var result = new List<PartySection>();
        var paths = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
        Add( c.Local.Anchor, c.Local.Configuration.Features, "Party", "Local" );
        AddRemotes( c.Remotes, c.RemoteTemplates );
        foreach( var t in c.Tenants )
        {
            if( t.Template != null )
            {
                var local = t.Template.Configuration.Local.Features;
                Add( local.Owner, local, "Party", "Local", "TenantDomain", "TenantTemplate" );
            }
            else
            {
                Add( t.Local.Anchor, t.Local.Configuration.Features, "Party", "Local", "TenantDomain" );
            }
            AddRemotes( t.Remotes, t.RemoteTemplates );
        }
        foreach( var t in c.TenantTemplates )
        {
            var local = t.Configuration.Local.Features;
            Add( local.Owner, local, "Party", "Local", "TenantDomain", "TenantTemplate" );
        }
        return result;

        void AddRemotes( IEnumerable<ResolvedRemote> remotes, IEnumerable<RemotePartyTemplate> opened )
        {
            foreach( var r in remotes )
            {
                if( r.Template == null )
                {
                    Add( r.Anchor, r.Configuration.Features, "Party", "Remote" );
                }
                else
                {
                    AddTemplate( r.Template );
                }
            }
            foreach( var t in opened ) AddTemplate( t );
        }

        void AddTemplate( RemotePartyTemplate t )
        {
            var features = t.Configuration.Features;
            if( t.Instances.IsOpened ) Add( features.Owner, features, "Party", "Remote", "RemoteTemplate", "OpenedRemoteTemplate" );
            else Add( features.Owner, features, "Party", "Remote", "RemoteTemplate" );
        }

        void Add( ImmutableConfigurationSection? anchor, ConfigurationSlots features, params string[] kinds )
        {
            if( anchor == null || !paths.Add( anchor.Path ) ) return;
            result.Add( new PartySection( new PartyFeatureConfiguration( anchor, features, tracker ), kinds ) );
        }
    }

    /// <inheritdoc />
    public override string ToString() => $"{Path} ({string.Join( ", ", Kinds )})";
}
