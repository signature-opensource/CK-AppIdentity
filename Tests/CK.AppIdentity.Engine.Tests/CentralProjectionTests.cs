using CK.Core;
using CK.Setup;
using NUnit.Framework;
using Shouldly;
using System;
using System.IO;
using System.Linq;
using static CK.Testing.MonitorTestHelper;

namespace CK.AppIdentity.Engine.Tests;

[TestFixture]
public class CentralProjectionTests
{
    const string _graph = """
        {
          "Domain": "Sample/Auth3",
          "GlobalDomainPrefix": "Sample",
          "AppContexts": {
            "Auth3": {
              "RootPath": "Auth3",
              "App": {
                "AppIdentity": {
                  "Defaults": { "Transport": { "ListeningAddress": { "tcp": "127.0.0.1:37300" } } },
                  "Local": { "AuthCenter": {} }
                }
              }
            },
            "Front": { "RootPath": "Front", "App": { "AppIdentity": { "Local": { "HttpEndpoint": { "Urls": "http://localhost:5300" } } } } },
            "Worker": {
              "RootPath": "Worker",
              "App": {
                "AppIdentity": { "Remotes": { "Outside": { "Address": "tcp:10.0.0.1:1234" } } }
              }
            },
            "Elsewhere": { "Apps": { "Elsewhere.$Other": { "AppIdentity": { "FullName": "Sample/Auth3/Elsewhere/$Other/#Prod" } } } }
          },
          "Links": [
            { "From": "$Front", "To": "$Auth3", "Link": { "AuthCenterRemote": true, "Address": "tcp:127.0.0.1:37300", "KeyManagement": { "AutoTrustKey": "Once" } } },
            { "From": "$Auth3", "To": "$Front", "Link": { "AuthCenterRemote": true, "KeyManagement": { "AutoTrustKey": "Once" } } },
            { "From": "$Worker", "To": "$Auth3", "Link": { "Address": "tcp:127.0.0.1:37300", "Retry": 3 } },
            { "From": "$Auth3", "To": "$Worker" }
          ]
        }
        """;

    static (CentralConfiguration Central, NormalizedPath Root) Create( string json )
    {
        NormalizedPath root = Path.Combine( Path.GetTempPath(), "CK.AppIdentity.Engine.Tests", Guid.NewGuid().ToString( "N" ) );
        var central = CentralConfiguration.Parse( TestHelper.Monitor, root.AppendPart( "ckonf.json" ), json ).ShouldNotBeNull();
        foreach( var c in central.AppContexts ) Directory.CreateDirectory( c.BuilderFolder );
        return (central, root);
    }

    static ImmutableConfigurationSection Project( CentralConfiguration central, string appContext )
    {
        var c = central.FindAppContext( appContext ).ShouldNotBeNull();
        central.WriteProjection( TestHelper.Monitor, c, [new AppIdentityAppBuilderContributor()] ).ShouldBeTrue();
        // The root keys and the address of a link are declared by the [assembly: CentralConfigurationKey] of the engine.
        central.PerDeploymentKeys.Select( k => k.Key ).ShouldContain( "Links:[*]:Link:Address" );
        return ImmutableConfigurationSection.CreateFromJson( "ckonf", File.ReadAllText( c.BuilderFolder.AppendPart( "ckonf.json" ) ) );
    }

