using CK.AppIdentity;
using CK.Core;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Linq;

namespace Microsoft.Extensions.Hosting;

/// <summary>
/// Adds extension methods on the <see cref="HostApplicationBuilder"/> of a host.
/// </summary>
public static class CKAppIdentityHostApplicationBuilderExtensions
{
    /// <summary>
    /// Initializes the <see cref="CoreApplicationIdentity"/> from the configured <see cref="AppIdentityConfiguration"/>
    /// (the <c>"AppIdentity"</c> configurable singleton that the generated code registers) when the host applies its
    /// auto-configures (<see cref="HostApplicationBuilderMonitoringExtensions.ApplyAutoConfigure"/>): the names of the
    /// application are resolved with the defaults of the host (its application and environment names). Nothing else
    /// is registered: the <see cref="ApplicationIdentityService"/> receives the configured singleton.
    /// <para>
    /// This can called multiple times: the last <paramref name="contextDescriptor"/> wins.
    /// </para>
    /// </summary>
    /// <param name="builder">The builder of the host.</param>
    /// <param name="contextDescriptor">
    /// Defaults to the path of the application (the first command line argument): never the whole command line, whose
    /// arguments may carry secrets (the descriptor is logged and exported with the logs). It describes the running context,
    /// not the running instance (that is <see cref="CoreApplicationIdentity.InstanceId"/>): it is stable across restarts.
    /// </param>
    /// <returns>This builder.</returns>
    public static HostApplicationBuilder AddApplicationIdentityServiceConfiguration( this HostApplicationBuilder builder, string? contextDescriptor = null )
    {
        // The default ContextDescriptor identifies the process without its arguments (they may carry secrets).
        contextDescriptor ??= Environment.GetCommandLineArgs()[0];

        var uniqueKey = typeof( AppIdentityConfiguration );
        var properties = ((IHostApplicationBuilder)builder).Properties;
        if( properties.TryGetValue( uniqueKey, out var existingCtx ) )
        {
            // Useless if CoreApplicationIdentity is already initialized.
            if( !CoreApplicationIdentity.IsInitialized )
            {
                var exists = (string)existingCtx;
                if( exists != contextDescriptor )
                {
                    builder.GetBuilderMonitor().Info( $"Change identity ContextDescriptor from '{exists}' to '{contextDescriptor}'." );
                }
                properties[uniqueKey] = contextDescriptor;
            }
            return builder;
        }
        properties.Add( uniqueKey, contextDescriptor );
        builder.AddAutoConfigure( DoConfigure );
        return builder;

        static void DoConfigure( IActivityMonitor monitor, HostApplicationBuilder builder )
        {
            // The configured singleton (registered by the generated code, it runs before the auto-configures).
            var config = builder.Services.LastOrDefault( d => d.ServiceType == typeof( AppIdentityConfiguration ) )?.ImplementationInstance as AppIdentityConfiguration;
            if( config == null )
            {
                monitor.Warn( $"No configured {AppIdentityResolution.SectionName} singleton: CoreApplicationIdentity is not initialized from it." );
                return;
            }
            if( !AppIdentityResolution.TryResolveNames( monitor, config, CK.AppIdentity.HostDefaults.FromHost( builder.Environment ), out var names ) )
            {
                monitor.Error( $"Invalid names in the {AppIdentityResolution.SectionName} configuration: CoreApplicationIdentity is not initialized from it." );
                return;
            }
            string contextDescriptor = (string)((IHostApplicationBuilder)builder).Properties[typeof( AppIdentityConfiguration )];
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
}
