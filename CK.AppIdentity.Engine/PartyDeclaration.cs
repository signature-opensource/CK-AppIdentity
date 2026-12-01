using CK.AppIdentity;
using CK.Core;
using System.Collections.Generic;
using System.Linq;

namespace CK.Setup;

/// <summary>
/// The party that the configuration of an App declares (the section of the App in the "ckonf.json"): its keys are the
/// ones of the root of an AppIdentity configuration (<see cref="ApplicationIdentityServiceConfiguration.RootKeys"/>:
/// "FullName", "Local", "Parties"...), directly in the App. The App builder (<see cref="AppIdentityAppBuilderContributor"/>)
/// and the engine (<see cref="PartyConfigurationCheck"/>) read it the same way.
/// </summary>
sealed class PartyDeclaration
{
    readonly List<(ConfigurationInstance? Instance, ApplicationIdentityServiceConfiguration Configuration)> _parties = new();

    PartyDeclaration( ImmutableConfigurationSection section, IReadOnlyList<ImmutableConfigurationSection> keys )
    {
        Section = section;
        Keys = keys;
    }

    /// <summary>
    /// Gets the configuration of the party alone (the other keys of the App are not its own), with the paths of the
    /// "ckonf.json" (for the errors).
    /// </summary>
    public ImmutableConfigurationSection Section { get; }

    /// <summary>
    /// Gets the keys of the party in the section of the App.
    /// </summary>
    public IReadOnlyList<ImmutableConfigurationSection> Keys { get; }

    /// <summary>
    /// Gets the unresolved party name of a fleet App ("$Trolley-{Name}"): the name of the type set that its instances
    /// share. Null when the App is not a fleet.
    /// </summary>
    public string? RootSetName { get; private set; }

    /// <summary>
    /// Gets the valid parties: the party of the App or, for a fleet App ("InstanceCount", "Instances" or
    /// "MaxInstanceCount"), the party of each checked instance (see <see cref="AppIdentityAppBuilderContributor.CheckedInstances"/>),
    /// its placeholders resolved.
    /// </summary>
    public IReadOnlyList<(ConfigurationInstance? Instance, ApplicationIdentityServiceConfiguration Configuration)> Parties => _parties;

    /// <summary>
    /// Reads and validates the party of an App (<see cref="ApplicationIdentityServiceConfiguration"/>: the party of the App
    /// name is the default party name).
    /// </summary>
    /// <param name="monitor">The monitor that receives the errors.</param>
    /// <param name="app">The section of the App.</param>
    /// <param name="appName">The name of the App ("$Front", "Customers.$Acme").</param>
    /// <param name="appDisplay">How the errors name the App ("App '$Front'").</param>
    /// <param name="hostProjectPath">
    /// The folder of the host project (its content root): a relative "StoreRootPath" is resolved against it. Null when it
    /// is unknown: a relative "StoreRootPath" is then an error.
    /// </param>
    /// <param name="declaration">The declaration. Null when the App has no key of a party: it is not a party.</param>
    /// <returns>True on success, false on error (errors are logged).</returns>
    public static bool TryRead( IActivityMonitor monitor,
                                ImmutableConfigurationSection app,
                                string appName,
                                string appDisplay,
                                string? hostProjectPath,
                                out PartyDeclaration? declaration )
    {
        declaration = null;
        var keys = app.GetChildren().Where( c => ApplicationIdentityServiceConfiguration.RootKeys.Contains( c.Key ) ).ToList();
        if( keys.Count == 0 ) return true;
        var party = new MutableConfigurationSection( app.Path );
        foreach( var k in keys ) Copy( party, k.Key, k );
        var section = new ImmutableConfigurationSection( party );
        var d = declaration = new PartyDeclaration( section, keys );
        // A fleet App: its party is validated for each instance (and the first dynamic one of an Opened fleet), its
        // placeholders resolved; the instances share the type sets, named after the templates ("$Trolley-{Name}").
        if( !ConfigurationTemplate.TryReadInstances( monitor, app, AppIdentityAppBuilderContributor.PlaceholderName( appName ), out var instances ) )
        {
            return false;
        }
        var checkedInstances = AppIdentityAppBuilderContributor.CheckedInstances( instances );
        if( checkedInstances != null )
        {
            var rootSetName = AppIdentityAppBuilderContributor.RawPartyName( section ) ?? $"{AppIdentityAppBuilderContributor.PartyOf( appName )}-{{Name}}";
            if( checkedInstances.Count == 0
                || !ConfigurationTemplate.TryResolve( monitor, rootSetName, section.Path, checkedInstances[0], [], out var r )
                || r == rootSetName )
            {
                monitor.Error( $"The party name '{rootSetName}' of the fleet {appDisplay} must use the \"{{Name}}\" or \"{{Index}}\" placeholder: its instances are different parties." );
                return false;
            }
            d.RootSetName = rootSetName;
        }
        bool success = true;
        using( monitor.OpenInfo( checkedInstances == null ? $"Checking the party of {appDisplay}." : $"Checking the {checkedInstances.Count} instances of the party of {appDisplay}." ) )
        {
            foreach( var i in (IEnumerable<ConfigurationInstance?>?)checkedInstances ?? [null] )
            {
                var s = section;
                var defaultPartyName = AppIdentityAppBuilderContributor.PartyOf( appName ).TrimStart( '$' );
                if( i != null )
                {
                    s = ConfigurationTemplate.Instantiate( monitor, section, i );
                    ConfigurationTemplate.TryResolve( monitor, d.RootSetName!, section.Path, i, [], out defaultPartyName );
                    defaultPartyName = defaultPartyName.TrimStart( '$' );
                }
                var c = s != null
                        ? ApplicationIdentityServiceConfiguration.Create( monitor, s, defaultPartyName: defaultPartyName, basePath: hostProjectPath )
                        : null;
                if( c == null )
                {
                    monitor.Error( i == null ? $"Invalid party in {appDisplay}." : $"Invalid party in {appDisplay} for its {i}." );
                    success = false;
                }
                else d._parties.Add( (i, c) );
            }
        }
        return success;

        // In the order of the configuration (the order of the declared clients is the one of the file).
        static void Copy( MutableConfigurationSection target, string path, ImmutableConfigurationSection s )
        {
            if( s.Value != null ) target[path] = s.Value;
            foreach( var c in s.GetChildren() ) Copy( target, $"{path}:{c.Key}", c );
        }
    }
}
