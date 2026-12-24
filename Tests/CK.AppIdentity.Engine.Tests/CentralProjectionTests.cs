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
                  "Local": { "AuthCenter": {} },
                  "Remotes": {
                    "Front": { "AuthCenterRemote": true, "KeyManagement": { "AutoTrustKey": "Once" } },
                    "Worker": {},
                    "Other": {}
                  }
                }
              }
            },
            "Front": {
              "RootPath": "Front",
              "App": {
                "AppIdentity": {
                  "Local": { "HttpEndpoint": { "Urls": "http://localhost:5300" } },
                  "Remotes": { "Auth3": { "AuthCenterRemote": true, "Address": "tcp:127.0.0.1:37300", "KeyManagement": { "AutoTrustKey": "Once" } } }
                }
              }
            },
            "Worker": {
              "RootPath": "Worker",
              "App": {
                "AppIdentity": { "Remotes": { "Outside": { "Address": "tcp:10.0.0.1:1234" }, "Auth3": { "Address": "tcp:127.0.0.1:37300", "Retry": 3 } } }
              }
            },
            "Elsewhere": { "Apps": { "Elsewhere.$Other": { "AppIdentity": { "FullName": "Sample/Auth3/Elsewhere/$Other/#Prod", "Remotes": { "Auth3": {} } } } } }
          }
        }
        """;

    static (CentralConfiguration Central, NormalizedPath Root) Create( string json )
    {
        NormalizedPath root = Path.Combine( Path.GetTempPath(), "CK.AppIdentity.Engine.Tests", Guid.NewGuid().ToString( "N" ) );
        var central = CentralConfiguration.Parse( TestHelper.Monitor, root.AppendPart( "ckonf.jsonc" ), json ).ShouldNotBeNull();
        foreach( var c in central.AppContexts ) Directory.CreateDirectory( c.BuilderFolder );
        return (central, root);
    }

    static ImmutableConfigurationSection Project( CentralConfiguration central, string appContext )
    {
        var c = central.FindAppContext( appContext ).ShouldNotBeNull();
        central.WriteProjection( TestHelper.Monitor, c, [new AppIdentityAppBuilderContributor()] ).ShouldBeTrue();
        return ImmutableConfigurationSection.CreateFromJson( "ckonf", File.ReadAllText( c.BuilderFolder.AppendPart( "ckonf.jsonc" ) ) );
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
    public void the_FullName_is_derived_and_the_remotes_are_kept()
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

        // A remote without content is a remote without configuration.
        var auth3 = Project( central, "Auth3" );
        auth3.GetRequiredSection( "App:AppIdentity:Remotes" ).GetChildren().Select( c => c.Key ).ShouldBe( ["Front", "Worker", "Other"] );
        auth3["App:AppIdentity:Remotes:Front:Address"].ShouldBeNull( "Auth3 doesn't initiate: no address." );
        auth3.GetRequiredSection( "App:AppIdentity:Remotes:Worker" ).GetChildren().ShouldBeEmpty();
        File.ReadAllText( root.Combine( "Auth3/Auth3.Builder/ckonf.jsonc" ) ).ShouldContain( "\"Worker\": {}" );

        // The remotes in their order; the JSON kinds are kept.
        var worker = Project( central, "Worker" );
        worker.GetRequiredSection( "App:AppIdentity:Remotes" ).GetChildren().Select( c => c.Key ).ShouldBe( ["Outside", "Auth3"] );
        File.ReadAllText( root.Combine( "Worker/Worker.Builder/ckonf.jsonc" ) ).ShouldContain( "\"Retry\": 3" );

        // An explicit FullName is kept (it must be the party of the App in its domain).
        var elsewhere = Project( central, "Elsewhere" );
        elsewhere["Apps:Elsewhere.$Other:AppIdentity:FullName"].ShouldBe( "Sample/Auth3/Elsewhere/$Other/#Prod" );
        elsewhere["Apps:Elsewhere.$Other:AppProject"].ShouldBe( "../Auth3.Elsewhere.Other.App" );
        // A remote that is an App of another domain is in the domain of the App (a remote is in the domain of its level
        // unless it writes it).
        elsewhere["Apps:Elsewhere.$Other:AppIdentity:Remotes:Auth3:DomainName"].ShouldBe( "Sample/Auth3" );
        auth3["App:AppIdentity:Remotes:Front:DomainName"].ShouldBeNull( "The same domain." );
    }

    [Test]
    public void a_remote_is_an_App_of_the_solution_unless_it_writes_another_domain()
    {
        var (central, _) = Create( """
            {
              "Domain": "Sample",
              "AppContexts": {
                "Shops": { "Apps": { "Customers.$Acme": { "AppIdentity": { "Remotes": { "Front": {}, "Paris": { "DomainName": "Sample/Paris" } } } } } },
                "Worker": { "App": { "InstanceCount": 2, "AppIdentity": { "Remotes": { "Front": true } } } },
                "Front": {
                  "App": {
                    "AppIdentity": {
                      "Remotes": {
                        "Acme": {},
                        "Workers": { "PartyName": "$Worker-{Name}", "DomainName": "Sample" },
                        "Elsewhere": { "PartyName": "$Acme", "DomainName": "External" }
                      },
                      "Tenants": { "Paris": { "Remotes": { "Acme": {}, "Front": { "DomainName": "Partners" } } } }
                    }
                  }
                }
              }
            }
            """ );
        var front = Project( central, "Front" );
        front["App:AppIdentity:Remotes:Acme:DomainName"].ShouldBe( "Sample/Customers" );
        front["App:AppIdentity:Remotes:Workers:InstanceCount"].ShouldBe( "2", "Its domain is written: it is the App." );
        front["App:AppIdentity:Remotes:Elsewhere:InstanceCount"].ShouldBeNull();
        front["App:AppIdentity:Remotes:Elsewhere:DomainName"].ShouldBe( "External", "Another domain: another party." );
        // The remotes of a tenant domain (in "Sample/Paris"): the App $Front would be the App itself, "Partners" is another party.
        front["App:AppIdentity:Tenants:Paris:Remotes:Acme:DomainName"].ShouldBe( "Sample/Customers" );
        front["App:AppIdentity:Tenants:Paris:Remotes:Front:DomainName"].ShouldBe( "Partners" );
    }

    [TestCase( """ "Front": { "App": { "AppIdentity": { "Remotes": { "Front": {} } } } } """, "is the App itself" )]
    [TestCase( """ "Front": { "App": { "AppIdentity": { "Tenants": { "Paris": { "Remotes": { "Front": true } } } } } } """, "is the App itself" )]
    [TestCase( """ "Front": { "App": { "AppIdentity": { "Remotes": { "Worker-{Name}": { "InstanceCount": 3 } } } } } """, "its \"InstanceCount\" is the one of the App (its fleet), it can't be written" )]
    [TestCase( """ "Front": { "App": { "AppIdentity": { "Remotes": { "Auth3": { "MaxInstanceCount": 3 } } } } } """, "its \"MaxInstanceCount\" is the one of the App (its fleet), it can't be written" )]
    public void invalid_remotes_that_are_Apps_are_errors( string front, string expected )
    {
        var (central, _) = Create( $$"""
            {
              "Domain": "Sample",
              "AppContexts": { {{front}}, "Auth3": { "App": {} }, "Worker": { "App": { "InstanceCount": 2 } } }
            }
            """ );
        ShouldFail( central, expected );
    }

    // The App $Back doesn't have the party of the remote: a missing side, a remote that is off, another party of the same
    // name, the App for its tenant domain (and the reverse).
    [TestCase( """ "Remotes": { "Back": {} } """, "", "Remotes:Back", "\"Front\":" )]
    [TestCase( """ "Remotes": { "Back": true } """, """ "Front": false """, "Remotes:Back", "\"Front\":" )]
    [TestCase( """ "Remotes": { "Back": {} } """, """ "Front": { "DomainName": "External" } """, "Remotes:Back", "\"Front\":" )]
    [TestCase( """ "Tenants": { "Paris": { "Remotes": { "Back": {} } } } """, """ "Front": {}, "Paris": {} """, "Tenants:Paris:Remotes:Back", "\"Paris\" (\"DomainName\": \"Sample/Paris\"):" )]
    [TestCase( """ "Tenants": { "{Name}": { "DomainName": "Sample/Shops/{Name}", "Instances": [ "A", "B" ], "Remotes": { "Back": {} } } } """, "",
               "Tenants:{Name}:Remotes:Back", "\"{Name}\" (\"DomainName\": \"Sample/Shops/{Name}\"):" )]
    public void a_connection_between_two_Apps_is_declared_on_both_sides( string front, string backRemotes, string path, string missing )
    {
        var (central, _) = Create( $$"""
            {
              "Domain": "Sample",
              "AppContexts": {
                "Front": { "App": { "AppIdentity": { {{front}} } } },
                "Back": { "App": { "AppIdentity": { "Remotes": { {{backRemotes}} } } } }
              }
            }
            """ );
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            // Every Builder of the solution refuses it.
            foreach( var c in central.AppContexts )
            {
                central.WriteProjection( TestHelper.Monitor, c, [new AppIdentityAppBuilderContributor()] ).ShouldBeFalse();
            }
            texts.Count( t => t.StartsWith( $"The remote \"ckonf:AppContexts:Front:App:AppIdentity:{path}\" of " )
                              && t.Contains( $" that doesn't have the remote {missing} a connection between two Apps is declared on both sides." ) )
                 .ShouldBe( 2 );
        }
    }

    [Test]
    public void the_reverse_of_a_remote_of_a_tenant_domain_is_the_party_of_the_tenant()
    {
        var (central, _) = Create( """
            {
              "Domain": "Sample",
              "AppContexts": {
                "Front": {
                  "App": {
                    "AppIdentity": {
                      "Tenants": {
                        "Defaults": {},
                        "Paris": { "Remotes": { "Back": {} } },
                        "{Name}": { "DomainName": "Sample/Shops/{Name}", "Instances": [ "A", "B" ], "Remotes": { "Back": {} } }
                      }
                    }
                  }
                },
                "Back": {
                  "App": {
                    "AppIdentity": {
                      "Remotes": {
                        "P": { "PartyName": "Paris", "DomainName": "Sample/Paris" },
                        "{Name}": { "DomainName": "Sample/Shops/{Name}", "Instances": [ "A", "B" ] },
                        "Mailer": { "Address": "tcp:10.0.0.1:1234" }
                      }
                    }
                  }
                }
              }
            }
            """ );
        Project( central, "Front" );
        Project( central, "Back" );
    }

    [Test]
    public void a_remote_of_an_Opened_tenant_template_has_no_reverse()
    {
        // Its run-time tenants have free names: no remote can be them.
        var (central, _) = Create( """
            {
              "Domain": "Sample",
              "AppContexts": {
                "Front": {
                  "App": {
                    "AppIdentity": {
                      "Tenants": { "{Name}": { "DomainName": "Sample/Shops/{Name}", "MaxInstanceCount": 3, "Remotes": { "Back": {} } } }
                    }
                  }
                },
                "Back": { "App": { "AppIdentity": {} } }
              }
            }
            """ );
        Project( central, "Front" );
        Project( central, "Back" );
    }

    [Test]
    public void a_remote_that_is_an_App_cant_be_in_the_central_Defaults_of_the_Apps()
    {
        var (central, _) = Create( """
            {
              "Domain": "Sample",
              "Defaults": { "App": { "AppIdentity": { "Remotes": { "Defaults": { "Retry": 3 }, "Auth3": { "Address": "tcp:127.0.0.1:37300" }, "Mailer": { "DomainName": "External" } } } } },
              "AppContexts": { "Front": { "App": {} }, "Auth3": { "App": {} } }
            }
            """ );
        ShouldFail( central, "The remote \"ckonf:Defaults:App:AppIdentity:Remotes:Auth3\" in '" );
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            central.WriteProjection( TestHelper.Monitor, central.AppContexts[0], [new AppIdentityAppBuilderContributor()] ).ShouldBeFalse();
            texts.Where( t => t.Contains( "\"Defaults:App\" gives it to every App" ) ).ShouldHaveSingleItem( "Mailer is another party, \"Defaults\" is a level." );
        }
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

    [Test]
    public void an_AppIdentity_that_is_true_is_enabled_with_its_defaults()
    {
        // The way the configurator adds it (its palette): the projection makes it an object at its place.
        var (central, _) = Create( """
            {
              "Domain": "Sample",
              "AppContexts": {
                "Front": { "App": { "Globalization": true, "AppIdentity": true } },
                "Back": { "App": { "AppIdentity": { "Remotes": { "Auth3": true } } } },
                "Auth3": { "App": { "AppIdentity": { "Remotes": { "Back": true } } } }
              }
            }
            """ );
        var front = Project( central, "Front" );
        front["App:AppIdentity:FullName"].ShouldBe( "Sample/$Front/#Dev" );
        File.ReadAllText( central.FindAppContext( "Front" )!.BuilderFolder.AppendPart( "ckonf.jsonc" ) ).ReplaceLineEndings( "\n" ).ShouldContain( "\"Globalization\": true,\n    \"AppIdentity\": {" );
        var auth3 = Project( central, "Auth3" );
        auth3.GetRequiredSection( "App:AppIdentity:Remotes" ).GetChildren().Select( c => c.Key ).ShouldBe( ["Back"] );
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
            var central = CentralConfiguration.Parse( TestHelper.Monitor, root.AppendPart( "ckonf.jsonc" ), json );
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
    public void a_fleet_is_named_by_its_pattern_and_a_remote_of_it_is_a_remote_template()
    {
        var (central, root) = Create( """
            {
              "Domain": "Sample",
              "GlobalDomainPrefix": "Sample",
              "AppContexts": {
                "Auth3": {
                  "App": {
                    "AppIdentity": { "Remotes": { "Worker-{Name}": { "Address": "tcp:127.0.0.1:{38000+Index}" }, "Front-{Name}-{Index}": true } }
                  }
                },
                "Worker": { "App": { "InstanceCount": 2, "MaxInstanceCount": 4, "AppIdentity": { "Remotes": { "Auth3": { "Address": "tcp:127.0.0.1:37300" } } } } },
                "Front": { "App": { "Instances": [ "Red", "Blue" ], "AppIdentity": { "FullName": "Sample/$Front-{Name}-{Index}/#Dev", "Remotes": { "Auth3": {} } } } }
              }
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
        // A remote of an Opened fleet is an Opened remote template.
        auth3["App:AppIdentity:Remotes:Worker-{Name}:MaxInstanceCount"].ShouldBe( "4" );
        auth3["App:AppIdentity:Remotes:Front-{Name}-{Index}:MaxInstanceCount"].ShouldBeNull();
        auth3["App:AppIdentity:Remotes:Worker-{Name}:Address"].ShouldBe( "tcp:127.0.0.1:{38000+Index}" );
        auth3["App:AppIdentity:Remotes:Front-{Name}-{Index}:Instances:1"].ShouldBe( "Blue" );
        File.ReadAllText( root.Combine( "Auth3.Builder/ckonf.jsonc" ) ).ShouldContain( "\"InstanceCount\": 2" );
    }
}
