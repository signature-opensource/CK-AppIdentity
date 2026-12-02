using CK.Core;
using CK.Monitoring;
using CK.Testing;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Shouldly;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static CK.Testing.MonitorTestHelper;

namespace CK.AppIdentity.Tests;

[TestFixture]
public class ConfigurationDefaultsTests
{
    static void ShouldFail( Action<MutableConfigurationSection> configure, string expectedError )
    {
        using( TestHelper.Monitor.CollectTexts( out var logs ) )
        {
            TestConfiguration.Resolve( c =>
            {
                c["FullName"] = "Acme/$App";
                configure( c );
            } ).ShouldBeNull();
            logs.ShouldContain( l => l.Contains( expectedError ), customMessage: expectedError );
        }
    }

    [Test]
    public void the_structural_levels_only_have_their_identity_and_their_structure()
    {
        ShouldFail( c => c["KeyManagement"] = "true",
                    "Unknown key 'AppIdentity:KeyManagement': the keys of 'AppIdentity' are " );
        ShouldFail( c => c["Assemblies:CK.Core"] = "C",
                    "Unknown key 'AppIdentity:Assemblies': the keys of 'AppIdentity' are " );
        ShouldFail( c =>
        {
            c["Tenants:Tenant:FullName"] = "Acme/Tenant/$Tenant";
            c["Tenants:Tenant:MaxClockOffset"] = "00:00:10";
        }, "Unknown key 'AppIdentity:Tenants:Tenant:MaxClockOffset': the keys of 'AppIdentity:Tenants:Tenant' are " );
    }

    // A remote has no "Local" (its keys are its features: "Local" is an unknown feature) and its "Defaults" applies to
    // nothing (no party is below a remote: its values are never read).
    [TestCase( "Local:A", "Unknown feature 'Local' declared by 'DefaultsReport/$Remote/#Dev'" )]
    [TestCase( "Defaults:A", "Unknown feature 'A' in \"AppIdentity:Remotes:Remote:Defaults:A\"" )]
    [CancelAfter( 5000 )]
    public async Task a_remote_has_no_Local_and_no_Defaults_Async( string key, string expectedError, CancellationToken cancel )
    {
        using var logs = GrandOutput.Default.ShouldNotBeNull().CreateMemoryCollector( 200 );
        var (sp, s, init) = await DefaultsReportTests.StartAsync( $"RemoteKeys{key.Replace( ":", "" )}", c =>
        {
            c["StrictConfigurationMode"] = "true";
            c["Remotes:Remote:" + key] = "true";
        }, cancel );
        await using( sp )
        {
            init.IsFaulted.ShouldBeTrue();
            var texts = await DefaultsReportTests.CollectAsync( logs, expectedError );
            texts.ShouldContain( t => t.Contains( expectedError ), customMessage: expectedError );
        }
    }

    // The names, the address, the public URL of a party are its own: a "Defaults" can't set them. An unknown key in a
    // "Defaults" (a structure) is an unknown feature.
    [TestCase( "Defaults:EnvironmentName", "#Prod", "Invalid \"AppIdentity:Defaults:EnvironmentName\": 'EnvironmentName' is the value of one party, a \"Defaults\" can't set it." )]
    [TestCase( "Defaults:Address", "http://x", "Invalid \"AppIdentity:Defaults:Address\": 'Address' is the value of one party, a \"Defaults\" can't set it." )]
    [TestCase( "Defaults:Parties:0:PartyName", "A", "Unknown feature 'Parties' in \"AppIdentity:Defaults:Parties:0:PartyName\"" )]
    [CancelAfter( 5000 )]
    public async Task Defaults_hold_values_not_an_identity_or_a_structure_Async( string key, string value, string expectedError, CancellationToken cancel )
    {
        using var logs = GrandOutput.Default.ShouldNotBeNull().CreateMemoryCollector( 200 );
        var name = $"DefaultsValues{key.Split( ':' )[1]}";
        var (sp, s, init) = await DefaultsReportTests.StartAsync( name, c =>
        {
            c["StrictConfigurationMode"] = "true";
            c[key] = value;
            c["Remotes:R:PartyName"] = "R";
        }, cancel );
        await using( sp )
        {
            init.IsFaulted.ShouldBeTrue();
            var texts = await DefaultsReportTests.CollectAsync( logs, expectedError );
            texts.ShouldContain( t => t.Contains( expectedError ), customMessage: expectedError );
        }
    }

    // The declaration of a feature: true for a section, its value otherwise, null when there is none.
    static bool? GetDeclaration( IParty p, string featureName )
    {
        return ((ApplicationIdentityParty)p).FeatureConfiguration.GetDeclaration( featureName ) is { } s
                ? !(s.Value != null && !s.GetChildren().Any() && s.Value.Equals( "false", StringComparison.OrdinalIgnoreCase ))
                : null;
    }

    static bool HasOwnKey( IParty p, string key ) => ((ApplicationIdentityParty)p).FeatureConfiguration.TryGetOwn( key ) != null;

