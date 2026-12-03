using CK.Core;
using System;

namespace CK.AppIdentity;

/// <summary>
/// Binds <see cref="ApplicationIdentityService"/> to its engine: its implementation
/// (CK.Setup.ApplicationIdentityServiceEngineAttributeImpl in CK.AppIdentity.Engine) adds, in every App that contains the
/// decorated type, the call to <see cref="AppIdentityHost.InitializeCoreIdentity"/> to the generated
/// <see cref="ICKomposableMap.ConfigureHost"/>.
/// </summary>
[AttributeUsage( AttributeTargets.Class, AllowMultiple = false, Inherited = false )]
public sealed class ApplicationIdentityServiceEngineAttribute : EngineAttribute
{
    /// <summary>
    /// Initializes a new <see cref="ApplicationIdentityServiceEngineAttribute"/>.
    /// </summary>
    public ApplicationIdentityServiceEngineAttribute()
        : base( "CK.Setup.ApplicationIdentityServiceEngineAttributeImpl, CK.AppIdentity.Engine" )
    {
    }
}
