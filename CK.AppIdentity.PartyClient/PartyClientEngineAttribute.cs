using CK.Core;
using System;

namespace CK.AppIdentity;

/// <summary>
/// Binds <see cref="PartyClientFeatureDriver"/> to its engine: its implementation (CK.Setup.PartyClientEngineAttributeImpl
/// in CK.AppIdentity.PartyClient.Engine) checks, in every App that contains the decorated type, the clients that the root
/// party of the App declares: the types drive.
/// </summary>
[AttributeUsage( AttributeTargets.Class, AllowMultiple = false, Inherited = false )]
public sealed class PartyClientEngineAttribute : EngineAttribute
{
    /// <summary>
    /// Initializes a new <see cref="PartyClientEngineAttribute"/>.
    /// </summary>
    public PartyClientEngineAttribute()
        : base( "CK.Setup.PartyClientEngineAttributeImpl, CK.AppIdentity.PartyClient.Engine" )
    {
    }
}
