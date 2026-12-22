using CK.AppIdentity.Engine.Tests.Spaces;
using CK.Core;
using CK.Setup;
using CK.Testing;
using NUnit.Framework;
using Shouldly;
using System;
using System.Linq;
using System.Threading.Tasks;
using static CK.Testing.MonitorTestHelper;

namespace CK.AppIdentity.Engine.Tests.Spaces
{
    public interface IScriptSpaceKindAttribute : ISpaceKindAttribute { }

    // The web space is in the script one: a web type is a script type.
    public interface IWebSpaceKindAttribute : IScriptSpaceKindAttribute { }

    [AttributeUsage( AttributeTargets.Class, Inherited = false )]
    public sealed class ScriptThingAttribute : Attribute, IScriptSpaceKindAttribute { }

    [AttributeUsage( AttributeTargets.Class, Inherited = false )]
    public sealed class WebThingAttribute : Attribute, IWebSpaceKindAttribute { }

    [ScriptThing]
    public sealed class ScriptThing { }

    [WebThing]
    public sealed class WebThing { }

    [PartyClientFeature( "Script", Space = typeof( IScriptSpaceKindAttribute ) )]
    public sealed class ScriptClientFeature : ClientFeature
    {
        public ScriptClientFeature( PartyClient client ) : base( client ) { }
    }

    [PartyClientFeature( "Web", Space = typeof( IWebSpaceKindAttribute ) )]
    public sealed class WebClientFeature : ClientFeature
    {
        public WebClientFeature( PartyClient client ) : base( client ) { }
    }

    // A Poco type: never in a client's "Types" or "ExcludedTypes" (it travels by the frontier).
    public partial interface ISomePoco : IPoco { }

    // A Space must be a space kind.
    [PartyClientFeature( "BadSpace", Space = typeof( IDisposable ) )]
    public sealed class BadSpaceClientFeature : ClientFeature
    {
        public BadSpaceClientFeature( PartyClient client ) : base( client ) { }
    }
}

namespace CK.AppIdentity.Engine.Tests
{
    /// <summary>
    /// A client chooses its types in the spaces of its declared features: a type of its "Types" in a space must be in
    /// the spaces of its declared features (all of them).
    /// </summary>
    [TestFixture]
    public class ClientSpacesTests
    {
        static EngineConfiguration CreateConfiguration( params Type[] more )
        {
            var configuration = TestHelper.CreateDefaultEngineConfiguration();
            configuration.GeneratedAssemblyName = EngineConfiguration.GeneratedAssemblyNamePrefix + DateTime.UtcNow.ToString( ".yMMdHHmsfffff" );
            configuration.FirstBinPath.Types.Add( typeof( PartyComponentOptionDirectory ),
                                                  typeof( PartyComponentDirectory ),
                                                  typeof( ApplicationIdentityService ), typeof( AppIdentityConfiguration ),
                                                  typeof( PartyClientFeatureDriver ),
                                                  typeof( ScriptClientFeature ),
                                                  typeof( WebClientFeature ),
                                                  typeof( ScriptThing ),
                                                  typeof( WebThing ),
                                                  // A service of this assembly: the generated code references it.
                                                  typeof( Fake.FakePartyFeatureDriver ) );
            configuration.FirstBinPath.Types.Add( more );
            var client = new TypeSetConfiguration( "A" );
            client.Types.Add( typeof( ScriptClientFeature ) );
            client.Types.Add( typeof( WebClientFeature ) );
            foreach( var t in more ) client.Types.Add( t );
            configuration.FirstBinPath.AddTypeSet( client );
            return configuration;
        }

        static async Task<(RunStatus Status, string[] Texts)> RunAsync( string client, params Type[] more )
        {
            var ckonf = $$"""{ "App": { "AppIdentity": { "FullName": "Test/$Party", "Local": { "PartyClient": { "A": {{client}} } } } } }""";
            var appContext = ImmutableConfigurationSection.CreateFromJson( "ckonf", ckonf );
            using( TestHelper.Monitor.CollectTexts( out var texts ) )
            {
                var r = await CreateConfiguration( more ).RunAsync( TestHelper.Monitor, appContextConfiguration: appContext );
                return (r.ShouldNotBeNull().Status, texts.ToArray());
            }
        }

        static string Name( Type t ) => $"{t.FullName}, {t.Assembly.GetName().Name}";

