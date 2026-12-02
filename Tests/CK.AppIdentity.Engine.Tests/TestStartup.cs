using CK.Core;
using Microsoft.Extensions.Configuration;
using System;
using System.Collections.Generic;

namespace CK.AppIdentity.Engine.Tests;

/// <summary>
/// The <see cref="AppIdentityConfiguration"/> is a configurable singleton (the "AppIdentity" section): the generated code
/// reads it from the configuration of the host, given to the startup services. The maps of these tests register its type.
/// </summary>
static class TestStartup
{
    /// <summary>
    /// The startup services of a host whose "AppIdentity" section is set up by a callback.
    /// </summary>
    public static SimpleServiceContainer Create( Action<MutableConfigurationSection> configure )
    {
        var c = new MutableConfigurationSection( "AppIdentity" );
        configure( c );
        return Create( c.AsEnumerable() );
    }

    /// <summary>
    /// The startup services of a host whose configuration has these keys (the configuration of a host: a key can have a
    /// value and children).
    /// </summary>
    public static SimpleServiceContainer Create( IEnumerable<KeyValuePair<string, string?>> keys )
    {
        var startup = new SimpleServiceContainer();
        startup.Add( typeof( IConfiguration ), new ConfigurationBuilder().AddInMemoryCollection( keys ).Build() );
        return startup;
    }
}
