using CK.Core;
using Microsoft.Extensions.Configuration;
using System;
using static CK.Testing.MonitorTestHelper;

namespace CK.AppIdentity.Tests;

/// <summary>
/// Reads an "AppIdentity" configuration and resolves it (the names, the remotes, the tenant domains...), then creates its
/// store as the <see cref="ApplicationIdentityService"/> does.
/// </summary>
static class TestConfiguration
{
    /// <summary>
    /// Reads the configuration: throws if it can't be read (the model reading errors).
    /// </summary>
    public static AppIdentityConfiguration Create( Action<MutableConfigurationSection> configuration )
    {
        var c = AppIdentityConfiguration.Create( TestHelper.Monitor, configuration );
        Throw.CheckState( "Invalid AppIdentity model (see the logs).", c != null );
        return c;
    }

    /// <summary>
    /// Reads and resolves the configuration and creates its store: null if it can't be read or resolved, or if the store
    /// can't be created.
    /// </summary>
    public static AppIdentityResolution? Resolve( Action<MutableConfigurationSection> configuration, HostDefaults? defaults = null )
    {
        var c = AppIdentityConfiguration.Create( TestHelper.Monitor, configuration );
        if( c == null ) return null;
        return Resolve( c, defaults );
    }

    /// <summary>
    /// Resolves the configuration and creates its store: null if it can't be resolved or if the store can't be created.
    /// </summary>
    public static AppIdentityResolution? Resolve( AppIdentityConfiguration c, HostDefaults? defaults = null )
    {
        var r = AppIdentityResolution.Resolve( TestHelper.Monitor, c, AppIdentityModels.ByReflection, defaults ?? HostDefaults.None );
        return r != null && ApplicationIdentityService.CreateStore( TestHelper.Monitor, r ) != null ? r : null;
    }
}
