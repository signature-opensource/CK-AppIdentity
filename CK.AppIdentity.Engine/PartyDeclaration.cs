using CK.AppIdentity;
using CK.Core;
using System.Collections.Generic;
using System.Linq;

namespace CK.Setup;

/// <summary>
/// The party that the configuration of an App declares: the <c>"AppIdentity"</c> section of the App in the "ckonf.json"
/// (the one of the host's "appsettings.json"), the fleet keys ("InstanceCount", "Instances", "MaxInstanceCount") at the
/// root of the App. The App builder (<see cref="AppIdentityAppBuilderContributor"/>) and the engine
/// (<see cref="PartyConfigurationCheck"/>) read it the same way, as the run time does (<see cref="AppIdentityConfiguration"/>
/// resolved: an invalid configuration is a build error).
/// </summary>
sealed class PartyDeclaration
{
    /// <summary>
    /// The section of the party in the configuration of an App and of its host: "AppIdentity".
    /// </summary>
    public const string SectionName = AppIdentityResolution.SectionName;

    readonly List<(ConfigurationInstance? Instance, AppIdentityResolution Resolution)> _parties = new();

    PartyDeclaration( ImmutableConfigurationSection section )
    {
        Section = section;
    }

    /// <summary>
    /// Gets the "AppIdentity" section of the App (with the paths of the "ckonf.json", for the errors).
    /// </summary>
    public ImmutableConfigurationSection Section { get; }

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
    public IReadOnlyList<(ConfigurationInstance? Instance, AppIdentityResolution Resolution)> Parties => _parties;

    /// <summary>
    /// Reads the clients of a local party as the run time reads them: its "PartyClient" feature
    /// (<see cref="PartyClientConfiguration"/>, read along the levels; it is opt-out: <c>false</c> is a party without
    /// clients). The readings of the build are not tracked (the run time reports the "Defaults" that nobody reads).
    /// </summary>
    /// <param name="monitor">The monitor that receives the errors.</param>
    /// <param name="local">The section of the local party ("AppIdentity:Local").</param>
    /// <param name="clients">The clients. Null when the feature is turned off or on error.</param>
    /// <returns>True on success, false on error (errors are logged).</returns>
    public static bool TryReadClients( IActivityMonitor monitor, ImmutableConfigurationSection local, out PartyClientConfiguration? clients )
    {
        clients = null;
        var declaration = ConfigurationModelReader.GetSectionAndDefaults( local, PartyClientConfiguration.FeatureName, allowDefaults: true )
                                                  .FirstOrDefault( s => s != null );
        if( declaration != null && string.Equals( declaration.Value, "false", System.StringComparison.OrdinalIgnoreCase ) ) return true;
        var collector = new UserMessageCollector( new CurrentCultureInfo( new TranslationService(), NormalizedCultureInfo.CodeDefault ) );
        bool success = ConfigurationModelReader.TryRead( local, PartyClientConfiguration.FeatureName, collector, allowDefaults: true, out clients, new ConfigurationAccessTracker() );
        collector.DumpLogs( monitor );
        return success;
    }

    /// <summary>
    /// Reads and validates the party of an App (the party of the App name is the default party name).
    /// </summary>
    /// <param name="monitor">The monitor that receives the errors.</param>
    /// <param name="app">The section of the App.</param>
    /// <param name="appName">The name of the App ("$Front", "Customers.$Acme").</param>
    /// <param name="appDisplay">How the errors name the App ("App '$Front'").</param>
    /// <param name="hostProjectPath">
    /// The folder of the host project (its content root): a relative "StoreRootPath" is resolved against it. Null when it
    /// is unknown: a relative "StoreRootPath" is then an error.
    /// </param>
    /// <param name="declaration">The declaration. Null when the App has no "AppIdentity" section: it is not a party.</param>
    /// <returns>True on success, false on error (errors are logged).</returns>
    public static bool TryRead( IActivityMonitor monitor,
                                ImmutableConfigurationSection app,
                                string appName,
                                string appDisplay,
                                string? hostProjectPath,
                                out PartyDeclaration? declaration )
    {
        declaration = null;
        var section = app.TryGetSection( SectionName );
        if( section == null ) return true;
        var d = declaration = new PartyDeclaration( section );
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
            // Each process of a fleet would create the same tenant domains.
            if( section.TryGetSection( "Tenants" ) is { } tenants && tenants.GetChildren().Any() )
            {
                monitor.Error( $"The fleet {appDisplay} can't have \"Tenants\" ('{tenants.Path}'): each process of a fleet is one party." );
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
                    s = ConfigurationTemplate.Instantiate( monitor, section, i, PartyReader.GetParent( section ) );
                    ConfigurationTemplate.TryResolve( monitor, d.RootSetName!, section.Path, i, [], out defaultPartyName );
                    defaultPartyName = defaultPartyName.TrimStart( '$' );
                }
                var c = s != null ? AppIdentityConfiguration.Create( monitor, s ) : null;
                var resolution = c != null
                                    ? AppIdentityResolution.Resolve( monitor,
                                                                     c,
                                                                     AppIdentityModels.ByReflection,
                                                                     new HostDefaults( defaultPartyName, CoreApplicationIdentity.DefaultEnvironmentName, hostProjectPath ) )
                                    : null;
                if( resolution == null )
                {
                    monitor.Error( i == null ? $"Invalid party in {appDisplay}." : $"Invalid party in {appDisplay} for its {i}." );
                    success = false;
                }
                else d._parties.Add( (i, resolution) );
            }
        }
        return success;
    }
}
