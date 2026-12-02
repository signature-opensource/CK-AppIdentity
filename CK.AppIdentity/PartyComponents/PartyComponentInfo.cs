using CK.Core;
using System;
using System.Collections.Generic;

namespace CK.AppIdentity;

/// <summary>
/// A concrete party component type, as the engine computed it (see <see cref="PartyComponentDirectory"/>).
/// </summary>
public sealed class PartyComponentInfo
{
    /// <summary>
    /// Initializes a new <see cref="PartyComponentInfo"/>. Called by the generated code.
    /// </summary>
    /// <param name="componentType">The concrete component type.</param>
    /// <param name="requires">The required types (its <c>[Requires&lt;T&gt;]</c>): components or abstractions.</param>
    /// <param name="abstractions">The abstractions that it implements.</param>
    /// <param name="featureName">The name of the feature of this component (a feature driver, a client feature).</param>
    /// <param name="optOut">Whether this component is opt-out (a feature driver); false for an opt-in one (a client feature is always opt-in).</param>
    /// <param name="side">The side of an asymmetric feature.</param>
    /// <param name="model">The description of the configuration model of the component (its <c>[Configuration&lt;TModel&gt;]</c>), if any.</param>
    /// <param name="localOnly">Whether this symmetric feature is a feature of the local parties only (see <see cref="PartyFeatureAttribute.LocalOnly"/>).</param>
    public PartyComponentInfo( Type componentType,
                               IReadOnlyList<Type> requires,
                               IReadOnlyList<Type> abstractions,
                               string featureName,
                               bool optOut,
                               FeatureSide side,
                               ConfigurationModelDescription? model = null,
                               bool localOnly = false )
    {
        Model = model;
        LocalOnly = localOnly;
        ComponentType = componentType;
        Requires = requires;
        Abstractions = abstractions;
        FeatureName = featureName;
        OptOut = optOut;
        Side = side;
    }

    /// <summary>
    /// Gets the concrete component type.
    /// </summary>
    public Type ComponentType { get; }

    /// <summary>
    /// Gets the types that this component requires (its <c>[Requires&lt;T&gt;]</c>): concrete party components (a feature
    /// driver) or abstractions (<see cref="IPartyComponentAbstraction"/>). "Only with it": the component can't be used
    /// without them.
    /// </summary>
    public IReadOnlyList<Type> Requires { get; }

    /// <summary>
    /// Gets the abstractions (<see cref="IPartyComponentAbstraction"/>) that this component implements.
    /// </summary>
    public IReadOnlyList<Type> Abstractions { get; }

    /// <summary>
    /// Gets the name of the feature of this component: "HttpEndpoint" for the <c>HttpEndpointFeatureDriver</c>, "NgApp" for
    /// the <c>NgAppClientFeature</c> (declared by its <see cref="PartyFeatureAttribute"/> or its <c>PartyClientFeatureAttribute</c>).
    /// The two sides of an asymmetric feature have the same name (see <see cref="Side"/>).
    /// </summary>
    public string FeatureName { get; }

    /// <summary>
    /// Gets whether this component is opt-out: a party has it unless it turns it off (<c>"Name": false</c>). An opt-in
    /// component (the default, and always for a client feature) is there only when a party (or a client) declares it.
    /// </summary>
    public bool OptOut { get; }

    /// <summary>
    /// Gets whether this component is optional: it is opt-in (<see cref="OptOut"/> is false).
    /// </summary>
    public bool IsOptional => !OptOut;

    /// <summary>
    /// Gets the side of an asymmetric feature (see <see cref="PartyFeatureAttribute"/>).
    /// </summary>
    public FeatureSide Side { get; }

    /// <summary>
    /// Gets whether this symmetric feature is a feature of the local parties only, never of a remote (see
    /// <see cref="PartyFeatureAttribute.LocalOnly"/>).
    /// </summary>
    public bool LocalOnly { get; }

    /// <summary>
    /// Gets the description of the configuration model of this component: a feature driver designates it by its base type
    /// and reads the model of each party (<see cref="ApplicationIdentityFeatureDriver{TModel}.GetModel(IParty)"/>), a
    /// client feature by its public constructor and receives it from its driver. Null when the component has no
    /// configuration of its own (its section has only its options). Its <see cref="ConfigurationLevel.Compile"/> values
    /// are read by the build and burnt: the host's "appsettings.json" doesn't have them, the model gets them from the
    /// generated code.
    /// </summary>
    public ConfigurationModelDescription? Model { get; }

    /// <inheritdoc />
    public override string ToString() => ComponentType.Name;
}
