using CK.Core;
using Microsoft.Extensions.Configuration;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CK.AppIdentity;

/// <summary>
/// The options of the party component owner types (<see cref="IPartyComponentOption{TOwner}"/>), computed by the
/// engine: for each owner type, its options (and the options of its base types) in their order, with their
/// relations and the code that creates them. No runtime reflection.
/// <para>
/// The options of an owner are selected from its configuration section and created (<see cref="TryCreate(IActivityMonitor, Type, ImmutableConfigurationSection?, IServiceProvider, out IReadOnlyList{object})"/>),
/// in their order: an option receives its configuration model (a parameter of its constructor), read along the levels
/// of its owner's configuration, or nothing (an option without model is declared by <c>true</c> or <c>false</c>). A
/// feature driver holds the options of each party (see <c>ApplicationIdentityFeatureDriver.GetOptions</c>), a client
/// feature its own ones.
/// </para>
/// <para>
/// Its content is generated: the engine (CK.AppIdentity.Engine) emits the code that creates the directory of the App
/// (<see cref="Create"/>) and provides it to the services, before anyone gets it.
/// </para>
/// </summary>
[PartyComponentOptionDirectoryEngine]
public sealed class PartyComponentOptionDirectory : ISingletonAutoService
{
    readonly IReadOnlyDictionary<Type, IReadOnlyList<PartyComponentOptionInfo>> _options;

    /// <summary>
    /// Initializes an empty directory. The directory of an App is created by its generated code
    /// (<see cref="Create"/>), with its options.
    /// </summary>
    public PartyComponentOptionDirectory()
    {
        _options = new Dictionary<Type, IReadOnlyList<PartyComponentOptionInfo>>();
    }

    /// <summary>
    /// Creates a directory with the options of its owner types. Called by the generated code of the App (a test creates
    /// the directory of its options with it).
    /// </summary>
    /// <param name="options">The ordered options of each owner type.</param>
    /// <returns>The directory.</returns>
    public static PartyComponentOptionDirectory Create( IReadOnlyDictionary<Type, IReadOnlyList<PartyComponentOptionInfo>> options )
    {
        Throw.CheckNotNullArgument( options );
        return new PartyComponentOptionDirectory( options );
    }

    PartyComponentOptionDirectory( IReadOnlyDictionary<Type, IReadOnlyList<PartyComponentOptionInfo>> options )
    {
        _options = options;
    }

    /// <summary>
    /// Gets the owner types that have options.
    /// </summary>
    public IEnumerable<Type> OwnerTypes => _options.Keys;

    /// <summary>
    /// Gets the options of an owner type, in their order. Empty when the owner type has no option.
    /// </summary>
    /// <param name="ownerType">The owner type (the actual type of the owner).</param>
    /// <returns>The ordered options.</returns>
    public IReadOnlyList<PartyComponentOptionInfo> GetOptions( Type ownerType ) => _options.GetValueOrDefault( ownerType ) ?? [];

    /// <summary>
    /// Gets whether a configuration key of an owner section is the name of one of its options.
    /// </summary>
    /// <param name="ownerType">The owner type.</param>
    /// <param name="key">The configuration key.</param>
    /// <returns>True if the key is an option name.</returns>
    public bool IsOptionName( Type ownerType, string key ) => GetOptions( ownerType ).Any( o => StringComparer.OrdinalIgnoreCase.Equals( o.Name, key ) );

    /// <summary>
    /// Describes the first requirement of an option (see <see cref="PartyComponentOptionInfo.RequiredTypes"/>) that is not met in the scope of its owner. This is a pure function of the declarations (nothing is logged, the
    /// options don't have to be created): the build and the run time check the options with it.
    /// <para>
    /// A required feature must be active in the scope. A required option must be enabled on an active owner: turned on by
    /// its declaration, or enabled by default, and its own requirements must be met (the options of an owner that are
    /// disabled "with" another one are not enabled).
    /// </para>
    /// </summary>
    /// <param name="option">The option.</param>
    /// <param name="ownerType">
    /// The type of its owner, to check its requirements between the options of its owner too (<see cref="PartyComponentOptionInfo.Requires"/>).
    /// Null when the <see cref="ConfigurationOptionSelector"/> checks them.
    /// </param>
    /// <param name="findOwner">
    /// The scope: finds an active feature by its component type (null when the scope doesn't have it) as the function that
    /// finds the declaration of one of its options by its name (null when it is not declared).
    /// </param>
    /// <param name="findComponent">Finds the description of a component (to name it).</param>
    /// <returns>Null when every requirement is met, its description otherwise ("the party feature 'MailSender'", "the option 'InProcess' of the party feature 'HttpEndpoint'").</returns>
    public string? FindMissingRequirement( PartyComponentOptionInfo option,
                                           Type? ownerType,
                                           Func<Type, Func<string, ImmutableConfigurationSection?>?> findOwner,
                                           Func<Type, PartyComponentInfo?> findComponent )
    {
        Throw.CheckNotNullArgument( option );
        Throw.CheckNotNullArgument( findOwner );
        Throw.CheckNotNullArgument( findComponent );
        if( ownerType != null && option.Requires.Count > 0 && findOwner( ownerType ) is { } findSibling )
        {
            var siblings = GetOptions( ownerType );
            foreach( var r in option.Requires )
            {
                if( !IsSiblingEnabled( r, siblings, findSibling, findOwner ) ) return $"the option '{r}'";
            }
        }
        foreach( var t in option.RequiredTypes )
        {
            if( IsMet( t, findOwner ) ) continue;
            foreach( var (owner, options) in _options )
            {
                if( options.FirstOrDefault( o => o.OptionType == t ) is { } o ) return $"the option '{o.Name}' of {Describe( owner )}";
            }
            return Describe( t );
        }
        return null;

        string Describe( Type component )
        {
            var name = findComponent( component )?.FeatureName ?? component.ToCSharpName();
            return typeof( IApplicationIdentityFeatureDriver ).IsAssignableFrom( component ) ? $"the party feature '{name}'" : $"the client feature '{name}'";
        }
    }

