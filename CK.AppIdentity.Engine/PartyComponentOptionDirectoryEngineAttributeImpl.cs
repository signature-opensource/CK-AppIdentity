using CK.AppIdentity;
using CK.CodeGen;
using CK.Core;
using CK.Engine.ReaDI;
using CK.TypeCache;
using Microsoft.Extensions.Configuration;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CK.Setup;

/// <summary>
/// The engine of <see cref="PartyComponentOptionDirectory"/> (through its <see cref="PartyComponentOptionDirectoryEngineAttribute"/>):
/// in every App that contains it, emits the code that creates the directory of the App
/// (<see cref="PartyComponentOptionDirectory.Create"/>) and provides it to the registration of the services, before
/// anyone gets it. Its content is the options of each party component owner type of the App, ordered by a ResourceSpace
/// island per owner type.
/// <list type="bullet">
///   <item>An option is a concrete class that implements <see cref="IPartyComponentOption{TOwner}"/> (once), decorated
///   with the <see cref="IPartyComponentOptionAttribute"/> of its kind of owner, with one public constructor: its
///   <see cref="IConfiguration"/> parameter (at most one) is its configuration, the other ones are services.</item>
///   <item>The owners are the concrete party components of the App to which an option applies (its owner type or a
///   type derived from it).</item>
///   <item>The island of an owner: its options are the allowed types, the compatible types are the options of an owner
///   type assignable from it (a relation to another option is ignored).</item>
/// </list>
/// </summary>
[ReaDI]
public sealed class PartyComponentOptionDirectoryEngineAttributeImpl : EngineAttributeImpl<ICachedType, PartyComponentOptionDirectoryEngineAttribute>
{
    const string _attributeHint = "[PartyFeatureOption] for the options of a feature driver, [PartyClientFeatureOption] for the options of a client feature";

