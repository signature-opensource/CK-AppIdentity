using CK.AppIdentity;
using CK.Core;
using System;
using System.Collections.Generic;
using System.Linq;

[assembly: CK.Setup.AppBuilderContributor( typeof( CK.Setup.PartyClientAppBuilderContributor ) )]

namespace CK.Setup;

/// <summary>
/// Reads the clients of the root party of each App of the builder (see <see cref="AppIdentityAppBuilderContributor.Parties"/>):
/// its "AppIdentity:Local:PartyClient" section, read by its model <see cref="PartyClientConfiguration"/> as the run time
/// reads it.
/// <list type="bullet">
///   <item>Each client has its type set (<see cref="TypeSetConfiguration"/> of the App's BinPath), named after the client
///   ("MiniApp"): the "Types" and "ExcludedTypes" of its section, compile time keys. The exclusions of its party apply.
///   Its declared features and their enabled options are roots of its set (<see cref="TypeSetConfiguration.DeclaredKeys"/>):
///   a client never names them in its "Types".</item>
///   <item>The other keys of a client are its features ("NgApp", "Hosting"...). Its build feature ("NgApp") is handled by
///   the contributor of its package (<see cref="DeclaredClient.SetHandled(string)"/>): a client that no contributor builds
///   is an error.</item>
///   <item>The Compile view of the model of a client feature is read from its section, its Compile keys are burnt (see
///   <see cref="AppIdentityAppBuilderContributor.ReadCompileViews"/>): the contributors receive it
///   (<see cref="DeclaredClient.GetCompileView{TModel}(string)"/>) and never read the section.</item>
///   <item>A client is the anchor of the restrictions of the client features and their options: the section kind "Client".</item>
/// </list>
/// </summary>
public sealed class PartyClientAppBuilderContributor : IAppBuilderContributor
{
    readonly AppIdentityAppBuilderContributor _appIdentity;
    readonly List<DeclaredClient> _clients = new();

    /// <summary>
    /// Initializes a new <see cref="PartyClientAppBuilderContributor"/>.
    /// </summary>
    /// <param name="appIdentity">The contributor of the parties.</param>
    public PartyClientAppBuilderContributor( AppIdentityAppBuilderContributor appIdentity )
    {
        Throw.CheckNotNullArgument( appIdentity );
        _appIdentity = appIdentity;
    }

    /// <summary>
    /// A client declared by the root party of an App.
    /// </summary>
    public sealed class DeclaredClient
    {
        internal readonly Dictionary<string, object> _compileModels;
        string? _buildFeature;

        internal DeclaredClient( AppIdentityAppBuilderContributor.DeclaredParty party, string name, ClientConfiguration model, TypeSetConfiguration typeSet )
        {
            Party = party;
            Name = name;
            Model = model;
            // The owner of the slots of an entry is its own section.
            Configuration = model.Features.Owner!;
            TypeSet = typeSet;
            _compileModels = new Dictionary<string, object>( StringComparer.OrdinalIgnoreCase );
        }

        /// <summary>
        /// Gets the Compile view of the model of a feature of this client (read from its section: its
        /// <see cref="ConfigurationLevel.Compile"/> values, the others at their defaults): null when the client doesn't
        /// have the feature, or when its model has no Compile value.
        /// </summary>
        /// <typeparam name="TModel">The model type (or one of its base types).</typeparam>
        /// <param name="featureName">The feature name ("TypeScript").</param>
        /// <returns>The model or null.</returns>
        public TModel? GetCompileView<TModel>( string featureName ) where TModel : class => _compileModels.GetValueOrDefault( featureName ) as TModel;

