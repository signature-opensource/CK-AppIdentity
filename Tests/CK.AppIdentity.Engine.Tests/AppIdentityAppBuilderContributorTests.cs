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

    // Runs the contributor of the parties then the one of the clients, as the builder does.
    static bool Contribute( AppBuilderContext context, out PartyClientAppBuilderContributor clients )
    {
        var parties = new AppIdentityAppBuilderContributor();
        clients = new PartyClientAppBuilderContributor( parties );
        return parties.Contribute( TestHelper.Monitor, context ) & clients.Contribute( TestHelper.Monitor, context );
    }

    const string FakeType = "CK.AppIdentity.Engine.Tests.Fake.FakeClientFeature, CK.AppIdentity.Engine.Tests";
    const string OtherType = "CK.AppIdentity.Engine.Tests.Fake.FakeService, CK.AppIdentity.Engine.Tests";

    [Test]
    public void the_Compile_view_of_a_feature_is_read_by_the_contributor_and_its_Compile_keys_are_burnt()
    {
        var context = CreateContext( """
            {
              "AppIdentity": {
                "FullName": "Sample/$Front",
                "Local": { "PartyClient": { "App": { "Build": { "Port": 3000, "Window": true }, "Serve": true } } }
              }
            }
            """ );
        context.Apps[0].ConfigurableTypes = [typeof( Fake.BuildClientFeature ), typeof( Fake.ServeClientFeature ), typeof( Fake.WindowOption )];
        Contribute( context, out var c ).ShouldBeTrue();
        var app = c.Clients.ShouldHaveSingleItem();
        app.GetCompileView<Fake.BuildConfiguration>( "Build" ).ShouldNotBeNull().Port.ShouldBe( 3000 );
        app.GetCompileView<Fake.BuildConfiguration>( "Serve" ).ShouldBeNull( "Serve has no model." );
        // The Compile keys of the model are burnt (the option "Window" is not); the section stays declared.
        context.Apps[0].CompileKeys.ShouldBe( ["AppIdentity:Local:PartyClient:App:Build:Port"] );
        context.Apps[0].CompileValues.ShouldBe( ["AppIdentity:Local:PartyClient:App:Build:Port"] );
        context.Apps[0].DeclarationKeys.ShouldContain( "AppIdentity:Local:PartyClient:App:Build" );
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
        context = CreateContext( """{ "AppIdentity": { "FullName": "Sample/$Front", "Local": { "PartyClient": { "App": { "Build": { "Nope": 1 } } } } } }""" );
        context.Apps[0].ConfigurableTypes = [typeof( Fake.BuildClientFeature ), typeof( Fake.WindowOption )];
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            Contribute( context, out _ ).ShouldBeFalse();
            texts.ShouldContain( t => t.Contains( "Nope" ) );
        }
    }

    [TestCase( """{ "NeedsBuild": true }""", true )]
    [TestCase( """{ "NeedsBuild": true, "Build": { "Port": 1 } }""", true )]
    [TestCase( """{ "NeedsBuild": true, "Build": false }""", false )]
    public void a_client_has_the_client_features_that_its_features_require( string client, bool success )
    {
        var context = CreateContext( $$"""{ "AppIdentity": { "FullName": "Sample/$Front", "Local": { "PartyClient": { "App": {{client}} } } } }""" );
        context.Apps[0].ConfigurableTypes = [typeof( Fake.BuildClientFeature ), typeof( Fake.NeedsBuildClientFeature ), typeof( Fake.ServeClientFeature )];
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            Contribute( context, out var c ).ShouldBe( success );
            var app = c.Clients.ShouldHaveSingleItem();
            app.HasFeature( "build" ).ShouldBe( success );
            app.HasFeature( "Serve" ).ShouldBeFalse();
            app.TypeSet.DeclaredKeys["Build"].ShouldBe( success );
            if( !success ) texts.ShouldContain( t => t.Contains( "has \"NeedsBuild\" that requires \"Build\": remove \"Build\": false." ) );
            else if( !app.Features.ContainsKey( "Build" ) )
            {
                app.EnabledFeatures["Build"].ShouldBe( "NeedsBuild" );
                context.Apps[0].Architecture.Last().Markdown.ShouldContain( "### Client feature `Build`\n\nRequired by `NeedsBuild`." );
            }
        }
    }

    [Test]
    public void the_declared_clients_are_exposed_with_their_features_and_their_type_set()
    {
        var context = CreateContext( $$"""
            {
              "AppIdentity": {
                "FullName": "Sample/$Front",
                "Local": {
                  "PartyClient": {
                    "App": { "Types": [ "{{FakeType}}" ], "NgApp": { "ActiveCultures": "fr", "RequestPath": "/" }, "Hosting": true },
                    "Tool": { "Types": [ "{{FakeType}}" ], "Native": { "Store": "Play" } }
                  }
                },
                "Tenants": { "Tenant": { "Local": {} } }
              }
            }
            """ );
        Contribute( context, out var c ).ShouldBeTrue();
        c.Clients.Select( x => x.Name ).ShouldBe( ["App", "Tool"] );
        c.Clients[0].Features.Keys.ShouldBe( ["NgApp", "Hosting"], ignoreOrder: true );
        c.Clients[1].Features.Keys.ShouldBe( ["Native"] );
        // The type sets: the clients' only (the set of a local party is written with names: the engine computes it).
        var binPath = context.Apps[0].BinPathConfiguration;
        binPath.TypeSets.Select( s => s.Name ).ShouldBe( ["App", "Tool"], ignoreOrder: true );
        binPath.FindTypeSet( "App" ).ShouldNotBeNull().Types.ShouldBe( [typeof( Fake.FakeClientFeature )] );
        binPath.FindTypeSet( "App" )!.Parent.ShouldBeNull();
        // The clients are the anchors of the restrictions of the client features.
        context.Apps[0].Anchors.Where( a => a.Kinds.Contains( "Client" ) ).Select( a => a.Path ).ShouldBe( ["AppIdentity:Local:PartyClient:App", "AppIdentity:Local:PartyClient:Tool"], ignoreOrder: true );
        context.Apps[0].CompileKeys.ShouldBe( ["AppIdentity:Local:PartyClient:App:Types",
                                               "AppIdentity:Local:PartyClient:Tool:Types"], ignoreOrder: true );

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
              "AppIdentity": {
                "FullName": "Sample/$Front",
                "Defaults": { "KeyManagement": { "AutoTrustKey": "Once" } },
                "Local": { "HttpEndpoint": true },
                "Remotes": {
                  "Back": { "Address": "tcp:127.0.0.1:3712" },
                  "Worker-{Name}": { "MaxInstanceCount": 5 },
                  "Cart-{Index}": { "InstanceCount": 2 }
                }
              }
            }
            """ );
        var contributor = new AppIdentityAppBuilderContributor();
        contributor.Contribute( TestHelper.Monitor, context ).ShouldBeTrue();
        var app = context.Apps[0];
        app.InitSections.ShouldBe( ["AppIdentity"] );
        var anchors = app.Anchors.ToDictionary( a => a.Path );
        anchors.Keys.ShouldBe( ["AppIdentity:Local", "AppIdentity:Remotes:Back", "AppIdentity:Remotes:Worker-{Name}", "AppIdentity:Remotes:Cart-{Index}"], ignoreOrder: true );
        anchors["AppIdentity:Local"].Kinds.ShouldBe( ["Party", "Local"], ignoreOrder: true );
        anchors["AppIdentity:Remotes:Back"].Kinds.ShouldBe( ["Party", "Remote"], ignoreOrder: true );
        anchors["AppIdentity:Remotes:Worker-{Name}"].Kinds.ShouldContain( "OpenedRemoteTemplate" );
        anchors["AppIdentity:Remotes:Cart-{Index}"].Kinds.ShouldContain( "RemoteTemplate" );
        anchors["AppIdentity:Remotes:Cart-{Index}"].Kinds.ShouldNotContain( "OpenedRemoteTemplate" );
        anchors["AppIdentity:Remotes:Worker-{Name}"].Fallbacks.ShouldBe( ["AppIdentity:Defaults"] );

        // What KeyManagement declares: the Opened template gets "Never" (the "Defaults" say "Once").
        var restriction = new PackageConfigurationLock( "KeyManagementFeatureDriver",
                                                        ["KeyManagement"],
                                                        new ConfigurationLockAttribute( "OpenedRemoteTemplate:AutoTrustKey", ConfigurationLevel.Compile ) { Value = "Never" } );
        AppContextConfiguration.ApplyLocks( TestHelper.Monitor, app, [restriction] ).ShouldBeTrue();
        app.BinPathConfiguration.CompiledValues.Count.ShouldBe( 1 );
        app.BinPathConfiguration.CompiledValues["AppIdentity:Remotes:Worker-{Name}:KeyManagement:AutoTrustKey"].ShouldBe( "Never" );
        app.BurntKeys.ShouldBe( ["AppIdentity:Remotes:Worker-{Name}:KeyManagement:AutoTrustKey"] );
    }

    [Test]
    public void the_Compile_views_of_the_features_of_every_party_are_read_along_their_levels_and_burnt_where_they_are_written()
    {
        var context = CreateContext( """
            {
              "AppIdentity": {
                "FullName": "Sample/$Front",
                "Local": { "FakeCompiled": { "Mode": "Root", "Timeout": 10 } },
                "Remotes": {
                  "Defaults": { "FakeCompiled": { "Mode": "Remotes" } },
                  "Back": { "Address": "tcp:127.0.0.1:3712", "FakeCompiled": { "Mode": "Back" } },
                  "Mail": { "Address": "tcp:127.0.0.1:3713" },
                  "Off": { "Address": "tcp:127.0.0.1:3714", "FakeCompiled": false },
                  "Cart-{Index}": { "InstanceCount": 2, "FakeCompiled": { "Timeout": 5 } }
                },
                "Tenants": {
                  "Acme": { "Local": { "FakeCompiled": true } }
                }
              }
            }
            """ );
        context.Apps[0].ConfigurableTypes = [typeof( Fake.FakeCompiledFeatureDriver )];
        var contributor = new AppIdentityAppBuilderContributor();
        contributor.Contribute( TestHelper.Monitor, context ).ShouldBeTrue();
        var views = contributor.Parties.ShouldHaveSingleItem().CompileViews.ToDictionary( v => v.Party.Path[("ckonf:Apps:Front:".Length)..] );
        views.Keys.ShouldBe( ["AppIdentity:Local", "AppIdentity:Remotes:Back", "AppIdentity:Remotes:Mail", "AppIdentity:Remotes:Off",
                              "AppIdentity:Remotes:Cart-{Index}", "AppIdentity:Tenants:Acme:Local"], ignoreOrder: true );
        views["AppIdentity:Local"].Party.IsLocal.ShouldBeTrue();
        views["AppIdentity:Remotes:Cart-{Index}"].Party.IsTemplate.ShouldBeTrue();
        // The Compile values only (the others keep their defaults), the nearest level wins.
        Mode( "AppIdentity:Local" ).ShouldBe( "Root" );
        views["AppIdentity:Local"].Get<Fake.CompiledFeatureConfiguration>( "FakeCompiled" ).ShouldNotBeNull().Timeout.ShouldBe( 30 );
        Mode( "AppIdentity:Remotes:Back" ).ShouldBe( "Back" );
        Mode( "AppIdentity:Remotes:Mail" ).ShouldBe( "Remotes", "Not declared: an opt-out feature, its value from the \"Defaults\"." );
        Mode( "AppIdentity:Remotes:Cart-{Index}" ).ShouldBe( "Remotes" );
        Mode( "AppIdentity:Tenants:Acme:Local" ).ShouldBeNull( "The \"Defaults\" of the remotes are not above the tenant." );
        views["AppIdentity:Remotes:Off"].FeatureKeys.ShouldBeEmpty( "Turned off." );
        contributor.GetPartyCompileView<Fake.CompiledFeatureConfiguration>( context.Apps[0], "FakeCompiled" ).ShouldNotBeNull().Mode.ShouldBe( "Root" );
        // Every written Compile value is burnt, the "Defaults" included; the sections stay declared.
        context.Apps[0].CompileValues.ShouldBe( ["AppIdentity:Local:FakeCompiled:Mode",
                                                 "AppIdentity:Remotes:Back:FakeCompiled:Mode",
                                                 "AppIdentity:Remotes:Defaults:FakeCompiled:Mode"], ignoreOrder: true );
        context.Apps[0].DeclarationKeys.ShouldBe( ["AppIdentity:Local:FakeCompiled",
                                                   "AppIdentity:Remotes:Back:FakeCompiled",
                                                   "AppIdentity:Remotes:Defaults:FakeCompiled",
                                                   "AppIdentity:Remotes:Cart-{Index}:FakeCompiled"], ignoreOrder: true );

        string? Mode( string path ) => views[path].Get<Fake.CompiledFeatureConfiguration>( "FakeCompiled" ).ShouldNotBeNull().Mode;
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
        var clients = new PartyClientAppBuilderContributor( c );
        // All of them, even the ones that an App may not have: a restriction that names another kind is an error.
        c.SectionKinds.ShouldBe( ["Party", "Local", "TenantDomain", "TenantTemplate", "Remote", "RemoteTemplate", "OpenedRemoteTemplate"], ignoreOrder: true );
        clients.SectionKinds.ShouldBe( ["Client"] );
        // A client feature and its option are read in the clients: the contributor of the clients resolves them.
        clients.ResolveModel( typeof( Fake.BuildClientFeature ) ).ShouldBe( (typeof( Fake.BuildConfiguration ), "Client") );
        clients.ResolveModel( typeof( Fake.WindowOption ) ).ShouldBe( (typeof( Fake.WindowOptionConfiguration ), "Client") );
        c.ResolveModel( typeof( Fake.BuildClientFeature ) ).ShouldBeNull();
        c.ResolveModel( typeof( Fake.WindowOption ) ).ShouldBeNull();
        clients.ResolveModel( typeof( Fake.MainOption ) ).ShouldBeNull();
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
    public void the_AppIdentity_section_of_the_App_is_the_one_of_the_host_read_at_start()
    {
        var context = CreateContext( """
            {
              "AppIdentity": {
                "FullName": "Sample/$Front",
                "Defaults": { "ListeningAddress": [ "tcp:127.0.0.1:37300" ] },
                "Local": { "HttpEndpoint": true },
                "Remotes": { "Back": {} }
              },
              "Logging": { "LogLevel": { "Default": "Warning" } }
            }
            """ );
        new AppIdentityAppBuilderContributor().Contribute( TestHelper.Monitor, context ).ShouldBeTrue();
        context.Apps[0].InitSections.ShouldBe( ["AppIdentity"] );
    }

    [TestCase( """{ "AppIdentity": { "FullName": "Sample/$Front", "Local": { "Types": [ "CK.AppIdentity.Engine.Tests.Fake.FakeService, CK.AppIdentity.Engine.Tests" ] } } }""",
               "\"ckonf:Apps:Front:AppIdentity:Local:Types\": a local party has no \"Types\"." )]
    [TestCase( """{ "AppIdentity": { "FullName": "Sample/$Front", "Tenants": { "Acme": { "Local": { "ExcludedTypes": [ "CK.AppIdentity.Engine.Tests.Fake.FakeService, CK.AppIdentity.Engine.Tests" ] } } } } }""",
               "\"ckonf:Apps:Front:AppIdentity:Tenants:Acme:Local:ExcludedTypes\": a local party has no \"ExcludedTypes\"." )]
    [TestCase( """{ "AppIdentity": { "FullName": "not a valid full name!" } }""",
               "Invalid party in App 'Front'" )]
    [TestCase( """{ "AppIdentity": { "FullName": "Sample/$Front", "Parties": [ { "PartyName": "$Back" } ] } }""",
               "Invalid party in App 'Front'" )]
    public void invalid_parties_are_build_errors( string json, string expected )
    {
        var context = CreateContext( json );
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            Contribute( context, out _ ).ShouldBeFalse();
            texts.ShouldContain( t => t.Contains( expected ), $"Expected: {expected}" );
        }
    }

    // The clients are read by their model (PartyClientConfiguration), as the run time reads them.
    [TestCase( """{ "AppIdentity": { "FullName": "Sample/$Front", "Local": { "PartyClient": { "App": 3 } } } }""",
               "'ckonf:Apps:Front:AppIdentity:Local:PartyClient:App' must be a section, true or false." )]
    [TestCase( """{ "AppIdentity": { "FullName": "Sample/$Front", "Defaults": { "PartyClient": { "App": { "NgApp": true } } } } }""",
               "'ckonf:Apps:Front:AppIdentity:Defaults:PartyClient:App' can't be set here" )]
    public void invalid_clients_are_build_errors( string json, string expected )
    {
        var context = CreateContext( json );
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            Contribute( context, out _ ).ShouldBeFalse();
            texts.ShouldContain( t => t.Contains( expected ), $"Expected: {expected}" );
        }
    }

    [Test]
    public void a_party_without_clients_has_no_declared_clients()
    {
        // "PartyClient" is opt-out: false makes a party without clients.
        var context = CreateContext( """{ "AppIdentity": { "FullName": "Sample/$Front", "Local": { "PartyClient": false } } }""" );
        Contribute( context, out var c ).ShouldBeTrue();
        c.Clients.ShouldBeEmpty();
    }

    [Test]
    public void an_App_without_an_AppIdentity_section_is_not_a_party()
    {
        // The keys of a party directly in the App are not a party anymore.
        var context = CreateContext( """{ "FullName": "Sample/$Front", "Logging": {} }""" );
        Contribute( context, out var c ).ShouldBeTrue();
        c.Clients.ShouldBeEmpty();
        context.Apps[0].InitSections.ShouldBeEmpty();
        context.Apps[0].Anchors.ShouldBeEmpty();
        context.Apps[0].BinPathConfiguration.TypeSets.ShouldBeEmpty();
    }

    [Test]
    public void a_fleet_App_is_checked_for_each_instance()
    {
        var context = CreateContext( """
            {
              "Instances": [ "Red", "Blue" ],
              "AppIdentity": {
                "FullName": "Sample/$Trolley-{Name}/#Dev",
                "Local": { "HttpEndpoint": { "Urls": "http://localhost:{5400+Index}" } },
                "Remotes": { "Shop-{Name}": { "InstanceCount": 2 } }
              }
            }
            """ );
        new AppIdentityAppBuilderContributor().Contribute( TestHelper.Monitor, context ).ShouldBeTrue();
        // The set of the party is computed by the engine (named after the template: an instance finds its set at run
        // time, "$Trolley-Red"): no named set in the BinPath.
        context.Apps[0].BinPathConfiguration.TypeSets.ShouldBeEmpty();
        // The size of a fleet is the one of a deployment (a rule of the App builder).
        AppContextConfiguration.CollectPerDeploymentKeys( TestHelper.Monitor, context.Apps[0], [], [], out var perDeployment ).ShouldBeTrue();
        perDeployment.Select( k => k.Pattern ).ShouldBe( ["InstanceCount", "Instances", "MaxInstanceCount"], ignoreOrder: true );
    }

    [TestCase( """{ "InstanceCount": 2, "AppIdentity": { "FullName": "Sample/$Trolley/#Dev" } }""", "must use the \"{Name}\" or \"{Index}\" placeholder" )]
    [TestCase( """{ "InstanceCount": 0, "AppIdentity": { "FullName": "Sample/$Trolley-{Name}/#Dev" } }""", "A positive integer is expected" )]
    [TestCase( """{ "InstanceCount": 2, "AppIdentity": { "FullName": "Sample/$Trolley-{Name}/#Dev", "Tenants": { "Shop": {} } } }""",
               "The fleet App 'Front' can't have \"Tenants\" ('ckonf:Apps:Front:AppIdentity:Tenants'): each process of a fleet is one party." )]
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
