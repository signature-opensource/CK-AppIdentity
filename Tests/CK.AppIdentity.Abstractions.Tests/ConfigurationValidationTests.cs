using CK.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting.Internal;
using NUnit.Framework;
using Shouldly;
using System;
using System.Collections.Generic;
using System.Linq;
using static CK.Testing.MonitorTestHelper;

namespace CK.AppIdentity.Abstractions.Tests;

[TestFixture]
public class ConfigurationValidationTests
{
    [TestCase( "External/$Stripe" )]
    [TestCase( "external/$Stripe" )]
    [TestCase( "Undefined/$Stripe" )]
    public void External_and_Undefined_domains_are_external_parties( string remoteFullName )
    {
        var config = TestConfiguration.Resolve( c =>
        {
            c["FullName"] = "Acme/$App";
            c["Remotes:Stripe:FullName"] = remoteFullName;
        } );
        Throw.DebugAssert( config != null );
        var remote = config.Remotes.Single();
        remote.Names.DomainName.ShouldBe( "External" );
        remote.Names.DomainName.ShouldBe( AppIdentityConfiguration.ExternalDomainName );
    }

    [TestCase( "ExternalPartners" )]
    [TestCase( "Externals/Eu" )]
    [TestCase( "UndefinedCorp" )]
    public void domains_that_only_start_with_External_or_Undefined_are_regular_domains( string domainName )
    {
        var config = TestConfiguration.Resolve( c =>
        {
            c["FullName"] = "Acme/$App";
            c["Remotes:Remote:DomainName"] = domainName;
        } );
        Throw.DebugAssert( config != null );
        var remote = config.Remotes.Single();
        remote.Names.DomainName.ShouldBe( domainName );
        remote.Names.DomainName.ShouldNotBe( AppIdentityConfiguration.ExternalDomainName );
    }

    [TestCase( "External/Sub/$P" )]
    [TestCase( "Undefined/Sub/$P" )]
    public void External_sub_domains_are_errors( string remoteFullName )
    {
        TestConfiguration.Resolve( c =>
        {
            c["FullName"] = "Acme/$App";
            c["Remotes:P:FullName"] = remoteFullName;
        } ).ShouldBeNull();
    }

    [Test]
    public void the_root_domain_cannot_be_external()
    {
        TestConfiguration.Resolve( c => c["FullName"] = "Undefined/$App" ).ShouldBeNull();
        TestConfiguration.Resolve( c =>
        {
            c["DomainName"] = "External";
            c["PartyName"] = "App";
        } ).ShouldBeNull();
    }

    [TestCase( "Acme.Service" )]
    [TestCase( "" )]
    public void invalid_default_party_names_are_errors( string applicationName )
    {
        var hostEnv = new HostingEnvironment() { ApplicationName = applicationName, EnvironmentName = "Production" };
        using( TestHelper.Monitor.CollectEntries( out var entries ) )
        {
            TestConfiguration.Resolve( TestConfiguration.Create( c => { } ), HostDefaults.FromHost( hostEnv ) ).ShouldBeNull();
            entries.ShouldContain( e => e.Text.Contains( "PartyName" ) );
        }
        // Configuring the PartyName fixes it.
        var config = TestConfiguration.Resolve( TestConfiguration.Create( c => c["PartyName"] = "AcmeService" ), HostDefaults.FromHost( hostEnv ) );
        Throw.DebugAssert( config != null );
        config.Names.FullName.Path.ShouldBe( "Default/$AcmeService/#Production" );
    }

    [Test]
    public void invalid_default_environment_names_are_errors()
    {
        var hostEnv = new HostingEnvironment() { ApplicationName = "App", EnvironmentName = "Staging.EU" };
        TestConfiguration.Resolve( new AppIdentityConfiguration(), HostDefaults.FromHost( hostEnv ) ).ShouldBeNull();
    }

    [TestCase( "development" )]
    [TestCase( "Development" )]
    public void Development_host_environment_is_Dev( string hostEnvironmentName )
    {
        var hostEnv = new HostingEnvironment() { ApplicationName = "App", EnvironmentName = hostEnvironmentName };
        var config = TestConfiguration.Resolve( new AppIdentityConfiguration(), HostDefaults.FromHost( hostEnv ) );
        Throw.DebugAssert( config != null );
        config.Names.EnvironmentName.ShouldBe( "#Dev" );
        config.StrictConfigurationMode.ShouldBeFalse();
    }

    [Test]
    public void configured_Development_environment_is_Dev()
    {
        var config = TestConfiguration.Resolve( c =>
        {
            c["DomainName"] = "Acme";
            c["PartyName"] = "App";
            c["EnvironmentName"] = "#development";
            c["Remotes:Other:FullName"] = "Acme/$Other/#Development";
        } );
        Throw.DebugAssert( config != null );
        config.Names.EnvironmentName.ShouldBe( "#Dev" );
        config.Remotes.Single().Names.EnvironmentName.ShouldBe( "#Dev" );
    }

