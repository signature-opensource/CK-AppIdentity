using CK.Core;

namespace CK.AppIdentity;

/// <summary>
/// An option of a party component (the party component level of <see cref="IConfigurableOption{TOwner}"/>): an option of
/// a feature driver (decorated with <see cref="PartyFeatureOptionAttribute"/>)
/// or of a client feature (decorated with <c>PartyClientFeatureOptionAttribute</c> of CK.AppIdentity.PartyClient). It applies to its
/// <typeparamref name="TOwner"/> and to the owners derived from it.
/// <para>
/// An option is a plain class (not an auto service) that declares its data: its single public constructor receives its
/// configuration model (a parameter whose type is an <see cref="IConfigurationModel"/>, read along the levels of its
/// owner's configuration), or nothing (it is then declared by <c>true</c> or <c>false</c>, a key in its section is
/// unknown), never a raw section; its other parameters are services. Its owner creates it and holds it
/// (a feature driver per party, a client feature its own ones). What applying an option means is the owner's: an owner
/// that acts on its options defines their base.
/// </para>
/// <para>
/// The options of an owner are ordered by the engine: the topology attributes between options (<c>[Requires]</c>,
/// <c>[RequiredBy]</c> and their optional forms) order them; a non optional relation also means "only with it".
/// Its name is declared by its attribute (an option is a configurable type), and it is configured in its owner's section (see
/// <c>PartyComponentOptionDirectory</c> in CK.AppIdentity).
/// </para>
/// </summary>
/// <typeparam name="TOwner">The party component type (or a base of it) to which this option applies.</typeparam>
public interface IPartyComponentOption<TOwner> : IConfigurableOption<TOwner> where TOwner : IPartyComponent
{
}
