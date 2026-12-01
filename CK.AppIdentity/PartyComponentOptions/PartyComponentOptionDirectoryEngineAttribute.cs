using CK.Core;
using System;

namespace CK.AppIdentity;

/// <summary>
/// Binds <see cref="PartyComponentOptionDirectory"/> to its engine: its implementation
/// (CK.Setup.PartyComponentOptionDirectoryEngineAttributeImpl in CK.AppIdentity.Engine) emits, in every App that contains
/// the decorated type, the code that creates the directory with the options of the party components of the App.
/// </summary>
[AttributeUsage( AttributeTargets.Class, AllowMultiple = false, Inherited = false )]
public sealed class PartyComponentOptionDirectoryEngineAttribute : EngineAttribute
{
    /// <summary>
    /// Initializes a new <see cref="PartyComponentOptionDirectoryEngineAttribute"/>.
    /// </summary>
    public PartyComponentOptionDirectoryEngineAttribute()
        : base( "CK.Setup.PartyComponentOptionDirectoryEngineAttributeImpl, CK.AppIdentity.Engine" )
    {
    }
}
