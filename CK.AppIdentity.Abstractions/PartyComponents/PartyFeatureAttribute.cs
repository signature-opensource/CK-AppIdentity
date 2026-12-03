using CK.Core;
using System;

namespace CK.AppIdentity;

/// <summary>
/// The side of an asymmetric feature (see <see cref="PartyFeatureAttribute"/>).
/// </summary>
public enum FeatureSide
{
    /// <summary>
    /// A symmetric feature.
    /// </summary>
    None,

    /// <summary>
    /// The Local side: a local party that declares the feature <b>is</b> the feature.
    /// </summary>
    Local,

    /// <summary>
    /// The Remote side: a local party relays the feature to the remote that is the feature.
    /// </summary>
    Remote
}

/// <summary>
/// Declares the feature of a feature driver (a concrete <c>ApplicationIdentityFeatureDriver</c> of CK.AppIdentity): its name and
/// whether it is opt-out. It is not inherited: each driver declares its own feature.
/// <list type="bullet">
///   <item>
///   <c>[PartyFeature( "HttpEndpoint" )]</c>: an opt-in feature, a party has it only when it declares it;
///   <c>[PartyFeature( "KeyManagement", OptOut = true )]</c>: an opt-out feature, a party has it unless it turns it off
///   (<c>"KeyManagement": false</c>).
///   </item>
///   <item>
///   <c>[PartyFeature( "AuthCenter", Side = FeatureSide.Local )]</c> and
///   <c>[PartyFeature( "AuthCenter", Side = FeatureSide.Remote )]</c>: the two drivers of an
///   asymmetric feature. The Local side is declared by "AuthCenter", the Remote side by "AuthCenterRemote" (their
///   configuration names, see <see cref="IConfigurableTypeAttribute.Name"/>); they agree on <see cref="OptOut"/>.
///   </item>
///   <item>
///   <c>[PartyFeature( "HttpEndpoint", LocalOnly = true )]</c>: a feature of the local parties only (the root party and the
///   tenant domains), never of a remote.
///   </item>
/// </list>
/// The engine reads it (the feature names, opt-in or opt-out, the sides): the drivers get them from the
/// <c>PartyComponentDirectory</c> (CK.AppIdentity).
/// </summary>
[AttributeUsage( AttributeTargets.Class, AllowMultiple = false, Inherited = false )]
public sealed class PartyFeatureAttribute : Attribute, IConfigurablePackageAttribute
{
    /// <summary>
    /// Initializes a new attribute.
    /// </summary>
    /// <param name="featureName">The feature name.</param>
    public PartyFeatureAttribute( string featureName )
    {
        FeatureName = featureName;
    }

    /// <summary>
    /// Gets the feature name. The configuration name of the Remote side of an asymmetric feature is this name followed
    /// by "Remote" (see <see cref="IConfigurableTypeAttribute.Name"/>).
    /// </summary>
    public string FeatureName { get; }

    /// <summary>
    /// Gets or sets the side of an asymmetric feature.
    /// </summary>
    public FeatureSide Side { get; init; }

    /// <summary>
    /// Gets or sets whether the feature is opt-out: a party has it unless it turns it off (<c>"Name": false</c>).
    /// Defaults to false: an opt-in feature, that a party has only when it declares it (<c>"Name": true</c> or its
    /// section).
    /// </summary>
    public bool OptOut { get; init; }

    /// <summary>
    /// Gets or sets whether this symmetric feature is a feature of the local parties only (the root party and the tenant
    /// domains): a remote never has it. Its key in the own keys of a remote is an error (unless it is false); a
    /// <c>"Defaults"</c> that declares it gives it to the local parties below it only. Defaults to false: a symmetric
    /// feature is a feature of every party. Only a symmetric feature (<see cref="Side"/> is <see cref="FeatureSide.None"/>)
    /// can be local only.
    /// </summary>
    public bool LocalOnly { get; init; }

    string IConfigurableTypeAttribute.Name => Side == FeatureSide.Remote ? FeatureName + "Remote" : FeatureName;

    /// <summary>
    /// The kind of the slots that hold the section of this feature: "Local" for the Local side of an asymmetric feature
    /// and for a <see cref="LocalOnly"/> feature, "Remote" for the Remote side, "Party" for a symmetric feature (a slot of
    /// the local parties and of the remotes).
    /// </summary>
    string? IConfigurableTypeAttribute.ParentSectionKind => Side switch
    {
        FeatureSide.Local => "Local",
        FeatureSide.Remote => "Remote",
        _ => LocalOnly ? "Local" : "Party"
    };
}
