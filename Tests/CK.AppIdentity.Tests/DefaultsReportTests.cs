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

// At the end of the setup, the values of the "Defaults" that no reading accessed are reported (AppIdentityAgent.CheckUnreadDefaults).
[TestFixture]
public class DefaultsReportTests
{
    public sealed class ModeledConfiguration : IConfigurationModel
    {
        public int Size { get; init; } = 1;

        public string? Color { get; init; }
    }

    // An opt-in feature with a configuration model: every party on which it is allowed reads its model.
    [PartyFeature( "Modeled" )]
    public sealed class ModeledFeatureDriver : ApplicationIdentityFeatureDriver<ModeledConfiguration>
    {
        public ModeledFeatureDriver( ApplicationIdentityService s ) : base( s ) { }

        protected internal override Task<bool> SetupAsync( FeatureLifetimeContext context ) => Task.FromResult( true );
        protected internal override Task<bool> SetupDynamicRemoteAsync( FeatureLifetimeContext context, IOwnedParty party ) => Task.FromResult( true );
        protected internal override Task TeardownDynamicRemoteAsync( FeatureLifetimeContext context, IOwnedParty party ) => Task.CompletedTask;
        protected internal override Task TeardownAsync( FeatureLifetimeContext context ) => Task.CompletedTask;
    }

    /// <summary>
    /// Starts a service with the <see cref="ModeledFeatureDriver"/> (and other drivers): the returned task is the
    /// initialization (faulted when the start fails). The service is in "#Dev" unless configured.
    /// </summary>
    internal static async Task<(ServiceProvider Services, ApplicationIdentityService Service, Task Initialization)> StartAsync( string partyName,
                                                                                                                              Action<MutableConfigurationSection> configure,
                                                                                                                              CancellationToken cancel,
                                                                                                                              params Type[] drivers )
    {
        var c = AppIdentityConfiguration.Create( TestHelper.Monitor, c =>
        {
            c["FullName"] = $"DefaultsReport/${partyName}";
            configure( c );
        } ).ShouldNotBeNull();
        var services = new ServiceCollection();
        services.AddApplicationIdentityForTests( c, drivers.Length == 0 ? [typeof( ModeledFeatureDriver )] : drivers );
        var sp = services.BuildServiceProvider();
        var s = sp.GetRequiredService<ApplicationIdentityService>();
        await ((IHostedService)s).StartAsync( cancel );
        var init = s.InitializationTask.WaitAsync( cancel );
        try { await init; } catch { }
        return (sp, s, init);
    }

    // The GrandOutput dispatches the logs asynchronously.
    internal static async Task<List<string>> CollectAsync( GrandOutputMemoryCollector logs, string expected )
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

    // Waits for the end of the start logs: the agent's group is closed.
    static async Task<List<string>> CollectAllAsync( GrandOutputMemoryCollector logs )
    {
        await Task.Delay( 200 );
        return await CollectAsync( logs, "This text never appears." );
    }

    [Test]
    [CancelAfter( 5000 )]
    public async Task a_PublicUrl_in_a_Defaults_is_an_error_Async( CancellationToken cancel )
    {
        using var logs = GrandOutput.Default.ShouldNotBeNull().CreateMemoryCollector( 200 );
        var (sp, s, init) = await StartAsync( "PublicUrl", c => c["Defaults:PublicUrl"] = "https://acme.com", cancel );
        await using( sp )
        {
            init.IsFaulted.ShouldBeTrue( "The start fails." );
            var texts = await CollectAsync( logs, "Defaults:PublicUrl" );
            texts.ShouldContain( "Invalid \"AppIdentity:Defaults:PublicUrl\": 'PublicUrl' is the value of one party, a \"Defaults\" can't set it." );
        }
    }

    [TestCase( false )]
    [TestCase( true )]
    [CancelAfter( 5000 )]
    public async Task an_unknown_feature_in_a_Defaults_is_a_warning_in_Dev_and_an_error_when_strict_Async( bool strict, CancellationToken cancel )
    {
        using var logs = GrandOutput.Default.ShouldNotBeNull().CreateMemoryCollector( 200 );
        var (sp, s, init) = await StartAsync( $"UnknownFeature{strict}", c =>
        {
            if( strict ) c["StrictConfigurationMode"] = "true";
            c["Defaults:Modeld"] = "true";
        }, cancel );
        await using( sp )
        {
            s.StrictConfigurationMode.ShouldBe( strict );
            init.IsFaulted.ShouldBe( strict );
            var expected = "Unknown feature 'Modeld' in \"AppIdentity:Defaults:Modeld\" (the features are 'Modeled').";
            var texts = await CollectAsync( logs, expected );
            texts.ShouldContain( strict ? expected + " StrictConfigurationMode is true." : expected );
        }
    }

