using CK.AppIdentity.Engine.Tests.Fake;
using CK.Core;
using CK.Setup;
using CK.Testing;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Shouldly;
using System.Threading.Tasks;
using static CK.Testing.MonitorTestHelper;

namespace CK.AppIdentity.Engine.Tests.Fake
{
    // A party feature that requires another one (FakeMail): "only with it", checked, never implied.
    [PartyFeature( "FakeAudit" ), Requires<FakeMailFeatureDriver>]
    public sealed class FakeAuditFeatureDriver : ApplicationIdentityFeatureDriver
    {
        public FakeAuditFeatureDriver( ApplicationIdentityService s ) : base( s ) { }

        protected override Task<bool> SetupAsync( FeatureLifetimeContext context ) => Task.FromResult( true );

        protected override Task<bool> SetupDynamicRemoteAsync( FeatureLifetimeContext context, IOwnedParty party ) => Task.FromResult( true );

        protected override Task TeardownDynamicRemoteAsync( FeatureLifetimeContext context, IOwnedParty party ) => Task.CompletedTask;

        protected override Task TeardownAsync( FeatureLifetimeContext context ) => Task.CompletedTask;
    }
}

namespace CK.AppIdentity.Engine.Tests
{
    /// <summary>
    /// The set of a local party is written with names only: its opt-out features that are not turned off, the opt-in ones
    /// that it (or one of its remotes) declares, the options of its features. The generated <see cref="PartyComponentDirectory"/>
    /// knows the members of each set (a local party, a client): a component that is not a member doesn't apply.
    /// </summary>
    [TestFixture]
    public class TypeSetMembershipTests
    {
        static EngineConfiguration CreateConfiguration()
        {
            var configuration = TestHelper.CreateDefaultEngineConfiguration();
            configuration.GeneratedAssemblyName = EngineConfiguration.GeneratedAssemblyNamePrefix + System.DateTime.UtcNow.ToString( ".yMMdHHmsfffff" );
            configuration.FirstBinPath.Types.Add( typeof( PartyComponentOptionDirectory ),
                                                  typeof( PartyComponentDirectory ),
                                                  typeof( ApplicationIdentityService ), typeof( AppIdentityConfiguration ),
                                                  typeof( PartyClientFeatureDriver ),
                                                  typeof( FakePartyFeatureDriver ),
                                                  typeof( MainOption ),
                                                  typeof( FakeMailFeatureDriver ),
                                                  typeof( FakeAuditFeatureDriver ),
                                                  typeof( FakeClientFeatureDriver ),
                                                  typeof( FakeClientFeature ),
                                                  typeof( BuildClientFeature ),
                                                  typeof( BuildClientFeatureDriver ) );
            // The client "A" is restricted to Build (the sets of the clients are named sets of the App until they get their
            // own design).
            var client = new TypeSetConfiguration( "A" );
            client.Types.Add( typeof( BuildClientFeature ) );
            configuration.FirstBinPath.AddTypeSet( client );
            return configuration;
        }

        // The engine runs with the configuration of its AppContext (the "ckonf.jsonc" of a Builder): the App declares its party.
        static async Task<(EngineResult? Result, string[] Texts)> RunAsync( string ckonf, EngineConfiguration? configuration = null )
        {
            configuration ??= CreateConfiguration();
            var appContext = ImmutableConfigurationSection.CreateFromJson( "ckonf", ckonf );
            using( TestHelper.Monitor.CollectTexts( out var texts ) )
            {
                var r = await configuration.RunAsync( TestHelper.Monitor, appContextConfiguration: appContext );
                return (r, texts.ToArray());
            }
        }

        static async Task<string[]> FailAsync( string ckonf )
        {
            var (r, texts) = await RunAsync( ckonf );
            r.ShouldNotBeNull().Status.ShouldBe( RunStatus.Failed );
            return texts;
        }

        static async Task<PartyComponentDirectory> GetDirectoryAsync( string ckonf, string fullName )
        {
            var (r, _) = await RunAsync( ckonf );
            r.ShouldNotBeNull().Status.ShouldNotBe( RunStatus.Failed );
            var services = r.LoadMap().CreateAutomaticServices( startupServices: TestStartup.Create( c => c["FullName"] = fullName ) );
            return services.Services.GetRequiredService<PartyComponentDirectory>();
        }