    [Test]
    public void the_features_are_resolved_along_the_Defaults_the_nearest_wins()
    {
        var config = TestConfiguration.Create( c =>
        {
            c["FullName"] = "Acme/$App";
            c["Defaults:A"] = "true";
            c["Defaults:Z"] = "false";
            c["Local:L:Setting"] = "1";
            c["Remotes:R1:PartyName"] = "R1";
            c["Tenants:Tenant:FullName"] = "Acme/Tenant/$Tenant";
            c["Tenants:Tenant:Defaults:Z"] = "true";
            c["Tenants:Tenant:Defaults:A"] = "false";
            c["Tenants:Tenant:Local:A"] = "true";
            c["Tenants:Tenant:Remotes:R2:PartyName"] = "R2";
            c["Remotes:R3:DomainName"] = "Acme/Group";
            c["Remotes:R3:A"] = "false";
        } );
        var s = new ApplicationIdentityService( config, AppIdentityTestHelper.CreateServiceProvider() );

        // A section declares its feature.
        GetDeclaration( s, "L" ).ShouldBe( true );
        GetDeclaration( s, "a" ).ShouldBe( true );
        GetDeclaration( s, "Z" ).ShouldBe( false );
        GetDeclaration( s, "G" ).ShouldBeNull();
        // The feature keys of a party are its own ones and the ones of the "Defaults" above it.
        s.FeatureConfiguration.GetFeatureKeys().ShouldBe( ["L", "A", "Z"], ignoreOrder: true );
        // Its own keys are the ones of its section, not the ones of the "Defaults" above it.
        HasOwnKey( s, "l" ).ShouldBeTrue();
        HasOwnKey( s, "A" ).ShouldBeFalse();

        var r1 = s.Remotes.Single( r => r.PartyName == "$R1" );
        GetDeclaration( r1, "A" ).ShouldBe( true );
        GetDeclaration( r1, "Z" ).ShouldBe( false );
        GetDeclaration( r1, "L" ).ShouldBeNull();

        // The nearest wins: the tenant's "Defaults", then its own keys.
        var tenant = s.TenantDomains.Single();
        GetDeclaration( tenant, "A" ).ShouldBe( true );
        GetDeclaration( tenant, "Z" ).ShouldBe( true );
        var r2 = tenant.Remotes.Single();
        GetDeclaration( r2, "A" ).ShouldBe( false );
        GetDeclaration( r2, "Z" ).ShouldBe( true );

        // An own key wins over the "Defaults".
        var r3 = s.Remotes.Single( r => r.PartyName == "$R3" );
        r3.DomainName.ShouldBe( "Acme/Group" );
        HasOwnKey( r3, "A" ).ShouldBeTrue();
        GetDeclaration( r3, "A" ).ShouldBe( false );
        GetDeclaration( r3, "Z" ).ShouldBe( false );
        var c3 = ((ApplicationIdentityParty)r3).FeatureConfiguration;
        c3.IsAllowedFeature( "Other", isAllowedByDefault: true ).ShouldBeTrue();
        c3.IsAllowedFeature( "Other", isAllowedByDefault: false ).ShouldBeFalse();
    }

    [Test]
    public void the_assemblies_are_resolved_along_the_Defaults()
    {
        var config = TestConfiguration.Resolve( c =>
        {
            c["FullName"] = "Acme/$App";
            c["Defaults:Assemblies:CK.Core"] = "Core";
            c["Local:Assemblies:CK.AppIdentity"] = "App";
            c["Remotes:R1:PartyName"] = "R1";
        } ).ShouldNotBeNull();
        config.Local.Assemblies.Assemblies.Values.ShouldBe( ["CK.Core", "CK.AppIdentity"], ignoreOrder: true );
        config.Remotes.Single().Assemblies.Assemblies.Values.ShouldBe( ["CK.Core"] );
    }

    // An optional symmetric feature.
    [PartyFeature( "Asym" )]
    public sealed class AsymFeatureDriver : FeatureBuilderInitializationTests.NoopFeatureDriver
    {
        public AsymFeatureDriver( ApplicationIdentityService s ) : base( s ) { }
    }

    [Test]
    public void a_feature_driver_reads_a_local_party_in_its_Local()
    {
        var c = AppIdentityConfiguration.Create( TestHelper.Monitor, c =>
        {
            c["FullName"] = "Acme/$App";
            c["Defaults:Asym"] = "true";
            c["Remotes:R1:PartyName"] = "R1";
            c["Remotes:R2:Asym"] = "false";
        } ).ShouldNotBeNull();
        var s = new ApplicationIdentityService( c, AppIdentityTestHelper.CreateServiceProvider( typeof( AsymFeatureDriver ) ) );
        var driver = new AsymFeatureDriver( s );
        driver.IsRootAllowed.ShouldBeTrue();
        driver.IsAllowedFeature( s ).ShouldBeTrue();
        driver.IsAllowedFeature( s.Remotes.Single( r => r.PartyName == "$R1" ) ).ShouldBeTrue();
        driver.IsAllowedFeature( s.Remotes.Single( r => r.PartyName == "$R2" ) ).ShouldBeFalse();

        // Declared only in the root's Local: the remotes don't have it.
        var c2 = AppIdentityConfiguration.Create( TestHelper.Monitor, c =>
        {
            c["FullName"] = "Acme/$App";
            c["Local:Asym"] = "true";
            c["Remotes:R1:PartyName"] = "R1";
        } ).ShouldNotBeNull();
        var s2 = new ApplicationIdentityService( c2, AppIdentityTestHelper.CreateServiceProvider( typeof( AsymFeatureDriver ) ) );
        var driver2 = new AsymFeatureDriver( s2 );
        driver2.IsAllowedFeature( s2 ).ShouldBeTrue();
        driver2.IsAllowedFeature( s2.Remotes.Single() ).ShouldBeFalse();
    }
}
