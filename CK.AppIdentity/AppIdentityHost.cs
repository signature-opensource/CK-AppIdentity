using CK.Core;
using Microsoft.Extensions.Hosting;
using System;
using System.Linq;

namespace CK.AppIdentity;

/// <summary>
/// The host side of the application identity: the generated <see cref="ICKomposableMap.ConfigureHost"/> calls
/// <see cref="InitializeCoreIdentity"/> (the engine of <see cref="ApplicationIdentityService"/> adds the call).
/// </summary>
public static class AppIdentityHost
{
    /// <summary>
    /// Initializes the <see cref="CoreApplicationIdentity"/> from the configured <see cref="AppIdentityConfiguration"/>
    /// (the <c>"AppIdentity"</c> configurable singleton that the generated code registers in the services of the builder):
    /// the names of the application are resolved with the defaults of the host (its application and environment names).
    /// Nothing is registered: the <see cref="ApplicationIdentityService"/> receives the configured singleton.
    /// <para>
    /// The context descriptor is the path of the application (the first command line argument): never the whole command
    /// line, whose arguments may carry secrets (the descriptor is logged and exported with the logs). It describes the
    /// running context, not the running instance (that is <see cref="CoreApplicationIdentity.InstanceId"/>): it is stable
    /// across restarts.
    /// </para>
    /// The logs go to the monitor of the builder (<c>GetBuilderMonitor()</c> of CK.Monitoring.Hosting).
    /// </summary>
    /// <param name="builder">The builder of the host.</param>
    public static void InitializeCoreIdentity( IHostApplicationBuilder builder )
    {
        Throw.CheckNotNullArgument( builder );
        var monitor = builder.GetBuilderMonitor();
        var config = builder.Services.LastOrDefault( d => d.ServiceType == typeof( AppIdentityConfiguration ) )?.ImplementationInstance as AppIdentityConfiguration;
        if( config == null )
        {
            monitor.Warn( $"No configured {AppIdentityResolution.SectionName} singleton: CoreApplicationIdentity is not initialized from it." );
            return;
        }
        if( !AppIdentityResolution.TryResolveNames( monitor, config, HostDefaults.FromHost( builder.Environment ), out var names ) )
        {
            monitor.Error( $"Invalid names in the {AppIdentityResolution.SectionName} configuration: CoreApplicationIdentity is not initialized from it." );
            return;
        }
        // The default ContextDescriptor identifies the process without its arguments (they may carry secrets).
        var contextDescriptor = Environment.GetCommandLineArgs()[0];
        if( CoreApplicationIdentity.TryConfigure( identity =>
        {
            identity.DomainName = names.DomainName;
            identity.PartyName = names.PartyName;
            identity.EnvironmentName = names.EnvironmentName;
            identity.ContextDescriptor = contextDescriptor;
        } ) )
        {
            CoreApplicationIdentity.Initialize();
            monitor.Trace( $"CoreApplicationIdentity initialized: '{CoreApplicationIdentity.Instance.FullName}' (ContextDescriptor: '{contextDescriptor}')." );
        }
        else
        {
            monitor.Warn( $"Unable to configure CoreApplicationIdentity since it is already initialized: '{CoreApplicationIdentity.Instance.FullName}'." );
        }
    }
}
