using CK.Core;
using System;

namespace CK.AppIdentity;

/// <summary>
/// Declares a client feature (a concrete <see cref="IPartyClientFeature"/> (the <see cref="ClientFeature"/> base class)): its name is its key in the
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
    /// Gets or sets the space of the feature: the space kind (an interface that extends <see cref="ISpaceKindAttribute"/>)
    /// of the types that interest a client that has this feature (<c>Space = typeof( ITypeScriptSpaceKindAttribute )</c>:
    /// the TypeScript packages and groups). A client chooses its types in the spaces of its declared features: a type of
    /// the <c>"Types"</c> of a client must be in them (a type in several spaces needs all their features). A space kind
    /// covers the space kinds that it extends (the Angular space is in the TypeScript one).
    /// Null for a feature that has no types of its own (Cris, Hosting).
    /// </summary>
    public Type? Space { get; init; }

    /// <summary>
    /// The kind of the slots that hold the section of a client feature: "Client" (the keys of a client).
    /// </summary>
    string? IConfigurableTypeAttribute.ParentSectionKind => "Client";
}
