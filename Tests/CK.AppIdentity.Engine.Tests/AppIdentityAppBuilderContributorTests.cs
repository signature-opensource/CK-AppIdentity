using CK.Core;
using CK.Setup;
using NUnit.Framework;
using Shouldly;
using System;
using System.Linq;
using static CK.Testing.MonitorTestHelper;

namespace CK.AppIdentity.Engine.Tests;

[TestFixture]
public class AppIdentityAppBuilderContributorTests
{
    static AppBuilderContext CreateContext( string appJson )
    {
        var engine = new EngineConfiguration();
        var section = ImmutableConfigurationSection.CreateFromJson( "ckonf:Apps", "Front", appJson );
        var app = new AppConfiguration( "Front", TestHelper.TestProjectFolder, TestHelper.TestProjectFolder, section, engine.FirstBinPath );
        return new AppBuilderContext( engine, [app] );
    }

    const string FakeType = "CK.AppIdentity.Engine.Tests.Fake.FakeClientFeature, CK.AppIdentity.Engine.Tests";
    const string OtherType = "CK.AppIdentity.Engine.Tests.Fake.FakeService, CK.AppIdentity.Engine.Tests";

    [Test]
    public void the_Compile_view_of_a_feature_is_read_by_the_contributor_and_its_Compile_keys_are_burnt()
    {
        var context = CreateContext( """
            {
              "FullName": "Sample/$Front",
              "Local": { "PartyClient": { "App": { "Build": { "Port": 3000, "Window": true }, "Serve": true } } }
            }
            """ );
        context.Apps[0].ConfigurableTypes = [typeof( Fake.BuildClientFeature ), typeof( Fake.ServeClientFeature ), typeof( Fake.WindowOption )];
        var c = new AppIdentityAppBuilderContributor();
        c.Contribute( TestHelper.Monitor, context ).ShouldBeTrue();
        var app = c.Clients.ShouldHaveSingleItem();
        app.GetCompileView<Fake.BuildConfiguration>( "Build" ).ShouldNotBeNull().Port.ShouldBe( 3000 );
        app.GetCompileView<Fake.BuildConfiguration>( "Serve" ).ShouldBeNull( "Serve has no model." );
        // The Compile keys of the model are burnt (the option "Window" is not); the section stays declared.
        context.Apps[0].CompileKeys.ShouldBe( ["Local:PartyClient:App:Build:Port"] );
        context.Apps[0].CompileValues.ShouldBe( ["Local:PartyClient:App:Build:Port"] );
        context.Apps[0].DeclarationKeys.ShouldContain( "Local:PartyClient:App:Build" );
        // The build knows the options that the configuration enables.
        app.IsOptionEnabled( "Build", typeof( Fake.WindowOption ) ).ShouldBeTrue();
        app.IsOptionEnabled( "Serve", typeof( Fake.WindowOption ) ).ShouldBeFalse();
        app.IsOptionEnabled( "Nope", typeof( Fake.WindowOption ) ).ShouldBeFalse();
        // The architecture of the host describes the party and its client: the features, their options and their
        // compile time choices.
        var architecture = context.Apps[0].Architecture;
        architecture.Select( s => s.Title ).ShouldBe( ["The party '$Front'", "The client 'App' of '$Front'"] );
        architecture[0].Markdown.ShouldContain( "- Full name: `Sample/$Front/#Dev`" );
        var client = architecture[1].Markdown.ReplaceLineEndings( "\n" );
        client.ShouldContain( "### Client feature `Build`\n\nPackage: `CK.AppIdentity.Engine.Tests`\n\nOptions: `Window`\n\nBuild time:\n\n| Key | Value |\n|---|---|\n| Port | `3000` |\n" );
        client.ShouldContain( "### Client feature `Serve`" );

        // An unknown key of a feature that has Compile values is a build error.
        context = CreateContext( """{ "FullName": "Sample/$Front", "Local": { "PartyClient": { "App": { "Build": { "Nope": 1 } } } } }""" );
        context.Apps[0].ConfigurableTypes = [typeof( Fake.BuildClientFeature ), typeof( Fake.WindowOption )];
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            new AppIdentityAppBuilderContributor().Contribute( TestHelper.Monitor, context ).ShouldBeFalse();
            texts.ShouldContain( t => t.Contains( "Nope" ) );
        }
    }

    [Test]
    public void the_declared_clients_are_exposed_with_their_features_and_their_type_set()
    {
        var context = CreateContext( $$"""
            {
              "FullName": "Sample/$Front",
              "Local": {
                "ExcludedTypes": [ "{{OtherType}}" ],
                "PartyClient": {
                  "App": { "Types": [ "{{FakeType}}" ], "NgApp": { "ActiveCultures": "fr", "RequestPath": "/" }, "Hosting": true },
                  "Tool": { "Types": [ "{{FakeType}}" ], "Native": { "Store": "Play" } }
                }
              },
              "Parties": [ { "FullName": "Tenant/$Tenant", "Local": { "Types": [ "{{OtherType}}" ] } } ]
            }
            """ );
        var c = new AppIdentityAppBuilderContributor();
        c.Contribute( TestHelper.Monitor, context ).ShouldBeTrue();
        c.Clients.Select( x => x.Name ).ShouldBe( ["App", "Tool"] );
        c.Clients[0].Features.Keys.ShouldBe( ["NgApp", "Hosting"], ignoreOrder: true );
        c.Clients[1].Features.Keys.ShouldBe( ["Native"] );
        // The type sets: the parties' and the clients' (the exclusions of the party apply to its clients).
        var binPath = context.Apps[0].BinPathConfiguration;
        binPath.TypeSets.Select( s => s.Name ).ShouldBe( ["$Front", "$Tenant", "App", "Tool"], ignoreOrder: true );
        binPath.FindTypeSet( "App" ).ShouldNotBeNull().Types.ShouldBe( [typeof( Fake.FakeClientFeature )] );
        binPath.FindTypeSet( "App" )!.ExcludedTypes.ShouldBe( [typeof( Fake.FakeService )] );
        binPath.FindTypeSet( "$Tenant" ).ShouldNotBeNull().Types.ShouldBe( [typeof( Fake.FakeService )] );
        // The clients are the anchors of the restrictions of the client features.
        context.Apps[0].Anchors.Where( a => a.Kinds.Contains( "Client" ) ).Select( a => a.Path ).ShouldBe( ["Local:PartyClient:App", "Local:PartyClient:Tool"], ignoreOrder: true );
        context.Apps[0].CompileKeys.ShouldBe( ["Local:ExcludedTypes", "Local:PartyClient:App:Types", "Local:PartyClient:Tool:Types", "Parties:0:Local:Types"], ignoreOrder: true );

        // A client that no contributor builds is an error, and a client has one build feature.
        c.Clients[0].SetHandled( "NgApp" ).ShouldBeTrue();
        c.Clients[0].SetHandled( "ViteApp" ).ShouldBeFalse();
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            c.OnContributed( TestHelper.Monitor, context ).ShouldBeFalse();
            texts.ShouldContain( t => t.Contains( "No package builds the client 'Tool' of App 'Front'" ) );
        }
        c.Clients[1].SetHandled( "NgApp" );
        c.OnContributed( TestHelper.Monitor, context ).ShouldBeTrue();
    }
    [Test]
    public void the_parties_are_the_anchors_of_the_restrictions()
    {
        var context = CreateContext( """
            {
              "FullName": "Sample/$Front",
              "Defaults": { "KeyManagement": { "AutoTrustKey": "Once" } },
              "Local": { "HttpEndpoint": true },
              "Parties": [
                { "PartyName": "$Back", "Address": "tcp:127.0.0.1:3712" },
                { "PartyName": "$Worker-{Name}", "MaxInstanceCount": 5 },
                { "PartyName": "$Cart-{Index}", "InstanceCount": 2 }
              ]
            }
            """ );
        var contributor = new AppIdentityAppBuilderContributor();
        contributor.Contribute( TestHelper.Monitor, context ).ShouldBeTrue();
        var app = context.Apps[0];
        app.InitSections.ShouldBe( ["FullName", "Defaults", "Local", "Parties"], ignoreOrder: true );
        var anchors = app.Anchors.ToDictionary( a => a.Path );
        anchors.Keys.ShouldBe( ["Local", "Parties:0", "Parties:1", "Parties:2"], ignoreOrder: true );
        anchors["Local"].Kinds.ShouldBe( ["Party", "Local"], ignoreOrder: true );
        anchors["Parties:0"].Kinds.ShouldBe( ["Party", "Remote"], ignoreOrder: true );
        anchors["Parties:1"].Kinds.ShouldContain( "OpenedRemoteTemplate" );
        anchors["Parties:2"].Kinds.ShouldContain( "RemoteTemplate" );
        anchors["Parties:2"].Kinds.ShouldNotContain( "OpenedRemoteTemplate" );
        anchors["Parties:1"].Fallbacks.ShouldBe( ["Defaults"] );

        // The address of a remote is per deployment ([assembly: ConfigurationPerDeployment( "Remote:Address" )] of the
        // engine): in every remote (and the "Defaults" above them).
        AppContextConfiguration.CollectPerDeploymentKeys( TestHelper.Monitor, app, [], [contributor], out var perDeployment ).ShouldBeTrue();
        perDeployment.Select( k => k.Pattern ).ShouldBe( ["Parties:[*]:Address", "Defaults:Address"] );

        // What KeyManagement declares: the Opened template gets "Never" (the "Defaults" say "Once").
        var restriction = new PackageConfigurationLock( "KeyManagementFeatureDriver",
                                                        ["KeyManagement"],
                                                        new ConfigurationLockAttribute( "OpenedRemoteTemplate:AutoTrustKey", ConfigurationLevel.Compile ) { Value = "Never" } );
        AppContextConfiguration.ApplyLocks( TestHelper.Monitor, app, [restriction] ).ShouldBeTrue();
        app.BinPathConfiguration.CompiledValues.Count.ShouldBe( 1 );
        app.BinPathConfiguration.CompiledValues["CK-AppIdentity:Parties:1:KeyManagement:AutoTrustKey"].ShouldBe( "Never" );
        app.BurntKeys.ShouldBe( ["Parties:1:KeyManagement:AutoTrustKey"] );
    }

    [Test]
    public void the_sections_of_an_option_are_in_each_of_its_concrete_owners()
    {
        var c = new AppIdentityAppBuilderContributor();
        Type[] appTypes = [typeof( Fake.FakePartyFeatureDriver ), typeof( Fake.MainOption ),
                           typeof( Fake.FakeClientFeature ), typeof( Fake.FakeDerivedClientFeature ), typeof( Fake.CachingOption ), typeof( Fake.DerivedOnlyOption )];
        c.ResolveSections( typeof( Fake.MainOption ), appTypes ).ShouldBe( ["FakeParty:Main"] );
        // An option of a base owner applies to the derived owners.
        c.ResolveSections( typeof( Fake.CachingOption ), appTypes ).ShouldBe( ["Fake:Caching", "FakeDerived:Caching"], ignoreOrder: true );
        c.ResolveSections( typeof( Fake.DerivedOnlyOption ), appTypes ).ShouldBe( ["FakeDerived:DerivedOnly"] );
        // A feature is its configurable name (the default).
        c.ResolveSections( typeof( Fake.FakePartyFeatureDriver ), appTypes ).ShouldBeNull();
    }

    [Test]
    public void the_kinds_of_the_anchors_are_declared_and_the_models_are_resolved_with_their_kind()
    {
        var c = new AppIdentityAppBuilderContributor();
        // All of them, even the ones that an App may not have: a restriction that names another kind is an error.
        c.AnchorKinds.ShouldBe( ["Party", "Local", "TenantDomain", "TenantTemplate", "Remote", "RemoteTemplate", "OpenedRemoteTemplate", "Client"], ignoreOrder: true );
        // A client feature and its option are read in the clients.
        c.ResolveModel( typeof( Fake.BuildClientFeature ) ).ShouldBe( (typeof( Fake.BuildConfiguration ), "Client") );
        c.ResolveModel( typeof( Fake.WindowOption ) ).ShouldBe( (typeof( Fake.WindowOptionConfiguration ), "Client") );
        // An option of a symmetric feature is read in every party, as its feature.
        c.ResolveModel( typeof( Fake.MainOption ) ).ShouldBe( (typeof( Fake.MainOptionConfiguration ), "Party") );
        c.ResolveModel( typeof( Modeled.ModeledFeatureDriver ) ).ShouldBe( (typeof( Modeled.ModeledFeatureConfiguration ), "Party") );
        // The Local side of an asymmetric feature is read in the local parties.
        c.ResolveModel( typeof( Modeled.AsymLocalDriver ) ).ShouldBe( (typeof( Modeled.ModeledFeatureConfiguration ), "Local") );
        // No model: nothing to declare.
        c.ResolveModel( typeof( Fake.FakePartyFeatureDriver ) ).ShouldBeNull();
        c.ResolveModel( typeof( Fake.CachingOption ) ).ShouldBeNull();
        c.ResolveModel( typeof( string ) ).ShouldBeNull();
    }

    [Test]
    public void the_keys_of_the_party_are_projected_in_CK_AppIdentity()
    {
        var context = CreateContext( """
            {
              "FullName": "Sample/$Front",
              "Defaults": { "ListeningAddress": [ "tcp:127.0.0.1:37300" ] },
              "Local": { "HttpEndpoint": true },
              "Parties": [ { "PartyName": "$Back" } ],
              "Logging": { "LogLevel": { "Default": "Warning" } }
            }
            """ );
        new AppIdentityAppBuilderContributor().Contribute( TestHelper.Monitor, context ).ShouldBeTrue();
        context.Apps[0].ProjectedSections.ShouldBe( new[] { "FullName", "Defaults", "Local", "Parties" }.ToDictionary( k => k, _ => "CK-AppIdentity" ), ignoreOrder: true );
    }

    [TestCase( """{ "FullName": "Sample/$Front", "Local": { "Types": [ "No.Such.Type, No.Such.Assembly" ] } }""",
               "Unable to find the type 'No.Such.Type, No.Such.Assembly' of \"ckonf:Apps:Front:Local:Types:0\"" )]
    [TestCase( """{ "FullName": "Sample/$Front", "Local": { "ExcludedTypes": [ "CK.AppIdentity.Engine.Tests.Fake.FakeService, CK.AppIdentity.Engine.Tests" ], "PartyClient": { "App": { "Types": [ "CK.AppIdentity.Engine.Tests.Fake.FakeService, CK.AppIdentity.Engine.Tests" ] } } } }""",
               "The type set 'App' (\"ckonf:Apps:Front:Local:PartyClient:App\") adds the type" )]
    [TestCase( """{ "FullName": "not a valid full name!" }""",
               "Invalid party in App 'Front'" )]
    public void invalid_parties_are_build_errors( string json, string expected )
    {
        var context = CreateContext( json );
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            new AppIdentityAppBuilderContributor().Contribute( TestHelper.Monitor, context ).ShouldBeFalse();
            texts.ShouldContain( t => t.Contains( expected ), $"Expected: {expected}" );
        }
    }

    [Test]
    public void an_App_without_the_keys_of_a_party_is_not_a_party()
    {
        var context = CreateContext( """{ "Logging": {} }""" );
        var c = new AppIdentityAppBuilderContributor();
        c.Contribute( TestHelper.Monitor, context ).ShouldBeTrue();
        c.Clients.ShouldBeEmpty();
        context.Apps[0].ProjectedSections.ShouldBeEmpty();
    }

    [Test]
    public void a_fleet_App_is_checked_for_each_instance_and_its_instances_share_the_type_sets()
    {
        var context = CreateContext( """
            {
              "Instances": [ "Red", "Blue" ],
              "FullName": "Sample/$Trolley-{Name}/#Dev",
              "Local": { "HttpEndpoint": { "Urls": "http://localhost:{5400+Index}" } },
              "Parties": [ { "FullName": "Shop-{Name}/$Shop-{Name}", "InstanceCount": 2 } ]
            }
            """ );
        new AppIdentityAppBuilderContributor().Contribute( TestHelper.Monitor, context ).ShouldBeTrue();
        // The sets are named after the templates: an instance finds its set at run time ("$Trolley-Red").
        context.Apps[0].BinPathConfiguration.TypeSets.Select( s => s.Name ).ShouldBe( ["$Trolley-{Name}", "$Shop-{Name}"], ignoreOrder: true );
        // The size of a fleet is the one of a deployment (a rule of the App builder).
        AppContextConfiguration.CollectPerDeploymentKeys( TestHelper.Monitor, context.Apps[0], [], [], out var perDeployment ).ShouldBeTrue();
        perDeployment.Select( k => k.Pattern ).ShouldBe( ["InstanceCount", "Instances", "MaxInstanceCount"], ignoreOrder: true );
    }

    [TestCase( """{ "InstanceCount": 2, "FullName": "Sample/$Trolley/#Dev" }""", "must use the \"{Name}\" or \"{Index}\" placeholder" )]
    [TestCase( """{ "InstanceCount": 0, "FullName": "Sample/$Trolley-{Name}/#Dev" }""", "A positive integer is expected" )]
    public void invalid_fleets_are_build_errors( string json, string expected )
    {
        var context = CreateContext( json );
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            new AppIdentityAppBuilderContributor().Contribute( TestHelper.Monitor, context ).ShouldBeFalse();
            texts.ShouldContain( t => t.Contains( expected ), $"Expected: {expected}" );
        }
    }
}