    // The engine refuses the cycles between options: this ends.
    bool IsMet( Type required, Func<Type, Func<string, ImmutableConfigurationSection?>?> findOwner )
    {
        if( findOwner( required ) != null ) return true;
        foreach( var (owner, options) in _options )
        {
            if( options.FirstOrDefault( o => o.OptionType == required ) is { } o
                && findOwner( owner ) is { } findOption
                && IsEnabled( o, options, findOption, findOwner ) )
            {
                return true;
            }
        }
        return false;
    }

    bool IsEnabled( PartyComponentOptionInfo option,
                    IReadOnlyList<PartyComponentOptionInfo> siblings,
                    Func<string, ImmutableConfigurationSection?> findOption,
                    Func<Type, Func<string, ImmutableConfigurationSection?>?> findOwner )
    {
        var s = findOption( option.Name );
        if( s == null ? !option.IsEnabledByDefault : string.Equals( s.Value, "false", StringComparison.OrdinalIgnoreCase ) ) return false;
        return option.Requires.All( r => IsSiblingEnabled( r, siblings, findOption, findOwner ) )
               && option.RequiredTypes.All( t => IsMet( t, findOwner ) );
    }

    bool IsSiblingEnabled( string name,
                           IReadOnlyList<PartyComponentOptionInfo> siblings,
                           Func<string, ImmutableConfigurationSection?> findOption,
                           Func<Type, Func<string, ImmutableConfigurationSection?>?> findOwner )
        => siblings.FirstOrDefault( o => o.Name == name ) is { } sibling && IsEnabled( sibling, siblings, findOption, findOwner );

    /// <summary>
    /// Selects the options of an owner from its configuration section (see <see cref="ConfigurationOptionSelector"/>).
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="ownerType">The owner type.</param>
    /// <param name="ownerSection">The configuration section of the owner. Null when the owner has none.</param>
    /// <param name="selected">The selected options, in their order.</param>
    /// <returns>True on success, false on error (errors are logged).</returns>
    /// <param name="findMissingRequirement">Optional: see <see cref="FindMissingRequirement"/>.</param>
    public bool TrySelect( IActivityMonitor monitor,
                           Type ownerType,
                           ImmutableConfigurationSection? ownerSection,
                           out IReadOnlyList<SelectedConfigurationOption<PartyComponentOptionInfo>> selected,
                           Func<PartyComponentOptionInfo, string?>? findMissingRequirement = null )
    {
        return ConfigurationOptionSelector.TrySelect( monitor, GetOptions( ownerType ), ownerSection, out selected, findMissingRequirement );
    }

    /// <summary>
    /// Selects the options of an owner from its configuration section and creates them, in their order (see
    /// <see cref="PartyComponentOptionInfo.Create(IServiceProvider, object?)"/>). An option that can't be created
    /// (an invalid configuration throws) is an error.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="ownerType">The owner type.</param>
    /// <param name="ownerSection">The configuration section of the owner. Null when the owner has none.</param>
    /// <param name="services">The owner's services.</param>
    /// <param name="created">The created options, in their order.</param>
    /// <returns>True on success, false on error (errors are logged).</returns>
    /// <param name="findMissingRequirement">Optional: see <see cref="FindMissingRequirement"/>.</param>
    /// <param name="lenient">True to read the models of the options leniently (see the static TryCreate).</param>
    public bool TryCreate( IActivityMonitor monitor,
                           Type ownerType,
                           ImmutableConfigurationSection? ownerSection,
                           IServiceProvider services,
                           out IReadOnlyList<object> created,
                           Func<PartyComponentOptionInfo, string?>? findMissingRequirement = null,
                           bool lenient = false )
    {
        return TryCreate( monitor, GetOptions( ownerType ), name => [ownerSection?.TryGetSection( name )], ownerSection?.Path, services, out created, findMissingRequirement, lenient );
    }

