using CK.Core;
using System;
using System.Runtime.CompilerServices;

namespace CK.AppIdentity;

/// <summary>
/// Decorates an option of a feature driver: an <see cref="IPartyComponentOption{TOwner}"/> whose owner is an
/// <see cref="IApplicationIdentityFeatureDriver"/>. Its name is its key in the section of the feature
/// (<c>[PartyFeatureOption( "PasswordLost" )]</c> is <c>"AuthCenter": { "PasswordLost": ... }</c>). An option is opt-in unless
/// it says <see cref="OptOut"/>.
/// </summary>
[AttributeUsage( AttributeTargets.Class, AllowMultiple = false, Inherited = false )]
public sealed class PartyFeatureOptionAttribute : Attribute, IPartyComponentOptionAttribute
{
    /// <summary>
    /// Initializes a new <see cref="PartyFeatureOptionAttribute"/>.
    /// </summary>
    /// <param name="name">The configuration name of the option: its key in the section of its feature.</param>
    /// <param name="callerFilePath">Automatically set by the compiler.</param>
    public PartyFeatureOptionAttribute( string name, [CallerFilePath] string? callerFilePath = null )
    {
        Name = name;
        CallerFilePath = callerFilePath;
    }

    /// <inheritdoc />
    public string Name { get; }

    /// <summary>
    /// Gets or sets whether the option is opt-out: enabled unless the section of its feature turns it off
    /// (<c>"Name": false</c>). Defaults to false: an opt-in option, enabled only when the section of its feature declares
    /// it (<c>"Name": true</c> or its section). Opt-out is for an option whose "on" is the safe state.
    /// </summary>
    public bool OptOut { get; init; }

    /// <inheritdoc />
    public string? CallerFilePath { get; }

    /// <summary>
    /// Gets <see cref="IApplicationIdentityFeatureDriver"/>.
    /// </summary>
    public Type OwnerKind => typeof( IApplicationIdentityFeatureDriver );
}
