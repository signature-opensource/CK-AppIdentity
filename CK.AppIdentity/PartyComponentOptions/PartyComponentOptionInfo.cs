using CK.Core;
using System;
using System.Collections.Generic;

namespace CK.AppIdentity;

/// <summary>
/// An option of a party component owner type, as the engine computed it (see <see cref="PartyComponentOptionDirectory"/>).
/// </summary>
public sealed class PartyComponentOptionInfo : IConfigurationOption
{
    readonly Func<IServiceProvider, object?, object> _factory;

    /// <summary>
    /// Initializes a new <see cref="PartyComponentOptionInfo"/>. Called by the generated code.
    /// </summary>
    /// <param name="name">The option name (declared by its attribute: its key in the section of its owner).</param>
    /// <param name="optionType">The option type.</param>
    /// <param name="optOut">Whether the option is opt-out (enabled unless the configuration of its owner turns it off).</param>
    /// <param name="requires">The options without which this one cannot be enabled (its non optional relations).</param>
    /// <param name="factory">Creates the option from the services of its owner and its configuration model (null when it has none).</param>
    /// <param name="model">The description of the option's configuration model, if any.</param>
    /// <param name="requiredTypes">The features and the options of other features that this option requires (see <see cref="RequiredTypes"/>).</param>
    public PartyComponentOptionInfo( string name,
                                     Type optionType,
                                     bool optOut,
                                     IReadOnlyList<string> requires,
                                     Func<IServiceProvider, object?, object> factory,
                                     ConfigurationModelDescription? model = null,
                                     IReadOnlyList<Type>? requiredTypes = null )
    {
        Name = name;
        OptionType = optionType;
        OptOut = optOut;
        Requires = requires;
        _factory = factory;
        Model = model;
        RequiredTypes = requiredTypes ?? [];
    }

    /// <summary>
    /// Gets what this option requires outside the options of its owner (its non optional relations): the party feature
    /// drivers (their feature is allowed on the party of its owner), the options of these features and, for an option of a
    /// client feature, the client features (a feature of the client of its owner) and their options. It is enabled only
    /// with them (the "only with it" rule of <see cref="ConfigurationOptionSelector"/>): see
    /// <see cref="PartyComponentOptionDirectory.FindMissingRequirement"/>.
    /// </summary>
    public IReadOnlyList<Type> RequiredTypes { get; }

    /// <summary>
    /// Gets the option name: its configuration key in the section of its owner.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets the option type.
    /// </summary>
    public Type OptionType { get; }

    /// <summary>
    /// Gets whether this option is opt-out: enabled unless the configuration of its owner says <c>false</c>. An opt-in
    /// option (the default) is enabled only when the configuration of its owner declares it (<c>true</c> or its section).
    /// </summary>
    public bool OptOut { get; }

    /// <summary>
    /// Gets whether this option is enabled when the configuration of its owner doesn't say: it is <see cref="OptOut"/>.
    /// </summary>
    public bool IsEnabledByDefault => OptOut;

    // An option can always be turned off.
    bool IConfigurationOption.IsRequired => false;

    /// <summary>
    /// Gets the names of the options without which this one cannot be enabled: the targets of its non optional relations
    /// (<c>[Requires]</c> and <c>[RequiredBy]</c>).
    /// </summary>
    public IReadOnlyList<string> Requires { get; }

    /// <summary>
    /// Creates the option: its configuration model constructor parameter, if any, is its configuration, the other
    /// ones are resolved from the services of its owner. An invalid configuration is an exception.
    /// </summary>
    /// <param name="services">The owner's services.</param>
    /// <param name="configuration">The option's configuration model, read along the levels of its owner's configuration. Null when it has none.</param>
    /// <returns>The option.</returns>
    public object Create( IServiceProvider services, object? configuration )
    {
        Throw.CheckNotNullArgument( services );
        return _factory( services, configuration );
    }

    /// <summary>
    /// Gets the description of the option's configuration model (designated by a parameter of its constructor): the
    /// option receives its model, read key by key along the levels of its owner's configuration. Null when the option has
    /// none: it is declared by <c>true</c> or <c>false</c>, it receives nothing.
    /// </summary>
    public ConfigurationModelDescription? Model { get; }

    /// <inheritdoc />
    public override string ToString() => Name;
}
