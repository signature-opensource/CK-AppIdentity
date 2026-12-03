namespace CK.AppIdentity;

/// <summary>
/// Marks a feature of a client of a party (see <see cref="PartyClientFeatureAttribute"/>): the <see cref="ClientFeature"/>
/// base class implements it. It is the owner kind of the
/// <see cref="PartyClientFeatureOptionAttribute"/> options.
/// </summary>
public interface IPartyClientFeature : IPartyComponent
{
}
