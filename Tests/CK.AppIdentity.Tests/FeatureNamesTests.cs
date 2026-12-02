using CK.Core;
using CK.Testing;
using CK.Monitoring;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NUnit.Framework;
using Shouldly;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static CK.Testing.MonitorTestHelper;

namespace CK.AppIdentity.Tests;

[TestFixture]
public class FeatureNamesTests
{
    // Allowed by default: only "OptOut": false switches it off.
    [PartyFeature( "OptOut", OptOut = true )]
    public sealed class OptOutFeatureDriver : FeatureBuilderInitializationTests.NoopFeatureDriver
    {
        public OptOutFeatureDriver( ApplicationIdentityService s ) : base( s ) { }
    }

    // A feature of the local parties only: a remote never has it.
    [PartyFeature( "LocalOnly", LocalOnly = true )]
    public sealed class LocalOnlyFeatureDriver : FeatureBuilderInitializationTests.NoopFeatureDriver
    {
        public LocalOnlyFeatureDriver( ApplicationIdentityService s ) : base( s ) { }
    }

    static async Task<(ServiceProvider Services, ApplicationIdentityService Service)> StartAsync( Action<MutableConfigurationSection> configure, CancellationToken cancel )
    {
        var c = AppIdentityConfiguration.Create( TestHelper.Monitor, c =>
        {
            c["FullName"] = "Names/$App";
            c["Remotes:Remote:PartyName"] = "Remote";
            configure( c );
        } ).ShouldNotBeNull();
        var services = new ServiceCollection();
        services.AddSingleton( c );
        services.AddSingleton<ApplicationIdentityService>();
        services.AddSingleton<OptOutFeatureDriver>();
        services.AddSingleton<IApplicationIdentityFeatureDriver>( sp => sp.GetRequiredService<OptOutFeatureDriver>() );
        services.AddSingleton<FeatureBuilderInitializationTests.LocalAsymFeatureDriver>();
        services.AddSingleton<IApplicationIdentityFeatureDriver>( sp => sp.GetRequiredService<FeatureBuilderInitializationTests.LocalAsymFeatureDriver>() );
        services.AddSingleton<LocalOnlyFeatureDriver>();
        services.AddSingleton<IApplicationIdentityFeatureDriver>( sp => sp.GetRequiredService<LocalOnlyFeatureDriver>() );
        services.AddSingleton( AppIdentityTestHelper.CreateComponentDirectory( typeof( OptOutFeatureDriver ),
                                                                               typeof( FeatureBuilderInitializationTests.LocalAsymFeatureDriver ),
                                                                               typeof( LocalOnlyFeatureDriver ) ) );
        var sp = services.BuildServiceProvider();
        var s = sp.GetRequiredService<ApplicationIdentityService>();
        await ((IHostedService)s).StartAsync( cancel );
        return (sp, s);
    }

    // The GrandOutput dispatches the logs asynchronously.
    static async Task<List<string>> CollectAsync( GrandOutputMemoryCollector logs, string expected )
    {
        var all = new List<string>();
        for( int i = 0; i < 50; ++i )
        {
            all.AddRange( logs.ExtractCurrentTexts() );
            if( all.Any( t => t.Contains( expected ) ) ) break;
            await Task.Delay( 20 );
        }
        return all;
    }

    [Test]
    [CancelAfter( 5000 )]
    public async Task feature_names_are_case_insensitive_Async( CancellationToken cancel )
    {
        var (sp, s) = await StartAsync( c =>
        {
            c["Local:OPTOUT"] = "false";
            c["Remotes:Remote:asymremote"] = "true";
        }, cancel );
        await using( sp )
        {
            await s.InitializationTask.WaitAsync( cancel );
            var optOut = sp.GetRequiredService<OptOutFeatureDriver>();
            optOut.IsAllowedFeature( s ).ShouldBeFalse( "'OPTOUT': false turns 'OptOut' off." );
            optOut.IsAllowedFeature( s.Remotes.Single() ).ShouldBeTrue();
            sp.GetRequiredService<FeatureBuilderInitializationTests.LocalAsymFeatureDriver>().IsAllowedFeature( s.Remotes.Single() ).ShouldBeTrue();
        }
    }

