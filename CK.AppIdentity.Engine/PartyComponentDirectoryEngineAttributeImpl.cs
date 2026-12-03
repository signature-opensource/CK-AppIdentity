using CK.AppIdentity;
using CK.CodeGen;
using CK.Core;
using CK.Engine.ReaDI;
using CK.TypeCache;
using System;
using System.Linq;

namespace CK.Setup;

/// <summary>
/// The engine of <see cref="PartyComponentDirectory"/> (through its <see cref="PartyComponentDirectoryEngineAttribute"/>):
/// in every App that contains it, emits the code that creates the directory of the App
/// (<see cref="PartyComponentDirectory.Create"/>) and provides it to the registration of the services, before anyone
/// gets it.
/// <para>
/// Its content is computed by <see cref="PartyComponentAnalysis"/> on the types of the App (the concrete party
/// components, their requirements, their abstractions, their order, their feature names, their optionality and the
/// sides of the asymmetric features), with the components that are members of each type set of the App (a local party,
/// a client). The party that the configuration of the App declares is checked against them: the types drive. The
/// <see cref="PartyConfigurationCheck"/> is the product of the App: the engines of the plugins check their own scopes
/// with it (the clients, CK.AppIdentity.PartyClient.Engine).
/// </para>
/// </summary>
[ReaDI]
public sealed class PartyComponentDirectoryEngineAttributeImpl : EngineAttributeImpl<ICachedType, PartyComponentDirectoryEngineAttribute>
{
    internal const string ConfigureServices = "void RealObjectConfigureServices( in StObjContextRoot.ServiceRegister register )";

    /// <summary>
    /// Analyzes the party components of the App and checks the party that the configuration of the App declares: the
    /// types drive (see <see cref="PartyConfigurationCheck"/>).
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="app">The App.</param>
    /// <returns>The check of the App, null on error.</returns>
    [ReaDI]
    public PartyConfigurationCheck? Check( IActivityMonitor monitor, AppGenContext app )
    {
        if( app.IsUnifiedPure ) return PartyConfigurationCheck.CreateEmpty();
        var result = PartyComponentAnalysis.Analyze( monitor, app.Group.ConfiguredTypes.AllTypes );
        return result != null ? PartyConfigurationCheck.Run( monitor, app, result ) : null;
    }

    /// <summary>
    /// Emits the creation of the <see cref="PartyComponentDirectory"/> of the App (the legacy engine generates the root
    /// type and the registration of the auto services, that takes the provided instance).
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="app">The App.</param>
    /// <param name="legacy">The code that the legacy engine generated for the App.</param>
    /// <param name="models">The writer of the configuration models of the App.</param>
    /// <param name="check">The check of the App: its party components.</param>
    [ReaDI]
    public void Emit( IActivityMonitor monitor, AppGenContext app, LegacyAppCode legacy, ConfigurationModelCodeWriter models, PartyConfigurationCheck check )
    {
        if( app.IsUnifiedPure ) return;
        var group = app.Group;
        var result = check.Analysis;
        var root = legacy.RootType;
        var configure = root.FindFunction( ConfigureServices, analyzeHeader: true );
        if( configure == null )
        {
            monitor.Error( $"The legacy engine generated no '{ConfigureServices}' for the {app}: its party components can't be provided." );
            return;
        }
        const string directory = "global::CK.AppIdentity.PartyComponentDirectory";
        var provide = root.CreateFunction( "void ProvidePartyComponentDirectory( in StObjContextRoot.ServiceRegister register )" );
        provide.Append( "var components = new global::CK.AppIdentity.PartyComponentInfo[] {" ).NewLine();
        foreach( var i in result.Components )
        {
            // The model is the one of the analysis (PartyComponentAnalysis.TryGetModelType): its description is generated
            // (no reflection at run time).
            var modelType = i.Model?.ModelType;
            string? modelDescription = null;
            if( modelType != null && !models.TryGetDescription( monitor, modelType, out modelDescription ) )
            {
                monitor.Error( $"Invalid configuration model of the party component '{i.ComponentType.ToCSharpName()}'." );
                return;
            }
            provide.Append( "    new global::CK.AppIdentity.PartyComponentInfo( typeof(" ).Append( i.ComponentType.ToGlobalTypeName() ).Append( "), new global::System.Type[] {" );
            foreach( var r in i.Requires ) provide.Append( "typeof(" ).Append( r.ToGlobalTypeName() ).Append( ")," );
            provide.Append( "}, new global::System.Type[] {" );
            foreach( var a in i.Abstractions ) provide.Append( "typeof(" ).Append( a.ToGlobalTypeName() ).Append( ")," );
            provide.Append( "}, " ).AppendSourceString( i.FeatureName )
                   .Append( i.OptOut ? ", true" : ", false" )
                   .Append( ", global::CK.AppIdentity.FeatureSide." ).Append( i.Side.ToString() )
                   .Append( ", " ).Append( modelDescription ?? "null" )
                   .Append( i.LocalOnly ? ", true" : ", false" )
                   .Append( " )," ).NewLine();
        }
        provide.Append( "};" ).NewLine()
               .Append( "var multipleAbstractions = new global::System.Collections.Generic.HashSet<global::System.Type>() {" );
        foreach( var m in result.MultipleAbstractions.OrderBy( m => m.FullName, StringComparer.Ordinal ) ) provide.Append( "typeof(" ).Append( m.ToGlobalTypeName() ).Append( ")," );
        provide.Append( "};" ).NewLine();
        // The party components that are members of each type set (a local party, a client): the types drive.
        provide.Append( "var typeSets = new global::System.Collections.Generic.Dictionary<string, global::System.Collections.Generic.IReadOnlySet<global::System.Type>>() {" ).NewLine();
        foreach( var (name, set) in group.TypeSets.OrderBy( kv => kv.Key, StringComparer.Ordinal ) )
        {
            var members = set.Select( t => t.Type ).ToHashSet();
            provide.Append( "    { " ).AppendSourceString( name ).Append( ", new global::System.Collections.Generic.HashSet<global::System.Type>() {" );
            foreach( var i in result.Components.Where( i => members.Contains( i.ComponentType ) ) ) provide.Append( "typeof(" ).Append( i.ComponentType.ToGlobalTypeName() ).Append( ")," );
            provide.Append( "} }," ).NewLine();
        }
        provide.Append( "};" ).NewLine()
               .Append( "EndpointHelper.ProvideInstance( in register, typeof( " ).Append( directory ).Append( " ), " )
               .Append( directory ).Append( ".Create( components, multipleAbstractions, typeSets ) );" ).NewLine();
        configure.CreatePart( top: true ).Append( "ProvidePartyComponentDirectory( in register );" ).NewLine();
        monitor.Info( $"{result.Components.Count} party component(s): '{result.Components.Select( i => i.ComponentType.Name ).Concatenate( "', '" )}'." );
    }
}
