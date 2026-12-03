using CK.Core;
using CK.Testing;
using NUnit.Framework;
using Shouldly;
using System.Threading.Tasks;
using static CK.Testing.MonitorTestHelper;

namespace CK.AppIdentity.Engine.Tests;

/// <summary>
/// The <see cref="ICKomposableMap.EnvironmentName"/> of an App is the environment of the full name of its party burnt by a
/// deployment build. A development build (nothing is burnt, or "#Dev") keeps the default environment of the host.
/// </summary>
[TestFixture]
public class HostEnvironmentTests
{
    [TestCase( null, null )]
    [TestCase( "Sample/$Front/#Dev", null )]
    [TestCase( "Sample/$Front", null )]
    [TestCase( "Sample/$Front/#Production", "Production" )]
    [TestCase( "Sample/Auth3/$Worker-{Name}/#Staging", "Staging" )]
    public async Task the_environment_of_the_host_is_the_one_of_its_burnt_party_Async( string? fullName, string? expected )
    {
        var configuration = TestHelper.CreateDefaultEngineConfiguration();
        configuration.FirstBinPath.Types.Add( typeof( ApplicationIdentityService ), typeof( AppIdentityConfiguration ) );
        if( fullName != null ) configuration.FirstBinPath.CompiledValues["AppIdentity:FullName"] = fullName;
        var map = (await configuration.RunSuccessfullyAsync()).LoadMap();
        map.EnvironmentName.ShouldBe( expected );
    }
}
