using CK.Core;
using Shouldly;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using NUnit.Framework;
using System.Linq;
using static CK.Testing.MonitorTestHelper;

namespace CK.AppIdentity.Abstractions.Tests;


[TestFixture]
public class ConfigurationTests
{
    [Test]
    public void basic_agent_configuration()
    {
        var config = TestConfiguration.Resolve( c =>
        {
            c["DomainName"] = "LaToulousaine/France/Albi";
            c["PartyName"] = "SignatureBox";

            c["Remotes:LogTower:DomainName"] = "Signature/SaaSCentral";
            c["Remotes:LogTower:EnvironmentName"] = "#Prod";
            c["Remotes:LogTower:Address"] = "148.54.11.18:3712";

            // The French $SignatureBox talks to the English $TrolleyCentral.
            c["Remotes:TrolleyCentral:FullName"] = "LaToulousaine/London/$TrolleyCentral";
            c["Remotes:Trolley1:PartyName"] = "Trolley1";
        } );
        Throw.DebugAssert( config != null );

        config.Names.FullName.Path.ShouldBe( "LaToulousaine/France/Albi/$SignatureBox/#Dev" );
        config.Names.DomainName.ShouldBe( "LaToulousaine/France/Albi" );
        config.Names.PartyName.ShouldBe( "$SignatureBox" );
        config.Names.EnvironmentName.ShouldBe( "#Dev" );

        config.Remotes.Count.ShouldBe( 3 );

        var logTower = config.Remotes.Single( r => r.Names.FullName == "Signature/SaaSCentral/$LogTower/#Prod" );
        logTower.Names.DomainName.ShouldBe( "Signature/SaaSCentral" );
        logTower.Names.EnvironmentName.ShouldBe( "#Prod" );
        logTower.Names.PartyName.ShouldBe( "$LogTower" );
        logTower.Configuration.Address.ShouldBe( "148.54.11.18:3712" );

        var trolleyCentral = config.Remotes.Single( r => r.Names.FullName == "LaToulousaine/London/$TrolleyCentral/#Dev" );
        trolleyCentral.Names.DomainName.ShouldBe( "LaToulousaine/London" );
        trolleyCentral.Names.EnvironmentName.ShouldBe( "#Dev" );
        trolleyCentral.Names.PartyName.ShouldBe( "$TrolleyCentral" );
        trolleyCentral.Configuration.Address.ShouldBeNull();

        var trolley1 = config.Remotes.Single( r => r.Names.FullName == "LaToulousaine/France/Albi/$Trolley1/#Dev" );
        trolley1.Names.DomainName.ShouldBe( "LaToulousaine/France/Albi" );
        trolley1.Names.EnvironmentName.ShouldBe( "#Dev" );
        trolley1.Names.PartyName.ShouldBe( "$Trolley1" );
        trolley1.Configuration.Address.ShouldBeNull();
    }

    [Test]
    public void tenant_domains_below_tenant_domains_are_written_in_the_Tenants_of_the_App()
    {
        var good = TestConfiguration.Resolve( c =>
        {
            c["FullName"] = "SaaSProduct/$SaaS1/#E";
            c["Tenants:D1:DomainName"] = "D1";
            c["Tenants:D1:Remotes:A1:PartyName"] = "A1";
            c["Tenants:D2:DomainName"] = "D1/D2";
            c["Tenants:D2:Remotes:A2:PartyName"] = "A2";
            c["Tenants:D3:DomainName"] = "D1/D3";
        } );
        Throw.DebugAssert( good != null );
        good.Remotes.ShouldBeEmpty();
        good.Tenants.Count.ShouldBe( 3 );
        good.Tenants.Select( d => d.Names.FullName.Path ).ShouldBe( ["D1/$D1/#E", "D1/D2/$D2/#E", "D1/D3/$D3/#E"], ignoreOrder: true );
        good.Tenants.Single( t => t.Names.PartyName == "$D1" ).Remotes.Single().Names.FullName.Path.ShouldBe( "D1/$A1/#E" );
        good.Tenants.Single( t => t.Names.PartyName == "$D2" ).Remotes.Single().Names.FullName.Path.ShouldBe( "D1/D2/$A2/#E" );
        // The default domain of a tenant domain is below the domain of the application.
        var d = TestConfiguration.Resolve( c =>
        {
            c["FullName"] = "SaaSProduct/$SaaS1/#E";
            c["Tenants:D1:Local:PublicUrl"] = "https://d1.example.com";
        } );
        Throw.DebugAssert( d != null );
        d.Tenants.Single().Names.FullName.Path.ShouldBe( "SaaSProduct/D1/$D1/#E" );
    }

