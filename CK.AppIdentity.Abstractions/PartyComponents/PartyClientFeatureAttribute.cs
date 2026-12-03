using CK.Core;
using System;

namespace CK.AppIdentity;

/// <summary>
/// Declares a client feature (a concrete <see cref="IPartyClientFeature"/> (the <c>ClientFeature</c> base class of CK.AppIdentity.PartyClient)): its name is its key in the
/// "Local:PartyClient:{Name}" section of its client (<c>[PartyClientFeature( "NgApp" )]</c>). A client feature is always
/// opt-in: a client has it only when it declares it (<c>"NgApp": true</c> or its section).
/// The engine reads it (see <c>PartyComponentInfo.FeatureName</c> of CK.AppIdentity.Engine). It is not inherited: each client feature
/// declares its own name.
/// </summary>
[AttributeUsage( AttributeTargets.Class, AllowMultiple = false, Inherited = false )]
public sealed class PartyClientFeatureAttribute : Attribute, IConfigurablePackageAttribute
{
    /// <summary>
    /// Initializes a new <see cref="PartyClientFeatureAttribute"/>.
    /// </summary>
    /// <param name="name">The configuration name of the client feature.</param>
    public PartyClientFeatureAttribute( string name )
    {
        Name = name;
    }

    /// <inheritdoc />
    public string Name { get; }

    /// <summary>
    /// The kind of the slots that hold the section of a client feature: "Client" (the keys of a client).
    /// </summary>
    string? IConfigurableTypeAttribute.ParentSectionKind => "Client";
}
