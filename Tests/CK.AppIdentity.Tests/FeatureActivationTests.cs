using CK.Core;
using CK.Monitoring;
using CK.Testing;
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

/// <summary>
/// The declarations of the features follow whether they are opt-in or opt-out (<see cref="PartyFeatureAttribute.OptOut"/>):
/// <c>false</c> turns an opt-out feature off, a redundant <c>true</c> or <c>false</c> is a warning.
/// </summary>
[TestFixture]
public class FeatureActivationTests
{
    [PartyFeature( "OptIn" )]
    public sealed class OptInFeatureDriver : FeatureBuilderInitializationTests.NoopFeatureDriver
    {
        public OptInFeatureDriver( ApplicationIdentityService s ) : base( s ) { }
    }

    [PartyFeature( "OptOut", OptOut = true )]
    public sealed class OptOutFeatureDriver : FeatureBuilderInitializationTests.NoopFeatureDriver
    {
        public OptOutFeatureDriver( ApplicationIdentityService s ) : base( s ) { }
    }

    // Needy requires OptIn: a party that has Needy must have OptIn.
    [PartyFeature( "Needy" )]
    [Requires<OptInFeatureDriver>]
    public sealed class NeedyFeatureDriver : FeatureBuilderInitializationTests.NoopFeatureDriver
    {
        public NeedyFeatureDriver( ApplicationIdentityService s ) : base( s ) { }
    }