        [Test]
        public async Task the_set_of_a_local_party_is_written_with_names_Async()
        {
            var d = await GetDirectoryAsync( """{ "App": { "AppIdentity": { "FullName": "Test/$Party", "Local": { "FakeParty": { "Main": true }, "PartyClient": { "A": { "Build": true } } } } } }""",
                                             "Test/$Party" );
            d.HasTypeSet( "$party" ).ShouldBeTrue( "Case insensitive." );
            d.IsMember( "$Party", typeof( FakePartyFeatureDriver ) ).ShouldBeTrue( "Declared." );
            d.IsMember( "$Party", typeof( PartyClientFeatureDriver ) ).ShouldBeTrue( "Opt-out." );
            d.IsMember( "$Party", typeof( FakeMailFeatureDriver ) ).ShouldBeFalse( "Opt-in and not declared." );
            d.IsMember( "$Party", typeof( FakeClientFeature ) ).ShouldBeTrue( "A client feature: the set of its client decides." );
            d.IsMember( "A", typeof( BuildClientFeature ) ).ShouldBeTrue();
            d.IsMember( "A", typeof( FakeClientFeature ) ).ShouldBeFalse( "Not rooted in the restricted set of the client." );
            d.IsMember( "Unknown", typeof( FakeClientFeature ) ).ShouldBeTrue( "Without a set, all the components apply." );
        }

        [Test]
        public async Task false_removes_an_opt_out_feature_from_the_local_party_and_from_its_remotes_Async()
        {
            var d = await GetDirectoryAsync( """{ "App": { "AppIdentity": { "FullName": "Test/$Party", "Local": { "PartyClient": false } } } }""", "Test/$Party" );
            d.IsMember( "$Party", typeof( PartyClientFeatureDriver ) ).ShouldBeFalse();

            // A "false" that reaches the local party through the "Defaults" above it is read at build time too.
            d = await GetDirectoryAsync( """{ "App": { "AppIdentity": { "FullName": "Test/$Party", "Defaults": { "PartyClient": false }, "Local": {} } } }""", "Test/$Party" );
            d.IsMember( "$Party", typeof( PartyClientFeatureDriver ) ).ShouldBeFalse();
        }

        [Test]
        public async Task an_opt_in_feature_that_a_remote_declares_is_a_member_of_the_set_of_its_local_party_Async()
        {
            var d = await GetDirectoryAsync( """{ "App": { "AppIdentity": { "FullName": "Test/$Party", "Remotes": { "Other": { "FakeMail": true } } } } }""", "Test/$Party" );
            d.IsMember( "$Party", typeof( FakeMailFeatureDriver ) ).ShouldBeTrue();

            // A remote template declares for the remotes to come: an Opened one without any configured instance too.
            d = await GetDirectoryAsync( """{ "App": { "AppIdentity": { "FullName": "Test/$Party", "Remotes": { "Worker-{Name}": { "MaxInstanceCount": 3, "FakeMail": true } } } } }""", "Test/$Party" );
            d.IsMember( "$Party", typeof( FakeMailFeatureDriver ) ).ShouldBeTrue();

            // Turned off by the local party: the remote can't use it.
            var texts = await FailAsync( """{ "App": { "AppIdentity": { "FullName": "Test/$Party", "Local": { "FakeMail": false }, "Remotes": { "Other": { "FakeMail": true } } } } }""" );
            texts.ShouldContain( t => t.Contains( ":Remotes:Other:FakeMail\": the feature 'FakeMail'" ) && t.Contains( "is not a member of the type set of the party '$Party'" ) );
        }

        [Test]
        public async Task a_feature_that_requires_another_one_is_checked_not_implied_Async()
        {
            var texts = await FailAsync( """{ "App": { "AppIdentity": { "FullName": "Test/$Party", "Local": { "FakeAudit": true } } } }""" );
            texts.ShouldContain( t => t.Contains( "'FakeAuditFeatureDriver' of the party '$Party' requires 'FakeMailFeatureDriver' that the party '$Party' doesn't have." ) );

            var (r, _) = await RunAsync( """{ "App": { "AppIdentity": { "FullName": "Test/$Party", "Local": { "FakeAudit": true, "FakeMail": true } } } }""" );
            r.ShouldNotBeNull().Status.ShouldNotBe( RunStatus.Failed );
        }

