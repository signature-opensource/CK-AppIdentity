using CK.Core;
using CK.Testing;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Shouldly;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using static CK.Testing.MonitorTestHelper;

namespace CK.AppIdentity.Tests;

// The tenant templates (UC step 4.3): an Opened one holds run-time tenant domains, named by their creator, whose index is
// kept in their record ("-Local/Instance.json").
[TestFixture]
public class TenantTemplateTests
{
    static readonly TimeSpan _timeout = TimeSpan.FromSeconds( 10 );

    // Counts the calls to ForgetLocalPartyAsync: a removed tenant is forgotten by the drivers.
    [PartyFeature( "Forgetful", OptOut = true )]
    public sealed class ForgetfulFeatureDriver : FeatureBuilderInitializationTests.NoopFeatureDriver
    {
        public ForgetfulFeatureDriver( ApplicationIdentityService s ) : base( s ) { }

        public static readonly List<NormalizedPath> Forgotten = new();

        protected internal override Task ForgetLocalPartyAsync( IActivityMonitor monitor, NormalizedPath fullName, IFileStore localStore )
        {
            lock( Forgotten ) Forgotten.Add( fullName );
            // A private key: it must be deleted by its driver, never trashed.
            File.Delete( localStore.FolderPath.AppendPart( "Secret.key" ) );
            return Task.CompletedTask;
        }
    }

    static AppIdentityConfiguration? Configure( string domain, Action<MutableConfigurationSection>? configure = null, int maxInstanceCount = 3 )
    {
        return AppIdentityConfiguration.Create( TestHelper.Monitor, c =>
        {
            c["FullName"] = $"{domain}/$Holder";
            c["Tenants:{Name}:DomainName"] = $"{domain}/Customers/{{Name}}";
            c["Tenants:{Name}:Instances:0"] = "Configured";
            c["Tenants:{Name}:MaxInstanceCount"] = maxInstanceCount.ToString( System.Globalization.CultureInfo.InvariantCulture );
            configure?.Invoke( c );
        } );
    }

    static async Task<ApplicationIdentityService> StartAsync( string domain, Action<MutableConfigurationSection>? configure = null, int maxInstanceCount = 3 )
    {
        var c = Configure( domain, configure, maxInstanceCount ).ShouldNotBeNull();
        var services = new ServiceCollection();
        services.AddApplicationIdentityForTests( c, [typeof( ForgetfulFeatureDriver )] );
        var s = services.BuildServiceProvider().GetRequiredService<ApplicationIdentityService>();
        await s.StartAndInitializeAsync().WaitAsync( _timeout );
        return s;
    }

    // The domain folders of a test are cleared: the store is shared by the runs.
    static void Clear( string domain )
    {
        var f = AppIdentityConfiguration.DefaultStoreRootPath.Combine( $"#Dev/{domain}" );
        if( Directory.Exists( f ) ) Directory.Delete( f, recursive: true );
    }

    static NormalizedPath LocalFolder( IApplicationIdentityService s, NormalizedPath fullName )
    {
        return s.TenantDomains.Single( t => t.FullName == fullName ).LocalFileStore.FolderPath;
    }

    [Test]
    public void an_Opened_tenant_template_is_kept_and_its_configured_instances_are_expanded()
    {
        var c = TestConfiguration.Resolve( Configure( "TTRead" ).ShouldNotBeNull() ).ShouldNotBeNull();
        var t = c.TenantTemplates.ShouldHaveSingleItem();
        t.DomainPrefix.ShouldBe( "TTRead/Customers" );
        t.Instances.IsOpened.ShouldBeTrue();
        t.Instances.TemplateName.ShouldBe( "Tenant" );
        t.GetFullName( "Acme" ).Path.ShouldBe( "TTRead/Customers/Acme/$Acme/#Dev" );
        var configured = c.Tenants.ShouldHaveSingleItem();
        configured.Names.FullName.Path.ShouldBe( "TTRead/Customers/Configured/$Configured/#Dev" );
        configured.Template.ShouldBeSameAs( t );
        t.Instances.IsDynamicIndex( configured.Instance.ShouldNotBeNull().Index ).ShouldBeFalse();
    }