    /// <summary>
    /// Emits the creation of the <see cref="PartyComponentOptionDirectory"/> of the App (the legacy engine generates the
    /// root type and the registration of the auto services, that takes the provided instance).
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="app">The App.</param>
    /// <param name="legacy">The code that the legacy engine generated for the App.</param>
    /// <param name="models">The writer of the configuration models of the App.</param>
    [ReaDI]
    public void Emit( IActivityMonitor monitor, AppGenContext app, LegacyAppCode legacy, ConfigurationModelCodeWriter models )
    {
        if( app.IsUnifiedPure ) return;
        var group = app.Group;
        var types = group.ConfiguredTypes.AllTypes;
        if( !ConfigurableOptions.TryCollect( monitor, types, [typeof( IPartyComponent )], _attributeHint, out var options ) ) return;
        var owners = types.Select( t => t.Type )
                          .Where( t => !t.IsAbstract
                                       && !t.IsInterface
                                       && typeof( IPartyComponent ).IsAssignableFrom( t )
                                       && options.Any( o => o.Owner.IsAssignableFrom( t ) ) )
                          .OrderBy( t => t.FullName, StringComparer.Ordinal )
                          .ToList();
        bool revertOrderingNames = group.Configurations[0].Owner?.RevertOrderingNames ?? false;
        bool success = true;
        var islands = new List<(Type Owner, List<OrderedConfigurableOption> Options)>();
        foreach( var owner in owners )
        {
            using( monitor.OpenInfo( $"Ordering the options of '{owner.ToCSharpName()}'." ) )
            {
                var island = ConfigurableOptions.TryOrder( monitor,
                                                           group.TypeCache,
                                                           revertOrderingNames,
                                                           owner,
                                                           options.Where( o => o.Owner.IsAssignableFrom( owner ) ).ToList() );
                if( island == null ) success = false;
                else islands.Add( (owner, island) );
            }
        }
        if( !success ) return;
        var root = legacy.RootType;
        var configure = root.FindFunction( PartyComponentDirectoryEngineAttributeImpl.ConfigureServices, analyzeHeader: true );
        if( configure == null )
        {
            monitor.Error( $"The legacy engine generated no '{PartyComponentDirectoryEngineAttributeImpl.ConfigureServices}' for the {app}: the options of its party components can't be provided." );
            return;
        }

        const string directory = "global::CK.AppIdentity.PartyComponentOptionDirectory";
        var provide = root.CreateFunction( "void ProvidePartyComponentOptionDirectory( in StObjContextRoot.ServiceRegister register )" );
        // The models of the options: their description and their creation, generated (no reflection at run time).
        provide.Append( "var options = new global::System.Collections.Generic.Dictionary<global::System.Type, global::System.Collections.Generic.IReadOnlyList<global::CK.AppIdentity.PartyComponentOptionInfo>>" ).NewLine()
               .Append( "{" ).NewLine();
        foreach( var (owner, island) in islands )
        {
            provide.Append( "    { typeof(" ).Append( owner.ToGlobalTypeName() ).Append( "), new global::CK.AppIdentity.PartyComponentOptionInfo[] {" ).NewLine();
            foreach( var (o, requires, requiredTypes) in island )
            {
                var t = o.Type.Type;
                // A requirement outside the options of the owner: a party feature (a feature driver), allowed or not on
                // the party of the owner at run time ("only with it"); for an option of a client feature, another client
                // feature too (a feature of the client of the owner).
                bool ownerIsClientFeature = !typeof( IApplicationIdentityFeatureDriver ).IsAssignableFrom( owner );
                var notFeature = requiredTypes.FirstOrDefault( r => r.IsAbstract
                                                                    || !(typeof( ApplicationIdentityFeatureDriver ).IsAssignableFrom( r )
                                                                         || (ownerIsClientFeature
                                                                             && typeof( IPartyComponent ).IsAssignableFrom( r )
                                                                             && !typeof( IApplicationIdentityFeatureDriver ).IsAssignableFrom( r ))) );
                if( notFeature != null )
                {
                    monitor.Error( ownerIsClientFeature
                                    ? $"The option '{o.Name}' ('{t.ToCSharpName()}') requires '{notFeature.ToCSharpName()}': outside the options of its owner, an option of a client feature can require a party feature (a concrete feature driver) or a client feature (a concrete one) only."
                                    : $"The option '{o.Name}' ('{t.ToCSharpName()}') requires '{notFeature.ToCSharpName()}': outside the options of its owner, an option of a party component can require a party feature (a concrete feature driver) only." );
                    return;
                }
                // An option is a resource group, not a StObj type: its assembly may host no StObj type at all (an
                // assembly of options only), it must be referenced by the generated code.
                app.Code.EnsureAssemblyReference( t );
                provide.Append( "        new global::CK.AppIdentity.PartyComponentOptionInfo( " )
                       .AppendSourceString( o.Name ).Append( ", typeof(" ).Append( t.ToGlobalTypeName() ).Append( "), " )
                       .Append( o.OptOut ? "true" : "false" ).Append( ", new string[] {" );
                foreach( var r in requires ) provide.AppendSourceString( r ).Append( "," );
                // The model of the option (designated by its constructor): the factory receives it instead of the section.
                if( !PartyComponentAnalysis.TryGetModelType( monitor, t, out var modelType ) ) return;
                string? modelDescription = null;
                if( modelType != null && !models.TryGetDescription( monitor, modelType, out modelDescription ) )
                {
                    monitor.Error( $"Invalid configuration model of the option '{o.Name}' ('{t.ToCSharpName()}')." );
                    return;
                }
                provide.Append( "}, (sp, configuration) => new " ).Append( t.ToGlobalTypeName() ).Append( "(" );
                bool first = true;
                foreach( var p in o.Constructor.GetParameters() )
                {
                    if( !first ) provide.Append( ", " );
                    first = false;
                    // The option's configuration (null when it is enabled by default or by true), not a service.
                    if( p.ParameterType == typeof( IConfiguration ) )
                    {
                        provide.Append( "(global::Microsoft.Extensions.Configuration.IConfiguration?)configuration" );
                        continue;
                    }
                    if( modelType != null && p.ParameterType == modelType )
                    {
                        provide.Append( "(" ).Append( modelType.ToGlobalTypeName() ).Append( ")configuration!" );
                        continue;
                    }
                    provide.Append( "global::Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<" )
                           .Append( p.ParameterType.ToGlobalTypeName() ).Append( ">( sp )" );
                }
                provide.Append( ")" );
                provide.Append( ", " ).Append( modelDescription ?? "null" );
                if( requiredTypes.Count > 0 )
                {
                    provide.Append( ", new global::System.Type[] {" );
                    foreach( var r in requiredTypes ) provide.Append( "typeof(" ).Append( r.ToGlobalTypeName() ).Append( ")," );
                    provide.Append( "}" );
                }
                provide.Append( " )," ).NewLine();
            }
            provide.Append( "    } }," ).NewLine();
            monitor.Info( $"'{owner.ToCSharpName()}' has {island.Count} option(s): '{island.Select( o => o.Option.Name ).Concatenate( "', '" )}'." );
        }
        provide.Append( "};" ).NewLine()
               .Append( "EndpointHelper.ProvideInstance( in register, typeof( " ).Append( directory ).Append( " ), " )
               .Append( directory ).Append( ".Create( options ) );" ).NewLine();
        configure.CreatePart( top: true ).Append( "ProvidePartyComponentOptionDirectory( in register );" ).NewLine();
    }
}