        [Test]
        public async Task a_type_of_the_client_must_be_in_the_spaces_of_its_declared_features_Async()
        {
            // Web covers the script space: its types are script types.
            var (status, _) = await RunAsync( $$"""{ "Web": true, "Types": [ "{{Name( typeof( WebThing ) )}}", "{{Name( typeof( ScriptThing ) )}}" ] }""" );
            status.ShouldNotBe( RunStatus.Failed );

            // Script doesn't cover the web space.
            string[] texts;
            (status, texts) = await RunAsync( $$"""{ "Script": true, "Types": [ "{{Name( typeof( WebThing ) )}}" ] }""" );
            status.ShouldBe( RunStatus.Failed );
            texts.ShouldContain( t => t.StartsWith( "\"ckonf:App:AppIdentity:Local:PartyClient:A:Types\": the type 'CK.AppIdentity.Engine.Tests.Spaces.WebThing' is in the space of IWebSpaceKindAttribute that the declared features of the client 'A' don't cover: declare \"Web\" or remove it." ) );

            // A feature turned off is not declared.
            (status, texts) = await RunAsync( $$"""{ "Web": false, "Types": [ "{{Name( typeof( ScriptThing ) )}}" ] }""" );
            status.ShouldBe( RunStatus.Failed );
            texts.ShouldContain( t => t.Contains( "is in the space of IScriptSpaceKindAttribute that the declared features of the client 'A' don't cover: declare \"Script\" or remove it." ) );
        }

        [Test]
        public async Task the_Types_of_a_client_are_the_types_of_its_spaces_Async()
        {
            // A client feature is a root by its key: naming it is redundant.
            var (status, texts) = await RunAsync( $$"""{ "Web": true, "Types": [ "{{Name( typeof( WebClientFeature ) )}}", "{{Name( typeof( ScriptClientFeature ) )}}" ] }""" );
            status.ShouldNotBe( RunStatus.Failed );
            texts.ShouldContain( t => t.StartsWith( "\"ckonf:App:AppIdentity:Local:PartyClient:A:Types\": the client feature 'CK.AppIdentity.Engine.Tests.Spaces.WebClientFeature' is a root of the client 'A' by its key \"Web\": remove it." ) );
            texts.ShouldContain( t => t.Contains( "the client feature 'CK.AppIdentity.Engine.Tests.Spaces.ScriptClientFeature' is a root of the client 'A' by its key \"Script\": declare \"Script\" and remove it." ) );

            // A Poco type (CT3-b): the "Types" of a client are packages.
            (status, texts) = await RunAsync( $$"""{ "Web": true, "Types": [ "{{Name( typeof( ISomePoco ) )}}" ] }""" );
            status.ShouldBe( RunStatus.Failed );
            texts.ShouldContain( t => t.StartsWith( "\"ckonf:App:AppIdentity:Local:PartyClient:A:Types\": the Poco type 'CK.AppIdentity.Engine.Tests.Spaces.ISomePoco' is not a type of the client 'A' (its \"Types\" are packages): a Poco travels by the frontier of the client (add it to its frontier) or a package of the client registers it: remove it." ) );

            // A party feature, a service: a client uses the services of its App.
            (status, texts) = await RunAsync( $$"""{ "Web": true, "Types": [ "{{Name( typeof( Fake.FakePartyFeatureDriver ) )}}", "{{Name( typeof( ApplicationIdentityService ) )}}" ] }""" );
            status.ShouldBe( RunStatus.Failed );
            texts.ShouldContain( t => t.Contains( "the type 'CK.AppIdentity.Engine.Tests.Fake.FakePartyFeatureDriver' is in no space of a client feature (a party feature): a client uses the services of its App" ) );
            texts.ShouldContain( t => t.Contains( "the type 'CK.AppIdentity.ApplicationIdentityService' is in no space of a client feature (a " ) );
        }

        [Test]
        public async Task the_ExcludedTypes_of_a_client_are_neither_services_nor_Pocos_Async()
        {
            var (status, texts) = await RunAsync( $$"""{ "Web": true, "ExcludedTypes": [ "{{Name( typeof( ISomePoco ) )}}", "{{Name( typeof( ApplicationIdentityService ) )}}" ] }""" );
            status.ShouldBe( RunStatus.Failed );
            texts.ShouldContain( t => t.StartsWith( "\"ckonf:App:AppIdentity:Local:PartyClient:A:ExcludedTypes\": the Poco type 'CK.AppIdentity.Engine.Tests.Spaces.ISomePoco' travels by the frontier of the client 'A': exclude it from its frontier." ) );
            texts.ShouldContain( t => t.Contains( "'CK.AppIdentity.ApplicationIdentityService' is not a type of the client 'A' (a client uses the services of its App): remove it." ) );

            // A client feature (a package) can be excluded.
            (status, _) = await RunAsync( $$"""{ "Web": true, "ExcludedTypes": [ "{{Name( typeof( ScriptClientFeature ) )}}" ] }""" );
            status.ShouldNotBe( RunStatus.Failed );
        }

        [Test]
        public async Task the_Space_of_a_client_feature_must_be_a_space_kind_Async()
        {
            var (status, texts) = await RunAsync( """{ "BadSpace": true }""", typeof( BadSpaceClientFeature ) );
            status.ShouldBe( RunStatus.Failed );
            texts.ShouldContain( t => t.StartsWith( "The client feature 'CK.AppIdentity.Engine.Tests.Spaces.BadSpaceClientFeature' declares the Space 'System.IDisposable' that is not a space kind" ) );
        }
    }
}