        [Test]
        public async Task the_scope_of_a_remote_is_checked_Async()
        {
            // The remote has FakeAudit: it must have FakeMail, the one of its local party is not its own.
            var texts = await FailAsync( """{ "App": { "AppIdentity": { "FullName": "Test/$Party", "Local": { "FakeMail": true }, "Remotes": { "Other": { "FakeAudit": true } } } } }""" );
            texts.ShouldContain( t => t.Contains( "'FakeAuditFeatureDriver' of the remote '$Other' of the party '$Party' requires 'FakeMailFeatureDriver' that the remote '$Other' of the party '$Party' doesn't have." ) );

            var (r, _) = await RunAsync( """{ "App": { "AppIdentity": { "FullName": "Test/$Party", "Remotes": { "Other": { "FakeAudit": true, "FakeMail": true } } } } }""" );
            r.ShouldNotBeNull().Status.ShouldNotBe( RunStatus.Failed );

            // The options of the features of a remote require the features of the remote (as the run time selects them):
            // Notify (an option of FakeParty) requires FakeMail.
            var withNotify = CreateConfiguration();
            withNotify.FirstBinPath.Types.Add( typeof( NotifyOption ) );
            (r, texts) = await RunAsync( """{ "App": { "AppIdentity": { "FullName": "Test/$Party", "Local": { "FakeMail": true }, "Remotes": { "Other": { "FakeParty": { "Notify": true } } } } } }""", withNotify );
            r.ShouldNotBeNull().Status.ShouldBe( RunStatus.Failed );
            texts.ShouldContain( t => t.Contains( ":Remotes:Other:FakeParty:Notify\": the option 'Notify' requires the party feature 'FakeMail' that is not active in the remote '$Other' of the party '$Party'." ) );
            withNotify = CreateConfiguration();
            withNotify.FirstBinPath.Types.Add( typeof( NotifyOption ) );
            (r, _) = await RunAsync( """{ "App": { "AppIdentity": { "FullName": "Test/$Party", "Remotes": { "Other": { "FakeMail": true, "FakeParty": { "Notify": true } } } } } }""", withNotify );
            r.ShouldNotBeNull().Status.ShouldNotBe( RunStatus.Failed );
        }

        // All the requirements of an option are checked by the build: its siblings, the options of other features, the
        // features of its client.
        [TestCase( """{ "FakeParty": { "Compression": true } }""", "the option 'Compression' requires the option 'Main' that is not active in the party '$Party'." )]
        [TestCase( """{ "FakeParty": { "Compression": true, "Main": true } }""", null )]
        [TestCase( """{ "FakeMail": { "Signed": true }, "FakeParty": true }""", "the option 'Signed' requires the option 'Main' of the party feature 'FakeParty' that is not active in the party '$Party'." )]
        [TestCase( """{ "FakeMail": { "Signed": true } }""", "the option 'Signed' requires the option 'Main' of the party feature 'FakeParty' that is not active in the party '$Party'." )]
        [TestCase( """{ "FakeMail": { "Signed": true }, "FakeParty": { "Main": { "Level": 2 } } }""", null )]
        [TestCase( """{ "PartyClient": { "B": { "Build": { "Window": true } } } }""", "the option 'Window' requires the client feature 'Serve' that is not active in the client 'B'." )]
        [TestCase( """{ "PartyClient": { "B": { "Build": true, "Serve": { "Desk": true } } }, "FakeParty": { "Main": true } }""", "the option 'Desk' requires the option 'Window' of the client feature 'Build' that is not active in the client 'B'." )]
        [TestCase( """{ "PartyClient": { "B": { "Build": { "Window": true }, "Serve": { "Desk": true } } } }""", "the option 'Desk' requires the option 'Main' of the party feature 'FakeParty' that is not active in the client 'B'." )]
        [TestCase( """{ "PartyClient": { "B": { "Build": { "Window": true }, "Serve": { "Desk": true } } }, "FakeParty": { "Main": true } }""", null )]
        public async Task the_requirements_of_an_option_are_checked_Async( string local, string? error )
        {
            var configuration = CreateConfiguration();
            configuration.FirstBinPath.Types.Add( typeof( CompressionOption ),
                                                  typeof( FakeService ),
                                                  typeof( SignedOption ),
                                                  typeof( ServeClientFeature ),
                                                  typeof( ServeClientFeatureDriver ),
                                                  typeof( WindowOption ),
                                                  typeof( DeskOption ) );
            var (r, texts) = await RunAsync( $$"""{ "App": { "AppIdentity": { "FullName": "Test/$Party", "Local": {{local}} } } }""", configuration );
            if( error == null )
            {
                r.ShouldNotBeNull().Status.ShouldNotBe( RunStatus.Failed );
            }
            else
            {
                r.ShouldNotBeNull().Status.ShouldBe( RunStatus.Failed );
                texts.ShouldContain( t => t.Contains( error ) );
            }
        }

