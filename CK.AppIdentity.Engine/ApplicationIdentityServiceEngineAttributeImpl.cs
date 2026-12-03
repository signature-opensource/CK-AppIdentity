using CK.AppIdentity;
using CK.Core;
using CK.Engine.ReaDI;
using CK.TypeCache;

namespace CK.Setup;

/// <summary>
/// The engine of <see cref="ApplicationIdentityService"/> (through its <see cref="ApplicationIdentityServiceEngineAttribute"/>):
/// in every App that contains it, the generated <see cref="ICKomposableMap.ConfigureHost"/> calls
/// <see cref="AppIdentityHost.InitializeCoreIdentity"/>: the <see cref="CoreApplicationIdentity"/> of the host is the
/// one of its party.
/// </summary>
[ReaDI]
public sealed class ApplicationIdentityServiceEngineAttributeImpl : EngineAttributeImpl<ICachedType, ApplicationIdentityServiceEngineAttribute>
{
    /// <summary>
    /// Adds the call to <see cref="AppIdentityHost.InitializeCoreIdentity"/> to the configuration of the host.
    /// </summary>
    /// <param name="monitor">The monitor to use.</param>
    /// <param name="app">The App.</param>
    /// <param name="host">The configuration of the host of the App.</param>
    [ReaDI]
    public void ConfigureHost( IActivityMonitor monitor, AppGenContext app, HostConfigurationBuilder host )
    {
        if( app.IsUnifiedPure ) return;
        host.AddCall( monitor, typeof( AppIdentityHost ), nameof( AppIdentityHost.InitializeCoreIdentity ) );
    }
}