    static void ShouldFail( CentralConfiguration central, string expected )
    {
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            central.WriteProjection( TestHelper.Monitor, central.AppContexts[0], [new AppIdentityAppBuilderContributor()] ).ShouldBeFalse();
            texts.ShouldContain( t => t.Contains( expected ), $"Expected: {expected}" );
        }
    }

    [Test]
    public void the_FullName_is_derived_and_the_links_are_the_remote_entries()
    {
        var (central, root) = Create( _graph );

        var front = Project( central, "Front" );
        front.GetRequiredSection( "App" ).GetChildren().Select( c => c.Key ).ShouldBe( ["AppIdentity", "AppProject", "HostProject"] );
        front.GetRequiredSection( "App:AppIdentity" ).GetChildren().Select( c => c.Key ).ShouldBe( ["FullName", "Local", "Remotes"] );
        front["App:AppIdentity:FullName"].ShouldBe( "Sample/Auth3/$Front/#Dev" );
        front["App:AppProject"].ShouldBe( "../Auth3.Front.App" );
        // The key of a remote is its party name.
        front.GetRequiredSection( "App:AppIdentity:Remotes" ).GetChildren().Select( c => c.Key ).ShouldBe( ["Auth3"] );
        front["App:AppIdentity:Remotes:Auth3:PartyName"].ShouldBeNull();
        front["App:AppIdentity:Remotes:Auth3:AuthCenterRemote"].ShouldBe( "True" );
        front["App:AppIdentity:Remotes:Auth3:Address"].ShouldBe( "tcp:127.0.0.1:37300" );
        front["App:AppIdentity:Remotes:Auth3:KeyManagement:AutoTrustKey"].ShouldBe( "Once" );

        // The links in their order; a link without content is a remote without configuration.
        var auth3 = Project( central, "Auth3" );
        auth3.GetRequiredSection( "App:AppIdentity:Remotes" ).GetChildren().Select( c => c.Key ).ShouldBe( ["Front", "Worker"] );
        auth3["App:AppIdentity:Remotes:Front:Address"].ShouldBeNull( "Auth3 doesn't initiate: no address." );
        auth3.GetRequiredSection( "App:AppIdentity:Remotes:Worker" ).GetChildren().ShouldBeEmpty();
        File.ReadAllText( root.Combine( "Auth3/Auth3.Builder/ckonf.json" ) ).ShouldContain( "\"Worker\": {}" );

        // The explicit remotes stay, the links follow; the JSON kinds are kept.
        var worker = Project( central, "Worker" );
        worker.GetRequiredSection( "App:AppIdentity:Remotes" ).GetChildren().Select( c => c.Key ).ShouldBe( ["Outside", "Auth3"] );
        File.ReadAllText( root.Combine( "Worker/Worker.Builder/ckonf.json" ) ).ShouldContain( "\"Retry\": 3" );

        // An explicit FullName is kept (it must be the party of the App in its domain).
        var elsewhere = Project( central, "Elsewhere" );
        elsewhere["Apps:Elsewhere.$Other:AppIdentity:FullName"].ShouldBe( "Sample/Auth3/Elsewhere/$Other/#Prod" );
        elsewhere["Apps:Elsewhere.$Other:AppProject"].ShouldBe( "../Auth3.Elsewhere.Other.App" );
    }

    [Test]
    public void an_App_of_a_sub_domain_derives_its_FullName_from_its_segments()
    {
        var (central, _) = Create( """{ "Domain": "Sample", "AppContexts": { "Shops": { "Apps": { "Customers.$Acme": {} } } } }""" );
        Project( central, "Shops" )["Apps:Customers.$Acme:AppIdentity:FullName"].ShouldBe( "Sample/Customers/$Acme/#Dev" );
    }

    [Test]
    public void the_Environment_applies_to_the_derived_FullName()
    {
        var (central, _) = Create( """
            { "Domain": "Sample", "GlobalDomainPrefix": "Sample", "Environment": "#Staging", "AppContexts": { "Front": { "RootPath": "Front", "App": {} } } }
            """ );
        Project( central, "Front" )["App:AppIdentity:FullName"].ShouldBe( "Sample/$Front/#Staging" );
    }

    [TestCase( """{ "From": "$Front", "To": "$Nobody" }""", "is not a party of the central configuration" )]
    [TestCase( """{ "From": "Front", "To": "$Auth3" }""", "a party name (\"$Name\") is expected" )]
    [TestCase( """{ "From": "$Front", "To": "$Front" }""", "to itself" )]
    [TestCase( """{ "From": "$Front", "To": "$Auth3", "Link": { "PartyName": "$X" } }""", "can't have a \"PartyName\"" )]
    [TestCase( """{ "From": "$Front", "To": "$Auth3", "Link": true }""", "must be an object" )]
    [TestCase( """{ "From": "$Front", "To": "$Auth3", "Other": 1 }""", "Unknown key \"Links:0:Other\"" )]
    [TestCase( """{ "From": "$Front", "To": "$Auth3" }, { "From": "$front", "To": "$auth3" }""", "is defined twice" )]
    public void invalid_links_are_errors( string links, string expected )
    {
        var (central, _) = Create( $$"""
            {
              "Domain": "Sample",
              "GlobalDomainPrefix": "Sample",
              "AppContexts": { "Front": { "App": {} }, "Auth3": { "App": {} } },
              "Links": [ {{links}} ]
            }
            """ );
        ShouldFail( central, expected );
    }

    [Test]
    public void a_remote_both_linked_and_explicit_is_an_error()
    {
        var (central, _) = Create( """
            {
              "AppContexts": {
                "Front": { "App": { "AppIdentity": { "Remotes": { "Auth3": {} } } } },
                "Auth3": { "App": {} }
              },
              "Links": [ { "From": "$Front", "To": "$Auth3" } ]
            }
            """ );
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            central.WriteProjection( TestHelper.Monitor, central.AppContexts[0], [new AppIdentityAppBuilderContributor()] ).ShouldBeFalse();
            texts.ShouldContain( t => t.Contains( "is linked" ) && t.Contains( "it must be one or the other" ) );
        }
    }

    [Test]
    public void an_AppIdentity_that_is_true_is_enabled_with_its_defaults()
    {
        // The way the configurator adds it (its palette): the projection makes it an object at its place.
        var (central, _) = Create( """
            {
              "Domain": "Sample",
              "AppContexts": {
                "Front": { "App": { "Globalization": true, "AppIdentity": true } },
                "Auth3": { "App": { "AppIdentity": { "Remotes": true } } }
              },
              "Links": [ { "From": "$Auth3", "To": "$Front" } ]
            }
            """ );
        var front = Project( central, "Front" );
        front["App:AppIdentity:FullName"].ShouldBe( "Sample/$Front/#Dev" );
        File.ReadAllText( central.FindAppContext( "Front" )!.BuilderFolder.AppendPart( "ckonf.json" ) ).ReplaceLineEndings( "\n" ).ShouldContain( "\"Globalization\": true,\n    \"AppIdentity\": {" );
        var auth3 = Project( central, "Auth3" );
        auth3.GetRequiredSection( "App:AppIdentity:Remotes" ).GetChildren().Select( c => c.Key ).ShouldBe( ["Front"] );
    }

    [TestCase( "false" )]
    [TestCase( "1" )]
    [TestCase( "[]" )]
    public void the_AppIdentity_of_an_App_must_be_an_object_or_true( string value )
    {
        var (central, _) = Create( $$"""{ "Domain": "Sample", "AppContexts": { "Front": { "App": { "AppIdentity": {{value}} } } } }""" );
        ShouldFail( central, "\"AppIdentity\" of " );
    }

    [TestCase( """ "Domain": "Not-a-domain-$", """, "Invalid \"Domain\"" )]
    [TestCase( """ "Environment": "Prod", """, "Invalid \"Environment\"" )]
    public void invalid_identity_keys_are_errors( string keys, string expected )
    {
        var json = $$"""{ {{keys}} "AppContexts": { "Front": { "App": {} } } }""";
        NormalizedPath root = Path.Combine( Path.GetTempPath(), "CK.AppIdentity.Engine.Tests", Guid.NewGuid().ToString( "N" ) );
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            // An invalid domain is the central configuration's error; the environment is the contributor's.
            var central = CentralConfiguration.Parse( TestHelper.Monitor, root.AppendPart( "ckonf.json" ), json );
            if( central != null )
            {
                Directory.CreateDirectory( central.AppContexts[0].BuilderFolder );
                central.WriteProjection( TestHelper.Monitor, central.AppContexts[0], [new AppIdentityAppBuilderContributor()] ).ShouldBeFalse();
            }
            texts.ShouldContain( t => t.Contains( expected ), $"Expected: {expected}" );
        }
    }

    [TestCase( """{ "Domain": "Sample", "AppContexts": { "Front": { "App": { "AppIdentity": { "FullName": "Sample/$Back" } } } } }""",
               "must be its party '$Front' in its domain 'Sample'" )]
    [TestCase( """{ "Domain": "Sample/Auth3", "AppContexts": { "Other": { "App": { "AppIdentity": { "FullName": "Sample/Elsewhere/$Other" } } } } }""",
               "must be its party '$Other' in its domain 'Sample/Auth3'" )]
    [TestCase( """{ "Domain": "Sample", "AppContexts": { "X": { "Apps": { "Customers.$Acme": { "AppIdentity": { "FullName": "Sample/$Acme" } } } } } }""",
               "must be its party '$Acme' in its domain 'Sample/Customers'" )]
    public void the_name_of_an_App_is_its_party_in_its_domain( string json, string expected )
    {
        var (central, _) = Create( json );
        ShouldFail( central, expected );
    }

    // An Opened tenant template owns its domain prefix (its run-time tenants are named by their creator). (A fleet App has
    // no tenant domains: the contributor checks it, see AppIdentityAppBuilderContributorTests.invalid_fleets_are_build_errors.)
    const string _openedTenants = """ "Tenants": { "{Name}": { "DomainName": "Sample/Customers/{Name}", "MaxInstanceCount": 3 } } """;

    [TestCase( $$"""
                 "Auth3": { "App": { "AppIdentity": { {{_openedTenants}} } } },
                 "Front": { "App": { "AppIdentity": { {{_openedTenants}} } } }
                 """, "have the same domain prefix 'Sample/Customers'" )]
    [TestCase( $$"""
                 "Auth3": { "App": { "AppIdentity": { {{_openedTenants}} } } },
                 "Front": { "App": { "AppIdentity": { "Tenants": { "Acme": { "FullName": "Sample/Customers/Acme/$Acme" } } } } }
                 """, "The domain 'Sample/Customers/Acme' of 'ckonf:AppContexts:Front:App:AppIdentity:Tenants:Acme' is under the domain prefix 'Sample/Customers'" )]
    [TestCase( $$"""
                 "Auth3": { "App": { "AppIdentity": { {{_openedTenants}} } } },
                 "Front": { "App": { "AppIdentity": { "Tenants": { "Acme": { "DomainName": "Sample/Customers/Acme" } } } } }
                 """, "The domain 'Sample/Customers/Acme' of 'ckonf:AppContexts:Front:App:AppIdentity:Tenants:Acme' is under the domain prefix 'Sample/Customers'" )]
    [TestCase( $$"""
                 "Auth3": { "App": { "AppIdentity": { {{_openedTenants}} } } },
                 "Other": { "Apps": { "Customers.X.$Other": {} } }
                 """, "The domain 'Sample/Customers/X'" )]
    public void invalid_tenant_templates_are_errors( string appContexts, string expected )
    {
        var (central, _) = Create( $$"""{ "Domain": "Sample", "GlobalDomainPrefix": "Sample", "AppContexts": { {{appContexts}} } }""" );
        ShouldFail( central, expected );
    }

    [Test]
    public void a_tenant_domain_is_in_the_domain_of_its_App_unless_it_writes_it()
    {
        // "Sample/Customers/Acme" is the domain of the tenant "Acme" of an App in "Sample/Customers".
        var (central, _) = Create( """
            {
              "Domain": "Sample",
              "GlobalDomainPrefix": "Sample",
              "AppContexts": {
                "Auth3": { "App": { "AppIdentity": { "Tenants": { "{Name}": { "DomainName": "Sample/Customers/{Name}", "MaxInstanceCount": 3 } } } } },
                "Shops": { "Apps": { "Customers.$Shops": { "AppIdentity": { "Tenants": { "Acme": {} } } } } }
              }
            }
            """ );
        ShouldFail( central, "The domain 'Sample/Customers/Acme' of 'ckonf:AppContexts:Shops:Apps:Customers.$Shops:AppIdentity:Tenants:Acme' is under the domain prefix 'Sample/Customers'" );
    }

    [Test]
    public void a_fleet_is_named_by_its_pattern_and_a_link_to_it_is_a_remote_template()
    {
        var (central, root) = Create( """
            {
              "Domain": "Sample",
              "GlobalDomainPrefix": "Sample",
              "AppContexts": {
                "Auth3": { "App": {} },
                "Worker": { "App": { "InstanceCount": 2, "MaxInstanceCount": 4 } },
                "Front": { "App": { "Instances": [ "Red", "Blue" ], "AppIdentity": { "FullName": "Sample/$Front-{Name}-{Index}/#Dev" } } }
              },
              "Links": [
                { "From": "$Worker-{Name}", "To": "$Auth3", "Link": { "Address": "tcp:127.0.0.1:37300" } },
                { "From": "$Auth3", "To": "$Worker-{Name}", "Link": { "Address": "tcp:127.0.0.1:{38000+Index}" } },
                { "From": "$Auth3", "To": "$Front-{Name}-{Index}" }
              ]
            }
            """ );
        var worker = Project( central, "Worker" );
        worker["App:AppIdentity:FullName"].ShouldBe( "Sample/$Worker-{Name}/#Dev" );
        // The size of a fleet is at the root of its App.
        worker["App:InstanceCount"].ShouldBe( "2" );
        worker.GetRequiredSection( "App:AppIdentity:Remotes" ).GetChildren().Select( c => c.Key ).ShouldBe( ["Auth3"] );

        // The key of a remote template is its party pattern.
        var auth3 = Project( central, "Auth3" );
        auth3.GetRequiredSection( "App:AppIdentity:Remotes" ).GetChildren().Select( c => c.Key ).ShouldBe( ["Worker-{Name}", "Front-{Name}-{Index}"] );
        auth3["App:AppIdentity:Remotes:Worker-{Name}:InstanceCount"].ShouldBe( "2" );
        // A link to an Opened fleet is an Opened remote template.
        auth3["App:AppIdentity:Remotes:Worker-{Name}:MaxInstanceCount"].ShouldBe( "4" );
        auth3["App:AppIdentity:Remotes:Front-{Name}-{Index}:MaxInstanceCount"].ShouldBeNull();
        auth3["App:AppIdentity:Remotes:Worker-{Name}:Address"].ShouldBe( "tcp:127.0.0.1:{38000+Index}" );
        auth3["App:AppIdentity:Remotes:Front-{Name}-{Index}:Instances:1"].ShouldBe( "Blue" );
        File.ReadAllText( root.Combine( "Auth3.Builder/ckonf.json" ) ).ShouldContain( "\"InstanceCount\": 2" );
    }
}
