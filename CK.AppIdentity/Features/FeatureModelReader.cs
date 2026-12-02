using CK.Core;
using System.Collections.Generic;

namespace CK.AppIdentity;

/// <summary>
/// The typed reading of the configuration model of a feature on a party: the only way to read the configuration of a
/// party outside CK.AppIdentity (its raw sections are internal).
/// </summary>
public static class FeatureModelReader
{
    /// <summary>
    /// Reads the configuration model of a feature on a party as its driver reads it: key by key along the levels of the
    /// party (its own section, then the "Defaults" above it, the nearest wins), the names of the options of the feature
    /// reserved. For what must be read before the feature drivers run (the key ring of DataProtection is needed before the
    /// parties exist): the driver reads it again, and reports its errors.
    /// </summary>
    /// <typeparam name="TModel">The configuration model of the feature.</typeparam>
    /// <param name="configuration">The configuration of the party (<see cref="ILocalParty.LocalConfiguration"/> of a local party).</param>
    /// <param name="monitor">The monitor that receives the errors (and the warnings when <paramref name="lenient"/>).</param>
    /// <param name="featureName">The key of the feature on the party.</param>
    /// <param name="optionNames">The names of the options of the feature (the keys of its section that are not the model's).</param>
    /// <param name="lenient">
    /// True when the configuration is not strict (see <see cref="ApplicationIdentityServiceConfiguration.StrictConfigurationMode"/>):
    /// an unknown key or an unreadable value is a warning.
    /// </param>
    /// <returns>The model (its defaults when the party doesn't configure the feature), null on error.</returns>
    public static TModel? TryReadFeatureModel<TModel>( this ApplicationIdentityConfiguration configuration,
                                                       IActivityMonitor monitor,
                                                       string featureName,
                                                       IEnumerable<string>? optionNames = null,
                                                       bool lenient = false ) where TModel : class, IConfigurationModel
    {
        Throw.CheckNotNullArgument( configuration );
        Throw.CheckNotNullArgument( monitor );
        Throw.CheckNotNullOrWhiteSpaceArgument( featureName );
        return (TModel?)Read( monitor, ConfigurationModelDescription.Get( typeof( TModel ) ), configuration, featureName, optionNames, lenient );
    }

    // The reading of the drivers (ApplicationIdentityFeatureDriver.CreateOptions).
    internal static object? Read( IActivityMonitor monitor,
                                  ConfigurationModelDescription model,
                                  ApplicationIdentityConfiguration configuration,
                                  string featureName,
                                  IEnumerable<string>? optionNames,
                                  bool lenient )
    {
        var collector = new UserMessageCollector( new CurrentCultureInfo( new TranslationService(), NormalizedCultureInfo.CodeDefault ) );
        var result = ConfigurationModelReader.TryRead( model,
                                                       configuration.GetFeatureLevels( featureName ),
                                                       $"{configuration.ConfigurationPath}:{featureName}",
                                                       collector,
                                                       optionNames,
                                                       lenient );
        collector.DumpLogs( monitor );
        return result;
    }
}