    static async Task<(ServiceProvider Services, ApplicationIdentityService Service)> StartAsync( Action<MutableConfigurationSection> configure,
                                                                                                 CancellationToken cancel,
                                                                                                 Dictionary<string, IEnumerable<Type>>? typeSets = null )
    {
        var c = AppIdentityConfiguration.Create( TestHelper.Monitor, c =>
        {
            c["FullName"] = "Activation/$App";
            c["Remotes:Remote:PartyName"] = "Remote";
            configure( c );
        } ).ShouldNotBeNull();
        var services = new ServiceCollection();
        services.AddSingleton( c );
        services.AddSingleton<ApplicationIdentityService>();
        services.AddSingleton<OptInFeatureDriver>();
        services.AddSingleton<IApplicationIdentityFeatureDriver>( sp => sp.GetRequiredService<OptInFeatureDriver>() );
        services.AddSingleton<OptOutFeatureDriver>();
        services.AddSingleton<IApplicationIdentityFeatureDriver>( sp => sp.GetRequiredService<OptOutFeatureDriver>() );
        services.AddSingleton<NeedyFeatureDriver>();
        services.AddSingleton<IApplicationIdentityFeatureDriver>( sp => sp.GetRequiredService<NeedyFeatureDriver>() );
        services.AddSingleton( AppIdentityTestHelper.CreateComponentDirectory( [typeof( OptInFeatureDriver ), typeof( OptOutFeatureDriver ), typeof( NeedyFeatureDriver )], typeSets ) );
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
    public async Task opt_in_or_opt_out_gives_the_default_Async( CancellationToken cancel )
    {
        var (sp, s) = await StartAsync( c => { }, cancel );
        await using( sp )
        {
            await s.InitializationTask.WaitAsync( cancel );
            var optIn = sp.GetRequiredService<OptInFeatureDriver>();
            optIn.OptOut.ShouldBeFalse();
            optIn.IsAllowedFeature( s ).ShouldBeFalse();
            var optOut = sp.GetRequiredService<OptOutFeatureDriver>();
            optOut.OptOut.ShouldBeTrue();
            optOut.IsAllowedFeature( s ).ShouldBeTrue();
            optOut.IsAllowedFeature( s.Remotes.Single() ).ShouldBeTrue();
        }
    }

    [Test]
    [CancelAfter( 5000 )]
    public async Task false_turns_an_opt_out_feature_off_Async( CancellationToken cancel )
    {
        var (sp, s) = await StartAsync( c => c["Remotes:Remote:OptOut"] = "false", cancel );
        await using( sp )
        {
            await s.InitializationTask.WaitAsync( cancel );
            var optOut = sp.GetRequiredService<OptOutFeatureDriver>();
            optOut.IsAllowedFeature( s ).ShouldBeTrue();
            optOut.IsAllowedFeature( s.Remotes.Single() ).ShouldBeFalse();
        }
    }

    [Test]
    [CancelAfter( 5000 )]
    public async Task a_redundant_declaration_is_a_warning_Async( CancellationToken cancel )
    {
        using var logs = GrandOutput.Default.ShouldNotBeNull().CreateMemoryCollector( 200 );
        var (sp, s) = await StartAsync( c =>
        {
            c["Local:OptIn"] = "false";
            c["Local:OptOut"] = "true";
        }, cancel );
        await using( sp )
        {
            await s.InitializationTask.WaitAsync( cancel );
            var texts = await CollectAsync( logs, "Redundant \"OptOut\"" );
            texts.ShouldContain( t => t.StartsWith( "Redundant \"OptIn\": false: the feature is opt-in, it is off unless declared" ) );
            texts.ShouldContain( t => t.StartsWith( "Redundant \"OptOut\": true: the feature is opt-out, it is on unless turned off" ) && !t.Contains( "Activation/$Remote" ) );
        }
    }

    [Test]
    [CancelAfter( 5000 )]
    public async Task a_feature_without_model_has_no_configuration_Async( CancellationToken cancel )
    {
        using var logs = GrandOutput.Default.ShouldNotBeNull().CreateMemoryCollector( 200 );
        var (sp, s) = await StartAsync( c =>
        {
            // Strict mode: a configuration problem fails the start (in the "#Dev" environment, it is a warning).
            c["StrictConfigurationMode"] = "true";
            c["Remotes:Remote:OptOut:Some"] = "Setting";
        }, cancel );
        await using( sp )
        {
            await Should.ThrowAsync<CKException>( () => s.InitializationTask.WaitAsync( cancel ) );
            var texts = await CollectAsync( logs, "has no configuration of its own" );
            texts.ShouldContain( t => t.Contains( "OptOut:Some\": the feature 'OptOut' has no configuration model, its keys are its options (none)." ) );
        }
    }

    // The set of "$App" doesn't contain OptOut: the types drive.
    static readonly Dictionary<string, IEnumerable<Type>> _restricted = new() { { "$App", [typeof( OptInFeatureDriver )] } };

    [Test]
    [CancelAfter( 5000 )]
    public async Task a_feature_that_is_not_a_member_of_the_set_of_a_party_does_not_apply_to_it_Async( CancellationToken cancel )
    {
        var (sp, s) = await StartAsync( c => c["Local:OptOut"] = "false", cancel, _restricted );
        await using( sp )
        {
            await s.InitializationTask.WaitAsync( cancel );
            var optOut = sp.GetRequiredService<OptOutFeatureDriver>();
            optOut.IsMember( s ).ShouldBeFalse();
            optOut.IsAllowedFeature( s ).ShouldBeFalse( "Allowed by default but not a member." );
            optOut.IsAllowedFeature( s.Remotes.Single() ).ShouldBeFalse( "A remote uses the set of its local party." );
        }
    }

    [Test]
    [CancelAfter( 5000 )]
    public async Task declaring_a_feature_that_is_not_a_member_is_an_error_Async( CancellationToken cancel )
    {
        using var logs = GrandOutput.Default.ShouldNotBeNull().CreateMemoryCollector( 200 );
        var (sp, s) = await StartAsync( c => c["Remotes:Remote:OptOut:Some"] = "Setting", cancel, _restricted );
        await using( sp )
        {
            await Should.ThrowAsync<CKException>( () => s.InitializationTask.WaitAsync( cancel ) );
            var texts = await CollectAsync( logs, "The feature 'OptOut' is declared by" );
            texts.ShouldContain( t => t.StartsWith( "The feature 'OptOut' is declared by '" ) && t.Contains( "Activation/$Remote" ) && t.Contains( "is not a member of the type set of their party" ) );
        }
    }

    [Test]
    [CancelAfter( 5000 )]
    public async Task the_scope_of_a_party_is_checked_at_start_Async( CancellationToken cancel )
    {
        using var logs = GrandOutput.Default.ShouldNotBeNull().CreateMemoryCollector( 200 );
        var (sp, s) = await StartAsync( c => c["Local:Needy"] = "true", cancel );
        await using( sp )
        {
            await Should.ThrowAsync<CKException>( () => s.InitializationTask.WaitAsync( cancel ) );
            var texts = await CollectAsync( logs, "requires 'OptInFeatureDriver'" );
            texts.ShouldContain( t => t.StartsWith( "'NeedyFeatureDriver' of 'Application: Activation/$App" ) && t.Contains( "requires 'OptInFeatureDriver' that" ) );
        }
        (sp, s) = await StartAsync( c => { c["Local:Needy"] = "true"; c["Local:OptIn"] = "true"; }, cancel );
        await using( sp )
        {
            await s.InitializationTask.WaitAsync( cancel );
        }
    }

    [Test]
    [CancelAfter( 5000 )]
    public async Task the_scope_of_a_remote_is_checked_at_start_and_when_it_is_added_Async( CancellationToken cancel )
    {
        using var logs = GrandOutput.Default.ShouldNotBeNull().CreateMemoryCollector( 200 );
        // The remote has Needy (the local party doesn't): it must have OptIn.
        var (sp, s) = await StartAsync( c => c["Remotes:Remote:Needy"] = "true", cancel );
        await using( sp )
        {
            await Should.ThrowAsync<CKException>( () => s.InitializationTask.WaitAsync( cancel ) );
            var texts = await CollectAsync( logs, "requires 'OptInFeatureDriver'" );
            texts.ShouldContain( t => t.StartsWith( "'NeedyFeatureDriver' of '" ) && t.Contains( "Remote" ) && t.Contains( "requires 'OptInFeatureDriver' that" ) );
        }
        // The local party's OptIn is not the remote's.
        (sp, s) = await StartAsync( c => { c["Remotes:Remote:Needy"] = "true"; c["Local:OptIn"] = "true"; }, cancel );
        await using( sp )
        {
            await Should.ThrowAsync<CKException>( () => s.InitializationTask.WaitAsync( cancel ) );
        }
        (sp, s) = await StartAsync( c => { c["Remotes:Remote:Needy"] = "true"; c["Remotes:Remote:OptIn"] = "true"; }, cancel );
        await using( sp )
        {
            await s.InitializationTask.WaitAsync( cancel );
            // A dynamic remote is checked too: it is not added.
            (await s.AddRemoteAsync( TestHelper.Monitor, r => r["Dyn:Needy"] = "true" )).ShouldBeNull();
            (await s.AddRemoteAsync( TestHelper.Monitor, r => { r["Dyn:Needy"] = "true"; r["Dyn:OptIn"] = "true"; } )).ShouldNotBeNull();
        }
    }
}
