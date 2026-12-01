using CK.Core;
using System;

namespace CK.AppIdentity;

/// <summary>
/// Binds <see cref="PartyComponentDirectory"/> to its engine: its implementation
/// (CK.Setup.PartyComponentDirectoryEngineAttributeImpl in CK.AppIdentity.Engine) emits, in every App that contains the
/// decorated type, the code that creates the directory with the party components of the App.
/// </summary>
[AttributeUsage( AttributeTargets.Class, AllowMultiple = false, Inherited = false )]
public sealed class PartyComponentDirectoryEngineAttribute : EngineAttribute
{
    /// <summary>
    /// Initializes a new <see cref="PartyComponentDirectoryEngineAttribute"/>.
    /// </summary>
    public PartyComponentDirectoryEngineAttribute()
        : base( "CK.Setup.PartyComponentDirectoryEngineAttributeImpl, CK.AppIdentity.Engine" )
    {
    }
}