    /// <summary>
    /// Selects options and creates them: see <see cref="TryCreate(IActivityMonitor, Type, ImmutableConfigurationSection?, IServiceProvider, out IReadOnlyList{object})"/>.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="options">The ordered options of the owner.</param>
    /// <param name="findOptionLevels">
    /// Finds the configuration of an option by its name at every level, the nearest first (its section in the owner's
    /// section, then in the "Defaults" above it; null where a level has none). The selection takes the nearest one; a
    /// configuration model is read key by key along them.
    /// </param>
    /// <param name="ownerPath">The configuration path of the owner (for the errors).</param>
    /// <param name="services">The owner's services.</param>
    /// <param name="created">The created options, in their order.</param>
    /// <param name="findMissingRequirement">Optional: see <see cref="FindMissingRequirement"/>.</param>
    /// <param name="lenient">
    /// True to read the models of the options leniently (an unknown key or an unreadable value is a warning: see
    /// <see cref="ConfigurationModelReader.TryRead(ConfigurationModelDescription, IReadOnlyList{ImmutableConfigurationSection?}, string, UserMessageCollector, IEnumerable{string}?, bool)"/>):
    /// when the configuration is not strict (<see cref="IApplicationIdentityService.StrictConfigurationMode"/>).
    /// </param>
    /// <param name="tracker">
    /// The tracker of the accesses, if any: the declarations of the options (true, false or an empty section) and the
    /// values read by their models.
    /// </param>
    /// <returns>True on success, false on error (errors are logged).</returns>
    public static bool TryCreate( IActivityMonitor monitor,
                                  IReadOnlyList<PartyComponentOptionInfo> options,
                                  Func<string, IReadOnlyList<ImmutableConfigurationSection?>> findOptionLevels,
                                  string? ownerPath,
                                  IServiceProvider services,
                                  out IReadOnlyList<object> created,
                                  Func<PartyComponentOptionInfo, string?>? findMissingRequirement = null,
                                  bool lenient = false,
                                  ConfigurationAccessTracker? tracker = null )
    {
        created = [];
        if( tracker != null )
        {
            // The nearest declaration of an option is read (a section is read by its model).
            foreach( var o in options )
            {
                if( findOptionLevels( o.Name ).FirstOrDefault( s => s != null ) is { } d && !d.GetChildren().Any() ) tracker.Track( d );
            }
        }
        if( !ConfigurationOptionSelector.TrySelect( monitor,
                                                    options,
                                                    name => findOptionLevels( name ).FirstOrDefault( s => s != null ),
                                                    out var selected,
                                                    findMissingRequirement ) )
        {
            return false;
        }
        var result = new object[selected.Count];
        bool success = true;
        for( int i = 0; i < result.Length; i++ )
        {
            var (info, configuration) = selected[i];
            // An option takes its model or nothing.
            object? arg = null;
            if( info.Model == null )
            {
                // No model, no configuration: a key in its section (at any level) configures nothing.
                bool valid = true;
                foreach( var k in findOptionLevels( info.Name ).Where( s => s != null ).SelectMany( s => s!.GetChildren() ) )
                {
                    var text = $"Unknown key \"{k.Path}\": the option '{info.Name}' has no configuration model, it is declared by true, false or an empty section.";
                    if( lenient )
                    {
                        monitor.Warn( text + " It is ignored." );
                    }
                    else
                    {
                        monitor.Error( text );
                        valid = false;
                    }
                }
                if( !valid )
                {
                    success = false;
                    continue;
                }
            }
            else
            {
                // The model is read key by key along the levels (a bare "true" has no section at its level).
                var levels = findOptionLevels( info.Name ).Select( s => s != null && s.Value == null ? s : null ).ToArray();
                var collector = new UserMessageCollector( new CurrentCultureInfo( new TranslationService(), NormalizedCultureInfo.CodeDefault ) );
                arg = ConfigurationModelReader.TryRead( info.Model,
                                                        levels,
                                                        configuration?.Path ?? (ownerPath != null ? $"{ownerPath}:{info.Name}" : info.Name),
                                                        collector,
                                                        lenient: lenient,
                                                        tracker: tracker );
                collector.DumpLogs( monitor );
                if( arg == null )
                {
                    success = false;
                    continue;
                }
            }
            try
            {
                result[i] = info.Create( services, arg );
            }
            catch( Exception ex )
            {
                var path = configuration?.Path ?? (ownerPath != null ? $"{ownerPath}:{info.Name}" : info.Name);
                monitor.Error( $"Unable to create the option '{path}': {ex.Message}", ex );
                success = false;
            }
        }
        if( success ) created = result;
        return success;
    }
}