        [Test]
        public async Task an_invalid_requirement_between_options_is_an_error_Async()
        {
            const string ckonf = """{ "App": { "AppIdentity": { "FullName": "Test/$Party" } } }""";
            var configuration = CreateConfiguration();
            configuration.FirstBinPath.Types.Add( typeof( Bad.CycleAOption ), typeof( Bad.CycleBOption ) );
            var (r, texts) = await RunAsync( ckonf, configuration );
            r.ShouldNotBeNull().Status.ShouldBe( RunStatus.Failed );
            texts.ShouldContain( t => t.Contains( "CycleAOption' requires '" ) && t.EndsWith( "a cycle." ) );

            configuration = CreateConfiguration();
            configuration.FirstBinPath.Types.Add( typeof( Bad.OutOfScopeOption ), typeof( CachingOption ) );
            (r, texts) = await RunAsync( ckonf, configuration );
            r.ShouldNotBeNull().Status.ShouldBe( RunStatus.Failed );
            texts.ShouldContain( t => t.Contains( "OutOfScopeOption') requires '" ) && t.Contains( "or an option of a party feature only." ) );
        }

        [Test]
        public async Task the_keys_of_a_client_are_roots_of_its_set_unless_it_excludes_them_Async()
        {
            const string ckonf = """{ "App": { "AppIdentity": { "FullName": "Test/$Party", "Local": { "PartyClient": { "A": { "Build": true, "Fake": true } } } } } }""";
            // The declared keys of the client, as the PartyClientAppBuilderContributor reads them: roots of its set.
            static EngineConfiguration Declared( bool excludeFake )
            {
                var c = CreateConfiguration();
                var a = c.FirstBinPath.FindTypeSet( "A" ).ShouldNotBeNull();
                a.ReadDeclaredKeys( ImmutableConfigurationSection.CreateFromJson( "A", """{ "Build": true, "Fake": true }""" ), "Client" );
                if( excludeFake ) a.ExcludedTypes.Add( typeof( FakeClientFeature ) );
                return c;
            }
            var (ok, _) = await RunAsync( ckonf, Declared( excludeFake: false ) );
            ok.ShouldNotBeNull().Status.ShouldNotBe( RunStatus.Failed );

            var (r0, texts) = await RunAsync( ckonf, Declared( excludeFake: true ) );
            r0.ShouldNotBeNull().Status.ShouldBe( RunStatus.Failed );
            texts.ShouldContain( t => t.StartsWith( "\"ckonf:App:AppIdentity:Local:PartyClient:A:Fake\": the client feature 'CK.AppIdentity.Engine.Tests.Fake.FakeClientFeature' is not a member of the type set of the client 'A': it is excluded" ) );

            // false is fine: it doesn't use the feature.
            var (r, _) = await RunAsync( """{ "App": { "AppIdentity": { "FullName": "Test/$Party", "Local": { "PartyClient": { "A": { "Build": true, "Fake": false } } } } } }""" );
            r.ShouldNotBeNull().Status.ShouldNotBe( RunStatus.Failed );
        }

        [Test]
        public async Task a_client_cannot_have_the_name_of_a_local_party_Async()
        {
            var configuration = CreateConfiguration();
            configuration.FirstBinPath.AddTypeSet( new TypeSetConfiguration( "$Party" ) );
            var (r, texts) = await RunAsync( """{ "App": { "AppIdentity": { "FullName": "Test/$Party" } } }""", configuration );
            r.ShouldNotBeNull().Status.ShouldBe( RunStatus.Failed );
            texts.ShouldContain( "The client '$Party' has the name of a local party: a client and a party are distinct." );
        }

        [Test]
        public async Task the_instances_of_a_fleet_share_the_set_of_the_template_Async()
        {
            var ckonf = """{ "App": { "Instances": [ "Red", "Blue" ], "AppIdentity": { "FullName": "Test/$Host-{Name}", "Local": { "FakeParty": true } } } }""";
            var d = await GetDirectoryAsync( ckonf, "Test/$Host-Red" );
            d.HasTypeSet( "$Host-Red" ).ShouldBeTrue( "The set of the template." );
            d.IsMember( "$Host-Blue", typeof( FakePartyFeatureDriver ) ).ShouldBeTrue();
            d.IsMember( "$Host-Blue", typeof( FakeMailFeatureDriver ) ).ShouldBeFalse();
        }

