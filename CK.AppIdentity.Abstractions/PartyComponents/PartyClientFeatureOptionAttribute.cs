using CK.Core;
using System;
using System.Runtime.CompilerServices;

namespace CK.AppIdentity;

/// <summary>
/// Decorates an option of a client feature: an <see cref="IPartyComponentOption{TOwner}"/> whose owner is a
/// <see cref="IPartyClientFeature"/> (the <c>ClientFeature</c> base class of CK.AppIdentity.PartyClient). Its name is its key in the section of the client feature.
/// An option is opt-in unless it says <see cref="OptOut"/> (<c>[PartyClientFeatureOption( "StaticFiles", OptOut = true )]</c>).
/// </summary>
[AttributeUsage( AttributeTargets.Class, AllowMultiple = false, Inherited = false )]
public sealed class PartyClientFeatureOptionAttribute : Attribute, IPartyComponentOptionAttribute
{
    /// <summary>
    /// Initializes a new <see cref="PartyClientFeatureOptionAttribute"/>.
    /// </summary>
    /// <param name="name">The configuration name of the option: its key in the section of its client feature.</param>
    /// <param name="callerFilePath">Automatically set by the compiler.</param>
    public PartyClientFeatureOptionAttribute( string name, [CallerFilePath] string? callerFilePath = null )
    {
        Name = name;
        CallerFilePath = callerFilePath;
    }

    /// <inheritdoc />
    public string Name { get; }

    /// <summary>
    /// Gets or sets whether the option is opt-out: enabled unless the section of its client feature turns it off
    /// (<c>"Name": false</c>). Defaults to false: an opt-in option, enabled only when the section of its client feature
    /// declares it (<c>"Name": true</c> or its section). Opt-out is for an option whose "on" is the safe state.
    /// </summary>
    public bool OptOut { get; init; }

    /// <inheritdoc />
    public string? CallerFilePath { get; }

    /// <summary>
    /// Gets <see cref="IPartyClientFeature"/> (the <c>ClientFeature</c> base class of CK.AppIdentity.PartyClient).
    /// </summary>
    public Type OwnerKind => typeof( IPartyClientFeature );
}
