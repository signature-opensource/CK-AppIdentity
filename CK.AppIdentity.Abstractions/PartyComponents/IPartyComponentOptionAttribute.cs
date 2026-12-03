using CK.Core;

namespace CK.AppIdentity;

/// <summary>
/// The attribute of an <see cref="IPartyComponentOption{TOwner}"/>: <see cref="PartyFeatureOptionAttribute"/>
/// or <c>PartyClientFeatureOptionAttribute</c> (CK.AppIdentity.PartyClient). It is the party component level of the
/// <see cref="IConfigurableOptionAttribute"/> (its name is its key in the section of its owner, opt-in unless it says
/// <c>OptOut</c>, its <see cref="IConfigurableOptionAttribute.OwnerKind"/> is the kind of party component that it
/// decorates the options of).
/// </summary>
public interface IPartyComponentOptionAttribute : IConfigurableOptionAttribute
{
}