        // The client "A" has no Types (it has every type): the scopes declared by the party are checked.
        static Task<(EngineResult? Result, string[] Texts)> RunScopesAsync( string ckonf )
        {
            var configuration = TestHelper.CreateDefaultEngineConfiguration();
            configuration.GeneratedAssemblyName = EngineConfiguration.GeneratedAssemblyNamePrefix + System.DateTime.UtcNow.ToString( ".yMMdHHmsfffff" );
            configuration.FirstBinPath.Types.Add( typeof( PartyComponentOptionDirectory ),
                                                  typeof( PartyComponentDirectory ),
                                                  typeof( ApplicationIdentityService ), typeof( AppIdentityConfiguration ),
                                                  typeof( PartyClientFeatureDriver ),
                                                  typeof( FakePartyFeatureDriver ),
                                                  typeof( BuildClientFeature ),
                                                  typeof( BuildClientFeatureDriver ),
                                                  typeof( OtherBuildClientFeature ),
                                                  typeof( OtherBuildClientFeatureDriver ),
                                                  typeof( NeedsBuildClientFeature ),
                                                  typeof( NeedsBuildClientFeatureDriver ),
                                                  typeof( NeedsFakeClientFeature ),
                                                  typeof( NeedsFakeClientFeatureDriver ) );
            configuration.FirstBinPath.AddTypeSet( new TypeSetConfiguration( "A" ) );
            return RunAsync( ckonf, configuration );
        }

        [Test]
        public async Task the_scopes_declared_by_the_party_are_checked_Async()
        {
            // The set of the client has both builds (they are members): declaring one of them is fine.
            (await RunScopesAsync( """{ "App": { "AppIdentity": { "FullName": "Test/$Host", "Local": { "PartyClient": { "A": { "Build": true } } } } } }""" ))
                .Result.ShouldNotBeNull().Status.ShouldNotBe( RunStatus.Failed );

            // Declaring both is ambiguous: IFakeBuild is single.
            var (r, texts) = await RunScopesAsync( """{ "App": { "AppIdentity": { "FullName": "Test/$Host", "Local": { "PartyClient": { "A": { "Build": true, "OtherBuild": true } } } } } }""" );
            r.ShouldNotBeNull().Status.ShouldBe( RunStatus.Failed );
            texts.ShouldContain( t => t.StartsWith( "the client 'A' has more than one 'IFakeBuild'" ) );

            // NeedsBuild requires a client feature: the client has it (Serve finds its IFakeBuild), unless it is turned off.
            (r, texts) = await RunScopesAsync( """{ "App": { "AppIdentity": { "FullName": "Test/$Host", "Local": { "PartyClient": { "A": { "NeedsBuild": true, "Serve": true } } } } } }""" );
            r!.Status.ShouldNotBe( RunStatus.Failed );
            (r, texts) = await RunScopesAsync( """{ "App": { "AppIdentity": { "FullName": "Test/$Host", "Local": { "PartyClient": { "A": { "NeedsBuild": true, "Build": false } } } } } }""" );
            r!.Status.ShouldBe( RunStatus.Failed );
            texts.ShouldContain( t => t.StartsWith( "'NeedsBuildClientFeature' of the client 'A' requires 'BuildClientFeature' that" ) );

            // NeedsFake requires the FakeParty feature of its party: the party must declare it.
            (r, texts) = await RunScopesAsync( """{ "App": { "AppIdentity": { "FullName": "Test/$Host", "Local": { "PartyClient": { "A": { "NeedsFake": true } } } } } }""" );
            r.ShouldNotBeNull().Status.ShouldBe( RunStatus.Failed );
            texts.ShouldContain( t => t.StartsWith( "'NeedsFakeClientFeature' of the client 'A' requires 'FakePartyFeatureDriver' that the client 'A' doesn't have." ) );
            (await RunScopesAsync( """{ "App": { "AppIdentity": { "FullName": "Test/$Host", "Local": { "FakeParty": true, "PartyClient": { "A": { "NeedsFake": true } } } } } }""" ))
                .Result.ShouldNotBeNull().Status.ShouldNotBe( RunStatus.Failed );
        }
    }
}