    [Test]
    public void AppIdentityConfiguration_from_IHostEnvironment_and_IConfiguration_can_be_default()
    {
        var hostEnv = new HostingEnvironment()
        {
            ApplicationName = "HostApp",
            EnvironmentName = "HostEnv",
        };
        var config = new MutableConfigurationSection( "AppIdentity" );
        var c = AppIdentityConfiguration.Create( TestHelper.Monitor, config );
        Throw.DebugAssert( c != null );
        var identityConfig = TestConfiguration.Resolve( c, HostDefaults.FromHost( hostEnv ) );
        Throw.DebugAssert( identityConfig != null );
        identityConfig.Names.DomainName.ShouldBe( "Default" );
        identityConfig.Names.EnvironmentName.ShouldBe( "#HostEnv" );
        identityConfig.Names.PartyName.ShouldBe( "$HostApp" );
        identityConfig.Remotes.ShouldBeEmpty();
    }

    [TestCase( "Production", "Sample/$Front/#Dev", true, "but its host is not in Development" )]
    [TestCase( "Development", "Sample/$Front/#Production", false, "but its host is in Development" )]
    [TestCase( "Production", "Sample/$Front/#Production", true, null )]
    [TestCase( "Development", "Sample/$Front/#Dev", true, null )]
    public void the_environment_of_the_host_follows_the_one_of_the_party( string hostEnvironment, string fullName, bool success, string? message )
    {
        var hostEnv = new HostingEnvironment() { ApplicationName = "HostApp", EnvironmentName = hostEnvironment };
        var config = new MutableConfigurationSection( "FakePath" );
        config["AppIdentity:FullName"] = fullName;
        using( TestHelper.Monitor.CollectTexts( out var texts ) )
        {
            var c = AppIdentityConfiguration.Create( TestHelper.Monitor, config.GetRequiredSection( "AppIdentity" ) );
            Throw.DebugAssert( c != null );
            var identityConfig = TestConfiguration.Resolve( c, HostDefaults.FromHost( hostEnv ) );
            (identityConfig != null).ShouldBe( success );
            if( message != null ) texts.ShouldContain( t => t.Contains( message ) );
            else texts.ShouldNotContain( t => t.Contains( "its host is" ) );
        }
    }

    [Test]
    public void AppIdentityConfiguration_from_IHostEnvironment_and_IConfiguration()
    {
        var hostEnv = new HostingEnvironment()
        {
            ApplicationName = "HostApp",
            EnvironmentName = "HostEnv",
        };
        var config = new MutableConfigurationSection( "FakePath" );
        config["AppIdentity:DomainName"] = "OurDomain";
        config["AppIdentity:EnvironmentName"] = "#TestEnvironment";
        config["AppIdentity:PartyName"] = "MyApp";
        config["AppIdentity:Remotes:Daddy:Address"] = "http://x.x";
        var c = AppIdentityConfiguration.Create( TestHelper.Monitor, config.GetRequiredSection( "AppIdentity" ) );
        Throw.DebugAssert( c != null );
        var identityConfig = TestConfiguration.Resolve( c, HostDefaults.FromHost( hostEnv ) );
        Throw.DebugAssert( identityConfig != null );

        identityConfig.Names.DomainName.ShouldBe( "OurDomain" );
        identityConfig.Names.EnvironmentName.ShouldBe( "#TestEnvironment" );
        identityConfig.Names.PartyName.ShouldBe( "$MyApp" );
        identityConfig.Remotes.Count.ShouldBe( 1 );
        var remote = identityConfig.Remotes.Single();
        remote.Names.PartyName.ShouldBe( "$Daddy" );
        remote.Configuration.Address.ShouldBe( "http://x.x" );
        remote.Names.DomainName.ShouldBe( "OurDomain" );
        remote.Names.EnvironmentName.ShouldBe( "#TestEnvironment" );
    }

}