        /// <summary>
        /// Gets whether a feature of this client enables an option: the feature is declared (true or its section) and the
        /// option is declared in its section (true or its section), or is there by default (an opt-out option) unless it
        /// is turned off (false). The run time selects the options
        /// (their requirements are checked then): this is what the configuration says.
        /// </summary>
        /// <param name="featureName">The feature name ("NgApp").</param>
        /// <param name="optionType">The option type (its <see cref="IPartyComponentOptionAttribute"/> gives its name and whether it is opt-out).</param>
        /// <returns>True when the configuration enables the option.</returns>
        public bool IsOptionEnabled( string featureName, Type optionType )
        {
            Throw.CheckNotNullArgument( optionType );
            var attr = optionType.GetCustomAttributes( inherit: false ).OfType<IPartyComponentOptionAttribute>().FirstOrDefault();
            Throw.CheckArgument( "The type must be a party component option.", attr != null );
            if( Model.Features.TryGetSlot( featureName ) is not { } feature || IsFalse( feature ) ) return false;
            var option = feature.TryGetSection( attr.Name );
            if( option == null ) return attr.OptOut;
            return !IsFalse( option );

            static bool IsFalse( ImmutableConfigurationSection s ) => string.Equals( s.Value, "false", StringComparison.OrdinalIgnoreCase );
        }

        /// <summary>
        /// Gets the root party that declares this client.
        /// </summary>
        public AppIdentityAppBuilderContributor.DeclaredParty Party { get; }

        /// <summary>
        /// Gets the App whose root party declares this client.
        /// </summary>
        public AppConfiguration App => Party.App;

        /// <summary>
        /// Gets the client name: its key in "AppIdentity:Local:PartyClient".
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// Gets the model of this client: an entry of the <see cref="PartyClientConfiguration"/> of the root party.
        /// </summary>
        public ClientConfiguration Model { get; }

        /// <summary>
        /// Gets the section of this client ("AppIdentity:Local:PartyClient:{Name}" of the App): the owner of the slots of
        /// its <see cref="Model"/>.
        /// </summary>
        public ImmutableConfigurationSection Configuration { get; }

        /// <summary>
        /// Gets the sections of the features of this client by their name (case insensitive): the slots of its
        /// <see cref="Model"/> (the keys of its section but its type set, "Types" and "ExcludedTypes").
        /// </summary>
        public ConfigurationSlots Features => Model.Features;

        /// <summary>
        /// Gets the type set of this client (in the BinPath of its App): its "Types" and "ExcludedTypes", with the exclusions
        /// of its party.
        /// </summary>
        public TypeSetConfiguration TypeSet { get; }

        /// <summary>
        /// Gets the path of this client's section relative to its <see cref="AppConfiguration.Configuration"/>: the prefix
        /// of the compile time keys of the client (see <see cref="AppConfiguration.AddCompileKey(string)"/>).
        /// </summary>
        public string RelativePath => $"{AppIdentityResolution.SectionName}:Local:{PartyClientConfiguration.FeatureName}:{Name}";

        /// <summary>
        /// Gets the name of the build feature of this client, once a contributor handled it.
        /// </summary>
        public string? BuildFeature => _buildFeature;

        /// <summary>
        /// Gets whether a contributor handled this client (its build feature).
        /// </summary>
        public bool IsHandled => _buildFeature != null;

        /// <summary>
        /// Called by the contributor that builds this client with its build feature ("NgApp" for instance). A client has
        /// one build feature: a second one is an error.
        /// </summary>
        /// <param name="buildFeature">The build feature.</param>
        /// <returns>True on success, false if another build feature handled this client.</returns>
        public bool SetHandled( string buildFeature )
        {
            Throw.CheckNotNullOrWhiteSpaceArgument( buildFeature );
            if( _buildFeature != null && !StringComparer.OrdinalIgnoreCase.Equals( _buildFeature, buildFeature ) ) return false;
            _buildFeature = buildFeature;
            return true;
        }

        /// <inheritdoc />
        public override string ToString() => $"client '{Name}' of {App}";
    }

    /// <summary>
    /// Gets the contributor of the parties.
    /// </summary>
    public AppIdentityAppBuilderContributor AppIdentity => _appIdentity;

