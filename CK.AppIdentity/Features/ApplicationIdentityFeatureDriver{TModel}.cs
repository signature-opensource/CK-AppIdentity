using CK.Core;

namespace CK.AppIdentity;

/// <summary>
/// Base class for the drivers of a feature that has a configuration model: one driver for all the parties, one model
/// per party (see <see cref="GetModel(IParty)"/>). The model is designated by the type of the driver: it is a
/// configuration model (an <see cref="IConfigurationModel"/>).
/// </summary>
/// <typeparam name="TModel">The configuration model of the feature.</typeparam>
[CKTypeDefiner]
public abstract class ApplicationIdentityFeatureDriver<TModel> : ApplicationIdentityFeatureDriver where TModel : class
{
    /// <summary>
    /// Initializes a new driver (see <see cref="ApplicationIdentityFeatureDriver(ApplicationIdentityService)"/>).
    /// </summary>
    /// <param name="s">The application identity service.</param>
    protected ApplicationIdentityFeatureDriver( ApplicationIdentityService s )
        : base( s )
    {
    }

    /// <summary>
    /// Gets the configuration model of this feature for a party, read from the feature's section of the party key by key
    /// along its levels (the party, then the "Defaults" above it), the names of its options reserved. It is read before
    /// this driver sets the party up (with its options): an invalid section fails the setup (every error is logged), a
    /// party without section gets the defaults of the model. Its <see cref="ConfigurationLevel.Compile"/> values come from
    /// the generated code.
    /// <para>
    /// The model of an asymmetric feature is the one of its side: the Local side has the model of the local parties that
    /// declare "XXX", the Remote side the model of the remotes that declare "XXXRemote".
    /// </para>
    /// </summary>
    /// <param name="party">A party on which this feature is allowed.</param>
    /// <returns>The model.</returns>
    public TModel GetModel( IParty party ) => (TModel)GetModelObject( party );
}

/// <summary>
/// Base class for the drivers of a static feature (see <see cref="ApplicationIdentityStaticFeatureDriver"/>) that has a
/// configuration model (see <see cref="ApplicationIdentityFeatureDriver{TModel}"/>).
/// </summary>
/// <typeparam name="TModel">The configuration model of the feature.</typeparam>
[CKTypeDefiner]
public abstract class ApplicationIdentityStaticFeatureDriver<TModel> : ApplicationIdentityStaticFeatureDriver where TModel : class
{
    /// <summary>
    /// Initializes a new driver (see <see cref="ApplicationIdentityStaticFeatureDriver(ApplicationIdentityService)"/>).
    /// </summary>
    /// <param name="s">The application identity service.</param>
    protected ApplicationIdentityStaticFeatureDriver( ApplicationIdentityService s )
        : base( s )
    {
    }

    /// <inheritdoc cref="ApplicationIdentityFeatureDriver{TModel}.GetModel(IParty)"/>
    public TModel GetModel( IParty party ) => (TModel)GetModelObject( party );
}