    [Test]
    public void invalid_names_report_their_own_syntax()
    {
        using( TestHelper.Monitor.CollectEntries( out var entries ) )
        {
            TestConfiguration.Resolve( c =>
            {
                c["DomainName"] = "Bad//Domain";
                c["PartyName"] = "App";
            } ).ShouldBeNull();
            var error = entries.Single( e => e.Text.Contains( "DomainName" ) );
            error.Text.ShouldContain( "path of identifiers" );
            error.Text.ShouldNotContain( "must start with a '#'" );
        }
    }

    [Test]
    public void warnings_are_counted_even_if_the_monitor_filters_them_out()
    {
        var before = TestHelper.Monitor.MinimalFilter;
        using( TestHelper.Monitor.TemporarilySetMinimalFilter( LogFilter.Release ) )
        {
            var tracker = new WarnTracker( TestHelper.Monitor );
            TestHelper.Monitor.Warn( "A warning that the Release filter filters out." );
            tracker.WarnCount.ShouldBe( 1 );
            tracker.Close( TestHelper.Monitor, strictMode: true ).ShouldBeFalse();
            TestHelper.Monitor.MinimalFilter.ShouldBe( LogFilter.Release, "The filter is restored." );

            var lenient = new WarnTracker( TestHelper.Monitor );
            TestHelper.Monitor.Warn( "Another warning." );
            lenient.Close( TestHelper.Monitor, strictMode: false ).ShouldBeTrue();
        }
        TestHelper.Monitor.MinimalFilter.ShouldBe( before );
    }

    [TestCase( "App" )]
    [TestCase( "app" )]
    public void a_remote_cannot_have_the_FullName_of_the_local_party( string remotePartyName )
    {
        TestConfiguration.Resolve( c =>
        {
            c["FullName"] = "Acme/$App";
            c["Remotes:Lost:PartyName"] = remotePartyName;
        } ).ShouldBeNull();
    }

    [Test]
    public void the_party_of_a_tenant_domain_is_its_key_regardless_of_the_case()
    {
        var config = TestConfiguration.Resolve( c =>
        {
            c["FullName"] = "Acme/$App";
            c["Tenants:tenant:FullName"] = "Tenant/$tenant";
        } );
        Throw.DebugAssert( config != null );
        config.Tenants.Single().Names.FullName.Path.ShouldBe( "Tenant/$tenant/#Dev" );
        // The party of a tenant domain is its key, the last part of its domain.
        TestConfiguration.Resolve( c =>
        {
            c["FullName"] = "Acme/$App";
            c["Tenants:Tenant:FullName"] = "Other/$Tenant";
        } ).ShouldBeNull();
    }

    [TestCase( "a//b", "App", "#Dev" )]
    [TestCase( "Undefined", "App", "#Dev" )]
    [TestCase( "External/Sub", "App", "#Dev" )]
    [TestCase( "Acme", "", "#Dev" )]
    [TestCase( "Acme", "x.y", "#Dev" )]
    [TestCase( "Acme", "App", "Prod" )]
    public void the_names_of_the_application_are_validated( string domainName, string partyName, string environmentName )
    {
        TestConfiguration.Resolve( new AppIdentityConfiguration { DomainName = domainName, PartyName = partyName, EnvironmentName = environmentName } )
                         .ShouldBeNull();
    }

    [Test]
    public void the_names_of_the_application_have_defaults()
    {
        var config = TestConfiguration.Resolve( new AppIdentityConfiguration { PartyName = "App" } ).ShouldNotBeNull();
        config.Names.FullName.Path.ShouldBe( "Default/$App/#Dev" );
        TestConfiguration.Resolve( new AppIdentityConfiguration { PartyName = "App", EnvironmentName = "#Development" } )
                         .ShouldNotBeNull().Names.EnvironmentName.ShouldBe( "#Dev" );
    }

    [Test]
    public void DefaultStoreRootPath_is_settled()
    {
        var current = AppIdentityConfiguration.DefaultStoreRootPath;
        Should.NotThrow( () => AppIdentityConfiguration.DefaultStoreRootPath = current );
        Should.Throw<InvalidOperationException>( () => AppIdentityConfiguration.DefaultStoreRootPath = current.AppendPart( "Other" ) );
        Should.Throw<ArgumentException>( () => AppIdentityConfiguration.DefaultStoreRootPath = "Relative/Path" );
        AppIdentityConfiguration.DefaultStoreRootPath.ShouldBe( current );
    }
}