    [TestCase( false )]
    [TestCase( true )]
    [CancelAfter( 5000 )]
    public async Task an_unknown_key_of_a_known_feature_in_a_Defaults_is_a_warning_in_Dev_and_an_error_when_strict_Async( bool strict, CancellationToken cancel )
    {
        using var logs = GrandOutput.Default.ShouldNotBeNull().CreateMemoryCollector( 200 );
        var (sp, s, init) = await StartAsync( $"UnknownKey{strict}", c =>
        {
            if( strict ) c["StrictConfigurationMode"] = "true";
            // A typo below the section of the feature (declared for every party below).
            c["Defaults:Modeled:Sise"] = "3";
            c["Remotes:R:PartyName"] = "R";
        }, cancel );
        await using( sp )
        {
            init.IsFaulted.ShouldBe( strict );
            var expected = "Unknown key 'Sise' of the feature 'Modeled' in \"AppIdentity:Defaults:Modeled:Sise\".";
            var texts = await CollectAsync( logs, expected );
            texts.ShouldContain( strict ? expected + " StrictConfigurationMode is true." : expected );
            if( !strict )
            {
                // The feature is declared: the parties read their model (the typo keeps the default).
                var d = sp.GetRequiredService<ModeledFeatureDriver>();
                d.GetModel( s ).Size.ShouldBe( 1 );
                d.GetModel( s.Remotes.Single() ).Size.ShouldBe( 1 );
            }
        }
    }

    [Test]
    [CancelAfter( 5000 )]
    public async Task a_value_of_a_Defaults_that_every_party_overrides_is_a_warning_even_when_strict_Async( CancellationToken cancel )
    {
        using var logs = GrandOutput.Default.ShouldNotBeNull().CreateMemoryCollector( 200 );
        var (sp, s, init) = await StartAsync( "Overridden", c =>
        {
            c["StrictConfigurationMode"] = "true";
            c["Defaults:Modeled:Size"] = "3";
            c["Defaults:Modeled:Color"] = "Red";
            c["Local:Modeled:Size"] = "5";
            c["Remotes:R:Modeled:Size"] = "6";
        }, cancel );
        await using( sp )
        {
            await init;
            var d = sp.GetRequiredService<ModeledFeatureDriver>();
            d.GetModel( s ).Size.ShouldBe( 5 );
            d.GetModel( s ).Color.ShouldBe( "Red", "The Color of the Defaults is read." );
            d.GetModel( s.Remotes.Single() ).Size.ShouldBe( 6 );
            var expected = "\"AppIdentity:Defaults:Modeled:Size\" is never read: every party below it overrides it, or no party below it has the feature 'Modeled'.";
            var texts = await CollectAsync( logs, expected );
            texts.ShouldContain( expected );
            texts.ShouldNotContain( t => t.Contains( "AppIdentity:Defaults:Modeled:Color" ) );
        }
    }

    [Test]
    [CancelAfter( 5000 )]
    public async Task a_value_of_a_Defaults_that_only_the_instances_of_an_Opened_template_read_is_not_reported_Async( CancellationToken cancel )
    {
        // Without the template: the "Defaults" value is overridden by the only party, it is never read.
        using( var logs = GrandOutput.Default.ShouldNotBeNull().CreateMemoryCollector( 200 ) )
        {
            var (sp, s, init) = await StartAsync( "WithoutTemplate", c =>
            {
                c["Defaults:Modeled:Size"] = "3";
                c["Local:Modeled:Size"] = "5";
            }, cancel );
            await using( sp )
            {
                await init;
                var texts = await CollectAsync( logs, "\"AppIdentity:Defaults:Modeled:Size\" is never read" );
                texts.ShouldContain( t => t.Contains( "\"AppIdentity:Defaults:Modeled:Size\" is never read" ) );
            }
        }
        // With an Opened template without configured instances: its probe instance reads it, as its instances will.
        using( var logs = GrandOutput.Default.ShouldNotBeNull().CreateMemoryCollector( 200 ) )
        {
            var (sp, s, init) = await StartAsync( "WithTemplate", c =>
            {
                c["StrictConfigurationMode"] = "true";
                c["Defaults:Modeled:Size"] = "3";
                c["Local:Modeled:Size"] = "5";
                c["Remotes:Worker-{Index}:InstanceCount"] = "0";
                c["Remotes:Worker-{Index}:MaxInstanceCount"] = "2";
                c["Remotes:Worker-{Index}:Modeled"] = "true";
            }, cancel );
            await using( sp )
            {
                await init;
                s.Remotes.ShouldBeEmpty();
                var texts = await CollectAllAsync( logs );
                texts.ShouldNotContain( t => t.Contains( "AppIdentity:Defaults:Modeled" ) );
                // A dynamic instance reads it.
                var w1 = (await s.TryAddTemplateInstanceAsync( TestHelper.Monitor, "DefaultsReport/$Worker-1/#Dev" )).ShouldNotBeNull();
                sp.GetRequiredService<ModeledFeatureDriver>().GetModel( w1 ).Size.ShouldBe( 3 );
            }
        }
    }
}