    [Test]
    public void the_tenant_qualifier_resolves_in_an_inner_template()
    {
        var c = TestConfiguration.Resolve( Configure( "TTQualifier", c =>
        {
            c["Tenants:{Name}:Remotes:Worker-{Name}:InstanceCount"] = "1";
            c["Tenants:{Name}:Remotes:Worker-{Name}:Address"] = "tcp:127.0.0.1:{5400+Tenant.Index}";
        } ).ShouldNotBeNull() ).ShouldNotBeNull();
        var configured = c.Tenants.ShouldHaveSingleItem();
        configured.Remotes.ShouldHaveSingleItem().Configuration.Address.ShouldBe( "tcp:127.0.0.1:5401" );
        var acme = c.TenantTemplates[0].CreateInstance( TestHelper.Monitor, c.TenantTemplates[0].Instances.CreateDynamic( 3, "Acme" ) ).ShouldNotBeNull();
        acme.Remotes.ShouldHaveSingleItem().Configuration.Address.ShouldBe( "tcp:127.0.0.1:5403" );
    }

    [TestCase( "FullName", "have a domain that ends with \"/{Name}\" (not a \"FullName\")" )]
    [TestCase( "PartyName", "must be keyed \"{Name}\" and have a domain that ends with \"/{Name}\"" )]
    [TestCase( "Nested", "Unknown key 'AppIdentity:Tenants:{Name}:Tenants'" )]
    [TestCase( "IndexInName", "uses the index of the tenant" )]
    public void the_shape_of_a_tenant_template_is_checked( string error, string expected )
    {
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            TestConfiguration.Resolve( c =>
            {
                c["FullName"] = "TTShape/$Holder";
                switch( error )
                {
                    case "FullName":
                        c["Tenants:{Name}:MaxInstanceCount"] = "3";
                        c["Tenants:{Name}:FullName"] = "TTShape/Customers/{Name}/${Name}";
                        break;
                    case "PartyName":
                        // The party of a tenant is its key: "T-{Name}" is not "{Name}".
                        c["Tenants:T-{Name}:MaxInstanceCount"] = "3";
                        c["Tenants:T-{Name}:DomainName"] = "TTShape/Customers/T-{Name}";
                        break;
                    default:
                        c["Tenants:{Name}:MaxInstanceCount"] = "3";
                        c["Tenants:{Name}:DomainName"] = "TTShape/Customers/{Name}";
                        if( error == "Nested" )
                        {
                            // A tenant has no "Tenants": a tenant template inside a tenant template can't be written.
                            c["Tenants:{Name}:Tenants:{Name}:DomainName"] = "TTShape/Customers/{Tenant.Name}/{Name}";
                            c["Tenants:{Name}:Tenants:{Name}:InstanceCount"] = "1";
                        }
                        else
                        {
                            c["Tenants:{Name}:Remotes:Worker-{Tenant.Index}:Address"] = "http://w";
                        }
                        break;
                }
            } ).ShouldBeNull();
            texts.ShouldContain( t => t.Contains( expected ), $"Expected: {expected}" );
        }
    }

    [Test]
    public async Task a_runtime_tenant_is_created_kept_moved_and_removed_Async()
    {
        Clear( "TTLife" );
        NormalizedPath acmeName;
        NormalizedPath acmeLocal;
        var s = await StartAsync( "TTLife" );
        await using( s )
        {
            var template = s.TenantTemplates.ShouldHaveSingleItem();
            var acme = (await s.AddTenantInstanceAsync( TestHelper.Monitor, template, "Acme" )).ShouldNotBeNull();
            acme.IsDynamicInstance.ShouldBeTrue();
            acme.Instance.ShouldNotBeNull().Index.ShouldBe( 2, "The first free run-time index (1 is configured)." );
            acme.IsDynamic.ShouldBeTrue();
            acmeName = acme.FullName;
            acmeLocal = acme.LocalFileStore.FolderPath;
            File.ReadAllText( acmeLocal.AppendPart( "Instance.json" ) ).ShouldContain( "\"Index\": 2" );
            // A private key of a driver.
            File.WriteAllText( acmeLocal.AppendPart( "Secret.key" ), "secret" );

            // The names are unique: a configured name, an existing tenant, an invalid name.
            (await s.AddTenantInstanceAsync( TestHelper.Monitor, template, "Configured" )).ShouldBeNull();
            (await s.AddTenantInstanceAsync( TestHelper.Monitor, template, "acme" )).ShouldBeNull();
            (await s.AddTenantInstanceAsync( TestHelper.Monitor, template, "3rd" )).ShouldBeNull();
            // The bound: 3 instances at most (1 configured, 2 run-time).
            (await s.AddTenantInstanceAsync( TestHelper.Monitor, template, "Beta" )).ShouldNotBeNull().Instance!.Index.ShouldBe( 3 );
            (await s.AddTenantInstanceAsync( TestHelper.Monitor, template, "Gamma" )).ShouldBeNull();
            (await s.RemoveTenantInstanceAsync( TestHelper.Monitor, template.GetFullName( "Beta" ) )).ShouldBeTrue();
        }
        // Restarted: the run-time tenant is created again from its record.
        s = await StartAsync( "TTLife" );
        await using( s )
        {
            var acme = s.TenantDomains.Single( t => t.FullName == acmeName );
            acme.Instance!.Index.ShouldBe( 2 );
            s.TenantDomains.Count.ShouldBe( 2, "The configured one and Acme: Beta has been removed." );

            // Moved: its index changes, not its identity.
            (await s.SetTenantIndexAsync( TestHelper.Monitor, acmeName, 3 )).ShouldBeTrue();
            var moved = s.TenantDomains.Single( t => t.FullName == acmeName );
            moved.ShouldNotBeSameAs( acme, "A moved tenant is created again." );
            moved.Instance!.Index.ShouldBe( 3 );
            File.ReadAllText( acmeLocal.AppendPart( "Instance.json" ) ).ShouldContain( "\"Index\": 3" );
            (await s.SetTenantIndexAsync( TestHelper.Monitor, acmeName, 1 )).ShouldBeFalse( "1 is a configured index." );
            (await s.SetTenantIndexAsync( TestHelper.Monitor, s.TenantTemplates[0].GetFullName( "Configured" ), 2 )).ShouldBeFalse( "A configured tenant is not moved." );

            // Removed: forgotten by the drivers (its key is deleted), its private store trashed.
            ForgetfulFeatureDriver.Forgotten.Clear();
            (await s.RemoveTenantInstanceAsync( TestHelper.Monitor, acmeName )).ShouldBeTrue();
            ForgetfulFeatureDriver.Forgotten.ShouldBe( [acmeName] );
            s.TenantDomains.ShouldNotContain( t => t.FullName == acmeName );
            File.Exists( acmeLocal.AppendPart( "Instance.json" ) ).ShouldBeFalse();
            File.Exists( acmeLocal.AppendPart( "Secret.key" ) ).ShouldBeFalse();
            Directory.GetFiles( acmeLocal.AppendPart( "$TrashBin" ) ).ShouldNotBeEmpty( "The record is in the trash bin." );
            Directory.GetFiles( acmeLocal.AppendPart( "$TrashBin" ) ).ShouldAllBe( f => !File.ReadAllText( f ).Contains( "secret" ) );
        }
        // Restarted: nothing comes back.
        s = await StartAsync( "TTLife" );
        await using( s )
        {
            s.TenantDomains.ShouldHaveSingleItem().Instance!.Name.ShouldBe( "Configured" );
            s.UnloadedTenants.ShouldBeEmpty();
        }
    }

    [Test]
    public async Task a_runtime_tenant_that_the_configuration_contradicts_is_kept_unloaded_Async()
    {
        Clear( "TTUnloaded" );
        NormalizedPath acmeName;
        var s = await StartAsync( "TTUnloaded", maxInstanceCount: 4 );
        await using( s )
        {
            var template = s.TenantTemplates[0];
            (await s.AddTenantInstanceAsync( TestHelper.Monitor, template, "Acme" )).ShouldNotBeNull().Instance!.Index.ShouldBe( 2 );
            var beta = (await s.AddTenantInstanceAsync( TestHelper.Monitor, template, "Beta" )).ShouldNotBeNull();
            beta.Instance!.Index.ShouldBe( 3 );
            acmeName = template.GetFullName( "Acme" );
        }
        // The bound is lowered: Beta (3) is above it.
        s = await StartAsync( "TTUnloaded", maxInstanceCount: 2 );
        await using( s )
        {
            var u = s.UnloadedTenants.ShouldHaveSingleItem();
            u.Name.ShouldBe( "Beta" );
            u.Reason.ShouldBe( UnloadedTenantReason.IndexAboveBound );
            u.Index.ShouldBe( 3 );
        }
        // A configured instance is added: it takes the index 2 of Acme.
        s = await StartAsync( "TTUnloaded", c => c["Tenants:{Name}:Instances:1"] = "Second", maxInstanceCount: 4 );
        await using( s )
        {
            s.UnloadedTenants.Single( u => u.Name == "Acme" ).Reason.ShouldBe( UnloadedTenantReason.IndexTaken );
            s.TenantDomains.Single( t => t.Instance?.Name == "Beta" ).Instance!.Index.ShouldBe( 3 );
            // The operator moves Acme to a free index: it is loaded, with its keys.
            (await s.SetTenantIndexAsync( TestHelper.Monitor, acmeName, 4 )).ShouldBeTrue();
            s.UnloadedTenants.ShouldBeEmpty();
            s.TenantDomains.Single( t => t.FullName == acmeName ).Instance!.Index.ShouldBe( 4 );
        }
    }

    [Test]
    public async Task concurrent_creations_take_distinct_indices_Async()
    {
        Clear( "TTConcurrent" );
        var s = await StartAsync( "TTConcurrent", maxInstanceCount: 6 );
        await using( s )
        {
            var template = s.TenantTemplates[0];
            var created = await Task.WhenAll( new[] { "A", "B", "C", "D", "E" }.Select( n => s.AddTenantInstanceAsync( TestHelper.Monitor, template, n ) ) );
            created.ShouldAllBe( t => t != null );
            created.Select( t => t!.Instance!.Index ).OrderBy( i => i ).ShouldBe( [2, 3, 4, 5, 6] );
        }
    }

    [Test]
    public async Task the_pinned_remote_instances_of_a_runtime_tenant_are_found_after_a_restart_and_trashed_by_its_removal_Async()
    {
        Clear( "TTPinned" );
        static void WithOpenedRemoteTemplate( MutableConfigurationSection c )
        {
            c["Tenants:{Name}:Remotes:Worker-{Name}:InstanceCount"] = "0";
            c["Tenants:{Name}:Remotes:Worker-{Name}:MaxInstanceCount"] = "2";
        }
        NormalizedPath workerFolder;
        NormalizedPath acmeName;
        var s = await StartAsync( "TTPinned", WithOpenedRemoteTemplate );
        await using( s )
        {
            var acme = (await s.AddTenantInstanceAsync( TestHelper.Monitor, s.TenantTemplates[0], "Acme" )).ShouldNotBeNull();
            acmeName = acme.FullName;
            // The approval of "$Worker-1" pinned its identity in its folder of the store.
            workerFolder = AppIdentityConfiguration.DefaultStoreRootPath.Combine( "#Dev/TTPinned/Customers/Acme/$Worker-1" );
            Directory.CreateDirectory( workerFolder );
            File.WriteAllBytes( workerFolder.AppendPart( "Identity.0.trust" ), [1] );
        }
        s = await StartAsync( "TTPinned", WithOpenedRemoteTemplate );
        await using( s )
        {
            var acme = s.TenantDomains.Single( t => t.FullName == acmeName );
            acme.Remotes.ShouldHaveSingleItem().PartyName.ShouldBe( "$Worker-1" );
            (await s.RemoveTenantInstanceAsync( TestHelper.Monitor, acmeName )).ShouldBeTrue();
            File.Exists( workerFolder.AppendPart( "Identity.0.trust" ) ).ShouldBeFalse( "A new Acme must not bring it back." );
        }
    }

    [Test]
    public async Task a_tenant_of_a_template_uses_the_type_set_of_its_template_whatever_its_name_Async()
    {
        Clear( "TTSets" );
        var c = Configure( "TTSets", c => c["FullName"] = "TTSets/$Worker-1" ).ShouldNotBeNull();
        var services = new ServiceCollection();
        services.AddApplicationIdentityForTests( c, [typeof( ForgetfulFeatureDriver )] );
        // The sets: the root is an instance of a fleet ("$Worker-{Name}": the feature is a member), the tenants are not ("${Name}").
        services.AddSingleton( AppIdentityTestHelper.CreateComponentDirectory( [typeof( ForgetfulFeatureDriver )],
                                                                                new Dictionary<string, IEnumerable<Type>>
                                                                                {
                                                                                    ["$Worker-{Name}"] = [typeof( ForgetfulFeatureDriver )],
                                                                                    ["${Name}"] = []
                                                                                } ) );
        var sp = services.BuildServiceProvider();
        var s = sp.GetRequiredService<ApplicationIdentityService>();
        await s.StartAndInitializeAsync().WaitAsync( _timeout );
        await using( s )
        {
            var forgetful = sp.GetRequiredService<ForgetfulFeatureDriver>();
            forgetful.IsMember( s ).ShouldBeTrue( "The root is an instance of the fleet." );
            // A tenant named like an instance of the fleet: its set is its template's, not the fleet's.
            var tenant = (await s.AddTenantInstanceAsync( TestHelper.Monitor, s.TenantTemplates[0], "Worker-9" )).ShouldNotBeNull();
            forgetful.IsMember( tenant ).ShouldBeFalse( "A tenant of the template uses the set of its template." );
            s.TenantDomains.Single( t => t.Instance?.Name == "Configured" ).ShouldSatisfyAllConditions(
                t => forgetful.IsMember( t ).ShouldBeFalse( "A configured instance of the template too." ) );
        }
    }
}