    [Test]
    [CancelAfter( 5000 )]
    public async Task an_unknown_feature_name_is_a_warning_Async( CancellationToken cancel )
    {
        using var logs = GrandOutput.Default.ShouldNotBeNull().CreateMemoryCollector( 200 );
        var (sp, s) = await StartAsync( c =>
        {
            c["Local:OptOutt"] = "false";
            // "Asym" on a local party and "AsymRemote" on a remote are known names.
            c["Remotes:Remote:OptOutt"] = "false";
            c["Remotes:Remote:AsymRemote"] = "false";
        }, cancel );
        await using( sp )
        {
            await s.InitializationTask.WaitAsync( cancel );
            sp.GetRequiredService<OptOutFeatureDriver>().IsAllowedFeature( s ).ShouldBeTrue( "The typo turns nothing off." );
            var texts = await CollectAsync( logs, "Unknown feature 'OptOutt'" );
            texts.ShouldContain( t => t.StartsWith( "Unknown feature 'OptOutt' declared by '" )
                                      && t.Contains( "Names/$App" ) && t.Contains( "Names/$Remote" ) );
            texts.ShouldNotContain( t => t.Contains( "Unknown feature 'AsymRemote'" ) );
        }
    }

    // A declaration is true, false or the section of the feature: another value is an error (it would declare the feature).
    // The key of an asymmetric feature is "Asym" on a local party and "AsymRemote" on a remote: the key of the other side
    // in a party's own keys is an error (it means nothing there), unless it is false (it declares nothing: it switches off
    // the key that a "Defaults" gives the party). A "Defaults" holds the keys of all the parties below it.
    [TestCase( "Local:OptOut", "yes", ":Local:OptOut\" = 'yes': a feature is declared by true, false or its section" )]
    [TestCase( "Remotes:Remote:Asym", "true", "\"Asym\" is the key of the Local side of the feature 'Asym'" )]
    [TestCase( "Remotes:Remote:Asym:Setting", "1", "\"Asym\" is the key of the Local side of the feature 'Asym'" )]
    [TestCase( "Local:AsymRemote", "true", "\"AsymRemote\" is the key of the Remote side of the feature 'Asym'" )]
    [TestCase( "Remotes:Remote:Asym", "false", null )]
    [TestCase( "Local:AsymRemote", "false", null )]
    [TestCase( "Defaults:AsymRemote", "true", null )]
    [CancelAfter( 5000 )]
    public async Task a_declaration_is_a_boolean_or_a_section_with_the_key_of_the_party_side_Async( string key, string value, string? error, CancellationToken cancel )
    {
        using var logs = GrandOutput.Default.ShouldNotBeNull().CreateMemoryCollector( 200 );
        var (sp, s) = await StartAsync( c =>
        {
            c[key] = value;
            c["Defaults:Asym"] = "false";
        }, cancel );
        await using( sp )
        {
            if( error == null )
            {
                await s.InitializationTask.WaitAsync( cancel );
            }
            else
            {
                await Should.ThrowAsync<CKException>( () => s.InitializationTask.WaitAsync( cancel ) );
                var texts = await CollectAsync( logs, error );
                texts.ShouldContain( t => t.Contains( error ) );
            }
        }
    }

