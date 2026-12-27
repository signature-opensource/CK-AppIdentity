# CK.AppIdentity.Engine

**The engine of CK.AppIdentity**: it generates the content of the `PartyComponentOptionDirectory`, the options of each
party component owner type of the application, in their order (see
[the options of the party components](../CK.AppIdentity/PartyComponentOptions/README.md)), and of the
`PartyComponentDirectory`, the requirements, the abstractions and the order of the party components. The application
knows them without any reflection at runtime.

The two directories are sealed classes bound to their engine by an engine attribute (`[PartyComponentOptionDirectoryEngine]`,
`[PartyComponentDirectoryEngine]`). Their implementations are engine handlers: in every App that contains the directory,
they emit the code that creates it with its content (`PartyComponentOptionDirectory.Create`,
`PartyComponentDirectory.Create`) and provides it to the registration of the services, before anyone gets it. The
containers never create them.

## How it works

[`PartyComponentOptionDirectoryEngineAttributeImpl`](PartyComponentOptionDirectoryEngineAttributeImpl.cs) computes the
directory of each App (steps 1 and 3 are `ConfigurableOptions.TryCollect` and `ConfigurableOptions.TryOrder` of CK.ResourceSpace, shared with
the options of the App builder's aspects):

1. **The options** are the concrete classes of the BinPath that implement `IPartyComponentOption<TOwner>` (once), with
   exactly one `IPartyComponentOptionAttribute` (`[PartyFeatureOption]` or `[PartyClientFeatureOption]`) whose kind of owner
   matches `TOwner` (its name is checked by the type cache: `ICachedType.TryGetConfigurableType`), and
   exactly one public constructor: its `IConfiguration` parameter (a plain one, at most one) is the
   option's configuration, the other ones are services.
2. **The owners** are the concrete party components (`IPartyComponent`) of the BinPath to which at least one option
   applies (its owner type or a type derived from it).
3. **Each owner is a ResourceSpace island** (CK.ResourceSpace): its options are the allowed types, and the compatibility
   rule accepts the options of an owner type assignable from it (a relation to another class doesn't order it). The
   island orders the options by their topology attributes. The non optional relations are the requirements of the options
   (`[Requires<T>]` on X: X requires T; `[RequiredBy<T>]` on X: T requires X), inside or outside their owner
   ([`PartyOptionRequirements`](PartyOptionRequirements.cs)).
4. **The generated code** creates the directory with the ordered options of each owner, with a factory per option that
   passes its configuration and resolves the other constructor parameters from the owner's services.

## Errors

| Case | Error |
|---|---|
| An option of more than one owner type | An option has one owner type. |
| An option without its attribute, or with more than one | It must be decorated with the attribute of its kind of owner. |
| An attribute of another kind of owner (`[PartyClientFeatureOption]` on an option of a feature driver) | Its attribute is the one of another kind of owner. |
| No public constructor, or more than one | It must have exactly one public constructor. |
| An `IConfiguration` parameter (or `IConfigurationSection`, `ImmutableConfigurationSection`) | An option takes its configuration model or nothing, never a raw section. |
| Two options of an owner with the same name (whatever their namespace) | They have the same name. |
| A cycle between the options of an owner | Reported by the ResourceSpace. |
| A requirement outside the options of the owner that is not a party feature or an option of one (nor, for an option of a client feature, a client feature or an option of one) | An option can require a feature or an option of a feature. |
| A cycle between options of different owners | The cycle is given. |

## The party components

[`PartyComponentDirectoryEngineAttributeImpl`](PartyComponentDirectoryEngineAttributeImpl.cs) creates the
`PartyComponentDirectory` of each App, from what [`PartyComponentAnalysis`](PartyComponentAnalysis.cs) computes (CK.Testing.AppIdentity builds the directory of a
test with it):

- **The components** are the concrete classes of the BinPath that implement `IPartyComponent` (the feature drivers, the
  client features).
- **Their requirements** are the type arguments of their `[Requires<...>]`: a component of the BinPath or an abstraction
  (an interface that extends `IPartyComponentAbstraction`). Anything else is an error.
- **Their abstractions** are the interfaces they implement that extend `IPartyComponentAbstraction`. An abstraction
  declares its cardinality: `[IsSingle]` (at most one implementation in a scope) or `[IsMultiple]` (it can be
  implemented more than once in a scope); declaring none is an error.
- **Their order:** a required component before the ones that require it, the implementations of a required abstraction
  before the ones that require it, otherwise by full name. A cycle is an error.
- **Their feature name and whether they are opt-out** are declared by each concrete component (they are configurable
  types: `ICachedType.TryGetConfigurableType`, not inherited): `[PartyFeature( "Name" )]` (opt-in) or
  `[PartyFeature( "Name", OptOut = true )]` on a feature driver, `[PartyClientFeature( "Name" )]` on a client feature
  (always opt-in). A component without it is an error. The side of an asymmetric feature is the one of its
  `[PartyFeature]` (the configuration name of the Remote side is "XXXRemote"), the two sides agree on `OptOut`.
- **The names are unique in their scope**: among the feature drivers (the keys of a party, the "XXXRemote" ones
  included) and among the client features (the keys of a client). A party feature and a client feature can have the
  same name.
- **Their model** (`PartyComponentAnalysis.TryGetModelType`, `PartyComponentInfo.Model`, its description generated):
  a feature driver designates it by its base type (`ApplicationIdentityFeatureDriver<TModel>`,
  `ApplicationIdentityStaticFeatureDriver<TModel>`), a client feature and an option by their public constructor (a
  parameter whose type is a configuration model, an `IConfigurationModel`). A party component is never configured by its own properties.
  The `[Compile]` values of a model are read by the build and burnt: never in the host's `appsettings.json`, the model
  gets them from the generated code.

The "PartyClient" feature (CK.AppIdentity.PartyClient) checks the features of each client against it at start.

## The types drive: the type sets of the parties

The types of an App are the ones of its packages (its "Types", see the App builder of CK.Engine.Configuration). Each
local party (the root, the tenant domains) has its type set, written with names only: a local party has no "Types" nor
"ExcludedTypes" (one in its "Local" is a build error). The engine computes it from the configuration of the App
([`PartyConfigurationCheck`](PartyConfigurationCheck.cs)); its members are:

- the opt-out features of the party that its configuration doesn't turn off (`"Name": false`, in its "Local" or in the
  "Defaults" that apply to it);
- the opt-in features that the party declares (`true` or a section), or that one of its remotes or remote templates
  declares and the party doesn't: `false` on the local party removes a feature for all its remotes (a remote that declares it is an error);
- the options of its member features;
- the party components that are not features (the client features: the sets of their clients decide).

The requirements are checked, never implied: a member that requires a feature that the party doesn't have is an error
(see the scopes below). The plugins give a named set (`TypeSetConfiguration`) to the components of the root party (each
client, see CK.AppIdentity.PartyClient.Engine), inside the types of the App. A client can't have the name of a local
party. The generated `PartyComponentDirectory` knows the party components that are members of each set (`IsMember`): a
component that is not a member of the set of a party (of its local party for a remote) or of a client doesn't apply to
it.

**A key doesn't bring its type in.** The engine checks the party that the configuration of the App declares
([`PartyConfigurationCheck`](PartyConfigurationCheck.cs)): the section of the App in the configuration that the run
receives (the "ckonf.jsonc" as the Builder read it), read as the App builder reads it
([`PartyDeclaration`](PartyDeclaration.cs): a fleet App is checked for each of its instances). A key that declares a
feature of a party ("XXXRemote" on a remote: one of the two sides must be a member) or an option of a feature's section
(`true` or a section) must name a member of its set; it is an engine error otherwise. `false` is fine,
an unknown key is left to the run time (a warning). Without a configuration (a test, a "CKSetup.xml"), there is nothing
to check. A value that an App builder contributor deduces and projects in the host's "appsettings.json"
(`AppConfiguration.ProjectValue`) is not in the configuration of the App: it is not checked. The run time applies the
same rule (`AppIdentityAgent`, the "PartyClient" feature).

**The scopes.** The same configuration gives what each local party will have: its declared members (`true` or a section)
and its opt-out members that are not turned off. Their requirements and the uniqueness of their abstractions are checked
with the rules of the run time (`PartyComponentDirectory.CheckScope`): a required component or abstraction is there, a
single abstraction (`[IsSingle]`) is implemented at most once. The uniqueness applies to the declared scope, not to the
set: a set that nothing restricts has all the implementations. A remote is a scope too: the members of the set of its
local party that it has (never a `LocalOnly` one; "XXXRemote" for the two sides of an asymmetric feature), the features
of its local party don't count; the options of its features require its own features and their options, as the run time selects them.

**The requirements of the options.** An option enabled by the configuration of a party (or of a client) and whose
requirement is not met is an error: a sibling option, a feature, an option of another feature
(`PartyComponentOptionDirectory.FindMissingRequirement`, the rule of the run time).
The run time checks the same scopes at start, and the ones of the dynamic remotes and tenants when they are added.

**The check is a product.** `PartyConfigurationCheck` is what the engine of `PartyComponentDirectory` returns in each App
(a ReaDI product): its party components (`Analysis`), its checked parties with the drivers of their root party
(`Parties`, `RootScope`), the membership of the sets (`IsMember`), the check of the options (`CheckOptions`) and
the names of the options of an owner (`GetOptionNames`: keys of its section that are not its model's, an engine that
reads the model of a component reserves them). The engines of the plugins take it to check their own scopes:
CK.AppIdentity.PartyClient.Engine checks the clients (their outer scope is the drivers of their party).

## The parties of the Apps ("ckonf.jsonc")

When a Builder (the "{Name}.Builder" project of an AppContext) has a `ckonf.jsonc` (see CK.AppBuilder), the
[`AppIdentityAppBuilderContributor`](AppIdentityAppBuilderContributor.cs) reads the party of each App before the
engine runs:

- **its party is the "AppIdentity" section of the App** (the `AppIdentityConfiguration` of CK.AppIdentity.Abstractions),
  next to the other sections of the host (`Logging`...): it is the "AppIdentity" section of the host's
  `appsettings.json`, read at start (an Init section). An App without it is not a party.
- **the party is validated at build time:** the configuration is resolved as the `ApplicationIdentityService` resolves
  it (the party of the App name is the default party name, the host project the base path of a relative store) and its
  features are checked: an invalid configuration is a build error.
- **a local party has no "Types" nor "ExcludedTypes"**: its type set is computed by the engine from the names of its
  section (see above); one of these keys in `AppIdentity:Local` or `AppIdentity:Tenants:{Name}:Local` is a build error.
  A party's set is named after the party (`$Front`, `$Acme` for the tenant `"Acme"`).
- **the parties of the App:** [`PartySection`](PartySection.cs) lists every party that the configuration declares, each
  section once: the root party, its remotes, its tenant domains and their remotes, the templates (the template is the
  party: its instances are configured by it). Each one has its kinds (the anchors of the configuration: "Party",
  "Local", "Remote", "RemoteTemplate"...) and the configuration of its features, read along their levels (its section,
  then the "Defaults" above it). The engines read the parties with it too (`PartySection.GetAll( resolution )`).
- **the Compile views:** for every party, the features that it has (declared by the nearest level, or opt-out and not
  turned off; the drivers of its side) whose model has `[Compile]` values are found among the configurable types of the
  App (`AppConfiguration.ConfigurableTypes`, by their configuration name). Their Compile view is read along the levels
  (what the build sees, the nearest level wins, the options reserved: an unknown key is a build error). Every
  `[Compile]` value written at a level, a "Defaults" included, is burnt where it is written
  (`AppConfiguration.AddCompileValue`) and the section of the feature at that level stays declared. The contributors
  receive the Compile views, they never read the sections: `DeclaredParty.CompileViews` (one `PartyCompileView` per
  party, `Get<TModel>( featureKey )`), and `GetPartyCompileView<TModel>( app, featureName )` for the root party.
- **the root party is exposed to the plugins** (`Parties`: its App, its `Resolution`, its "Local" section, the Compile
  views of every party), with the helpers of its components: `AddTypeSet` (a set of the App's BinPath),
  `ReadCompileViews` (a client's section) and `AppendComponents` (a section of the host's `architecture.md`), by kind of
  component. The contributor of a plugin takes this one in its constructor: `PartyClientAppBuilderContributor`
  (CK.AppIdentity.PartyClient.Engine) reads the clients of the root party.

## The parties of the central configuration

When the repository has a central configuration (a `ckonf.jsonc` at its root, see the App builder model of
CK.Engine.Configuration), the same contributor projects the parties in the `ckonf.jsonc` of each Builder
(`AppIdentityAppBuilderContributor.ProjectFromCentral`). It reads the domain of the solution (`"Domain"`, a key of the
central configuration itself: `CentralConfiguration.Domain`) and handles the root key `"Environment"`:

```jsonc
{
  "Domain": "Sample/Auth3",
  // Optional: the prefix of the domain that the names of the projects of the Apps leave out.
  "GlobalDomainPrefix": "Sample",
  // "Environment": "#Dev" is the default.
  "AppContexts": {
    "Front": {
      "RootPath": "Front",
      "App": { "AppIdentity": { "Remotes": { "Auth3": { "AuthCenterRemote": true, "Address": "tcp:127.0.0.1:37300" } } } }
    },
    "Auth3": { "RootPath": "Auth3", "App": { "AppIdentity": { "Remotes": { "Front": { "AuthCenterRemote": true } } } } }
  }
}
```

- **The name of an App is its party name** (`"$Front"`; the single App of an AppContext is `"$<AppContext name>"`),
  possibly after the segments of its domain relative to the `"Domain"` (`"Customers.$Acme"`: the party `$Acme` of the
  domain `Sample/Auth3/Customers`). Its projects are named after it by the central configuration (`Auth3.Front.App`:
  the domain without its `"GlobalDomainPrefix"`). An explicit `"AppIdentity:FullName"` (or `PartyName`) must be the
  party of the App in its domain: a name that disagrees is an error. Without `"Domain"`, the domain of an App is its
  segments, or the one of its explicit `FullName`.
- **The `"AppIdentity:FullName"` of an App that doesn't write it** is `{Domain}[/{segments}]/{Party}/{Environment}`.
- **`"AppIdentity": true`** (enabled with its defaults, the way the configurator adds it) becomes an object at its
  place when the projection writes in it (its `FullName`, its `Remotes`); any other value that is not an object is an
  error.
- **A remote is written in the `"Remotes"` of its party** (an App, a tenant domain of an App), whatever it is. Each
  side of a connection is a remote of its own. The keys of a remote entry are not checked here: the builder of its App
  validates its party as above.
- **A remote whose party name is the one of an App of the solution is that App** (its party name: its key with `$`,
  its `"PartyName"` or the party of its `"FullName"`; a fleet by its pattern, `"Worker-{Name}"`), unless it writes
  another domain (`"DomainName"`, the domain of its `"FullName"`): then it is another party (an external party, a party
  outside the solution). For a remote that is an App:
  - an App is not a remote of its own parties (its local party, its tenant domains): an error;
  - the connection is declared on both sides (an error otherwise): this App has the party of the remote in its own
    `"Remotes"`. For a remote of a tenant domain, it is the party of the tenant (`"Paris": { "DomainName":
    "Sample/Auth3/Paris" }`; a tenant template by its pattern, with its instance keys). The remotes of an Opened tenant
    template are not concerned: its run-time tenants have free names, no remote can be them;
  - the domain of the App is written in the entry when it is not the one of the level of the remote (a remote is in
    the domain of its level unless it writes it);
  - a remote of a fleet is a remote template: the fleet's `"InstanceCount"` or `"Instances"`, and its
    `"MaxInstanceCount"`, are copied in the entry (writing them is an error: they are the fleet's). One remote per
    instance at run time, its values can use the placeholders (`"Address": "tcp:10.0.0.1:{37300+Index}"`);
  - it can't be in the central `"Defaults:App"` (an error): every App would have it, the App itself included.
- **A fleet** (an App with `"InstanceCount"`, `"Instances"` or `"MaxInstanceCount"`) is named by its pattern: its
  derived `FullName` is `{Domain}/{Party}-{Name}/{Environment}` (`$Worker-{Name}`), an explicit one uses the
  placeholders. Its remotes are the remotes of every instance.

## The fleets and the templates of parties

An App with `"InstanceCount"`, `"Instances"` or `"MaxInstanceCount"` (keys of the App, not of its "AppIdentity"
section) is a fleet: one build, one process per instance (CK.AppHost chooses it at start). Each process of a fleet is
one party: a fleet can't have `"Tenants"`. Its party name must use `{Name}` or `{Index}`
(`"AppIdentity": { "FullName": "Sample/$Trolley-{Name}/#Dev" }`):
the contributor validates the party of each configured instance and, for an Opened fleet, of its first dynamic one,
their placeholders resolved. The instances share the type sets: the set of a fleet,
or of a tenant template (an entry of `"Tenants"` with instances), is named by its unresolved party name
(`$Trolley-{Name}`); at run time, `PartyComponentDirectory` finds the set of an instance (`$Trolley-Red`) through it.
The size of a fleet (`"InstanceCount"`, `"Instances"`, `"MaxInstanceCount"`) is a value per deployment (see the
deployments of CK.Engine.Configuration): each deployment writes it.

## Requires

- `CK.AppIdentity` (the runtime directory), `CK.StObj.Engine`, `CK.Engine` (the App builder contract) and
  `CK.ResourceSpace`.
