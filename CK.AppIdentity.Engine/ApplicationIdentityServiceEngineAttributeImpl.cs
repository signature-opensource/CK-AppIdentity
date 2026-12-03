using CK.AppIdentity;
using CK.Core;
using CK.Engine.ReaDI;
using CK.TypeCache;
using System.Linq;

namespace CK.Setup;

/// <summary>
/// The engine of <see cref="ApplicationIdentityService"/> (through its <see cref="ApplicationIdentityServiceEngineAttribute"/>):
/// in every App that contains it, the generated <see cref="ICKomposableMap.ConfigureHost"/> calls
/// <see cref="AppIdentityHost.InitializeCoreIdentity"/>: the <see cref="CoreApplicationIdentity"/> of the host is the
/// one of its party. The <see cref="ICKomposableMap.EnvironmentName"/> of a deployment build is the environment of its
/// party ("Sample/$Front/#Production" is "Production").
/// </summary>
[ReaDI]
public sealed class ApplicationIdentityServiceEngineAttributeImpl : EngineAttributeImpl<ICachedType, ApplicationIdentityServiceEngineAttribute>
{
    /// <summary>
    /// Adds the call to <see cref="AppIdentityHost.InitializeCoreIdentity"/> to the configuration of the host and, when
    /// the build burnt the "AppIdentity:FullName" of the party (a deployment build), sets the environment of the host to
    /// the one of the party, unless it is the development one ("#Dev": the host keeps its default environment).
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="app">The App.</param>
    /// <param name="compiled">The burnt values of the App.</param>
    /// <param name="host">The configuration of the host of the App.</param>
    [ReaDI]
    public void ConfigureHost( IActivityMonitor monitor, AppGenContext app, CompiledConfigurationBuilder compiled, HostConfigurationBuilder host )
    {
        if( app.IsUnifiedPure ) return;
        host.AddCall( monitor, typeof( AppIdentityHost ), nameof( AppIdentityHost.InitializeCoreIdentity ) );
        var environmentName = GetEnvironmentName( compiled );
        if( environmentName != null ) host.SetEnvironmentName( monitor, environmentName );
    }

    /// <summary>
    /// The environment of the burnt full name of the party, without its '#'. Null when nothing is burnt or for the
    /// development environment. The full name may be a template ("Sample/$Worker-{Name}/#Production"): it is not parsed
    /// as a full name, its last "#" part is the environment.
    /// </summary>
    internal static string? GetEnvironmentName( CompiledConfigurationBuilder compiled )
    {
        if( !compiled.Values.TryGetValue( "AppIdentity:FullName", out var fullName ) || fullName == null )
        {
            return null;
        }
        var environment = fullName.Split( '/' ).LastOrDefault( p => p.StartsWith( '#' ) );
        return environment == null || environment == CoreApplicationIdentity.DefaultEnvironmentName ? null : environment[1..];
    }
}