    // A LocalOnly feature: its key in the own keys of a remote is an error (unless it is false), a "Defaults" gives it to the
    // local parties only.
    [TestCase( "Remotes:Remote:LocalOnly", "true", "Invalid \"AppIdentity:Remotes:Remote:LocalOnly\": the feature 'LocalOnly' is a feature of the local parties only" )]
    [TestCase( "Remotes:Remote:LocalOnly:Setting", "1", "Invalid \"AppIdentity:Remotes:Remote:LocalOnly\": the feature 'LocalOnly' is a feature of the local parties only" )]
    [TestCase( "Remotes:Remote:LocalOnly", "false", null )]
    [TestCase( "Defaults:LocalOnly", "true", null )]
    [TestCase( "Local:LocalOnly", "true", null )]
    [CancelAfter( 5000 )]
    public async Task a_LocalOnly_feature_is_never_a_feature_of_a_remote_Async( string key, string value, string? error, CancellationToken cancel )
    {
        using var logs = GrandOutput.Default.ShouldNotBeNull().CreateMemoryCollector( 200 );
        var (sp, s) = await StartAsync( c => c[key] = value, cancel );
        await using( sp )
        {
            if( error == null )
            {
                await s.InitializationTask.WaitAsync( cancel );
                var d = sp.GetRequiredService<LocalOnlyFeatureDriver>();
                d.LocalOnly.ShouldBeTrue();
                d.IsAllowedFeature( s ).ShouldBe( key != "Remotes:Remote:LocalOnly" );
                d.IsAllowedFeature( s.Remotes.Single() ).ShouldBeFalse( "A remote never has a LocalOnly feature." );
            }
            else
            {
                await Should.ThrowAsync<CKException>( () => s.InitializationTask.WaitAsync( cancel ) );
                var texts = await CollectAsync( logs, error );
                texts.ShouldContain( t => t.Contains( error ) );
            }
        }
    }

    // A "Defaults" gives its keys to all the parties below it: "Asym" in the root "Defaults" declares the Local side on the
    // remotes too, an error on a remote that doesn't declare "AsymRemote". The remote switches it off with its own false.
    [TestCase( false )]
    [TestCase( true )]
    [CancelAfter( 5000 )]
    public async Task a_remote_switches_off_the_Local_side_key_that_a_Defaults_gives_it_Async( bool switchedOff, CancellationToken cancel )
    {
        using var logs = GrandOutput.Default.ShouldNotBeNull().CreateMemoryCollector( 200 );
        var (sp, s) = await StartAsync( c =>
        {
            c["Defaults:Asym"] = "true";
            if( switchedOff ) c["Remotes:Remote:Asym"] = "false";
        }, cancel );
        await using( sp )
        {
            if( switchedOff )
            {
                await s.InitializationTask.WaitAsync( cancel );
                sp.GetRequiredService<FeatureBuilderInitializationTests.LocalAsymFeatureDriver>().IsAllowedFeature( s ).ShouldBeTrue();
            }
            else
            {
                await Should.ThrowAsync<CKException>( () => s.InitializationTask.WaitAsync( cancel ) );
                var error = "'Names/$Remote/#Dev' declares the 'Asym' feature";
                var texts = await CollectAsync( logs, error );
                texts.ShouldContain( t => t.Contains( error ) );
            }
        }
    }

    [Test]
    [CancelAfter( 5000 )]
    public async Task an_unknown_feature_name_fails_the_start_in_StrictConfigurationMode_Async( CancellationToken cancel )
    {
        var (sp, s) = await StartAsync( c =>
        {
            c["StrictConfigurationMode"] = "true";
            c["Remotes:Remote:Tranport"] = "false";
        }, cancel );
        await using( sp )
        {
            await Should.ThrowAsync<CKException>( () => s.InitializationTask.WaitAsync( cancel ) );
        }
    }

    [Test]
    [CancelAfter( 5000 )]
    public async Task an_unknown_feature_name_of_a_dynamic_party_fails_its_addition_in_StrictConfigurationMode_Async( CancellationToken cancel )
    {
        var (sp, s) = await StartAsync( c => c["StrictConfigurationMode"] = "true", cancel );
        await using( sp )
        {
            await s.InitializationTask.WaitAsync( cancel );
            (await s.AddRemoteAsync( TestHelper.Monitor, c =>
            {
                c["Dynamic:PartyName"] = "Dynamic";
                c["Dynamic:OptOutt"] = "false";
            } )).ShouldBeNull();
            (await s.AddRemoteAsync( TestHelper.Monitor, c =>
            {
                c["Dynamic:PartyName"] = "Dynamic";
                c["Dynamic:optout"] = "false";
            } )).ShouldNotBeNull();
        }
    }
}