    /// <summary>
    /// Gets the clients declared by the root party of each App.
    /// </summary>
    public IReadOnlyList<DeclaredClient> Clients => _clients;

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
        if( declaration != null && string.Equals( declaration.Value, "false", StringComparison.OrdinalIgnoreCase ) ) return true;
        var collector = new UserMessageCollector( new CurrentCultureInfo( new TranslationService(), NormalizedCultureInfo.CodeDefault ) );
        bool success = ConfigurationModelReader.TryRead( local, PartyClientConfiguration.FeatureName, collector, allowDefaults: true, out clients, new ConfigurationAccessTracker() );
        collector.DumpLogs( monitor );
        return success;
    }

    /// <inheritdoc />
    public bool Contribute( IActivityMonitor monitor, AppBuilderContext context )
    {
        bool success = true;
        foreach( var party in _appIdentity.Parties )
        {
            var a = party.App;
            if( !TryReadClients( monitor, party.Local, out var clients ) )
            {
                success = false;
                continue;
            }
            if( clients == null ) continue;
            foreach( var (name, model) in clients.Clients )
            {
                var c = model.Features.Owner!;
                var set = AppIdentityAppBuilderContributor.AddTypeSet( monitor, a, name, c, null );
                if( set == null )
                {
                    success = false;
                }
                else
                {
                    // Its declared features and their options are the configurable roots of its set (they don't restrict it).
                    set.ReadDeclaredKeys( c, "Client" );
                    var client = new DeclaredClient( party, name, model, set );
                    success &= AppIdentityAppBuilderContributor.ReadCompileViews( monitor, a, c, typeof( IPartyClientFeature ), client._compileModels );
                    _clients.Add( client );
                    AddArchitecture( client );
                }
                // A client is the anchor of the restrictions of the client features and their options.
                a.DeclareSectionKinds( AppIdentityAppBuilderContributor.RelativePath( a, c ), ["Client"] );
            }
        }
        return success;
    }

    // The section of the "architecture.md" of the host for a client: its type set, its features.
    static void AddArchitecture( DeclaredClient client )
    {
        var b = new System.Text.StringBuilder();
        foreach( var key in TypeSetConfiguration.Keys )
        {
            if( client.Configuration.TryGetSection( key ) is not { } list ) continue;
            var items = list.Value != null ? [list.Value] : list.GetChildren().Select( i => i.Value ).Where( v => v != null ).ToList();
            b.Append( "- " ).Append( key ).Append( ": " ).Append( items.Count == 0 ? "*(none)*" : string.Join( ", ", items.Select( i => $"`{i}`" ) ) ).Append( '\n' );
        }
        AppIdentityAppBuilderContributor.AppendComponents( b, client.App, client.Configuration, typeof( IPartyClientFeature ), "Client feature", client._compileModels );
        client.App.AddArchitecture( $"The client '{client.Name}' of '{client.Party.Resolution.Names.PartyName}'", b.ToString() );
    }

    /// <summary>
    /// Gets the section kind that this contributor declares: "Client" (the clients of the root party).
    /// </summary>
    public IEnumerable<string> SectionKinds => ["Client"];

    /// <summary>
    /// Resolves the configuration model of a client feature or of one of its options and the section kind where it is
    /// read: the kind of the slots that the attribute of the client feature declares
    /// (<see cref="IConfigurableTypeAttribute.ParentSectionKind"/>), "Client" by default. The builder declares its secrets
    /// and its values per deployment there.
    /// </summary>
    /// <param name="configurableType">The configurable type.</param>
    /// <returns>The model and the kind of its anchors, null for a type without model or that is not a client feature or one of its options.</returns>
    public (Type Model, string Kind)? ResolveModel( Type configurableType )
    {
        var owner = configurableType.GetInterfaces()
                                    .Where( i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof( IPartyComponentOption<> ) )
                                    .Select( i => i.GetGenericArguments()[0] )
                                    .FirstOrDefault()
                    ?? configurableType;
        if( !typeof( IPartyClientFeature ).IsAssignableFrom( owner ) ) return null;
        var kind = owner.GetCustomAttributes( inherit: false ).OfType<IConfigurableTypeAttribute>().FirstOrDefault()?.ParentSectionKind ?? "Client";
        // An invalid declaration is the engine's error (PartyComponentAnalysis.TryGetModelType).
        return ConfigurationOwner.TryGet( configurableType, out var model, out _ ) && model != null ? (model, kind) : null;
    }

    /// <inheritdoc />
    public bool OnContributed( IActivityMonitor monitor, AppBuilderContext context )
    {
        bool success = true;
        foreach( var c in _clients.Where( c => !c.IsHandled ) )
        {
            monitor.Error( $"No package builds the {c}: its build feature ('NgApp' for an Angular application, \"NgApp\": true without configuration: an empty object is no declaration) is missing, or its package is not referenced by the builder." );
            success = false;
        }
        return success;
    }
}
