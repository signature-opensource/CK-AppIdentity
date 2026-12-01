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

    string IConfigurableTypeAttribute.Name => Side == FeatureSide.Remote ? FeatureName + "Remote" : FeatureName;
}
