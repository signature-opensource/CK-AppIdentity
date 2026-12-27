# CK.AppIdentity.PartyClient

**The clients of a party:** the applications that send commands to a local party on behalf of users (a browser
application served by the party, a mobile application, a local tool...). A client is not a party: it has no identity key
and it is not a remote. This package is the ground for every client: the packages that bring a client feature build on
it.

## A client is a bag of client features, declared by a party

A client is to its features what a party is to its features: [`PartyClient`](PartyClient.cs) is a container (its
`Name`, its `Party`, its `Features`), and what it is comes from its features: "NgApp" (an Angular application, CK.TS.Angular),
"Hosting" (served by its party, CK.TS.AspNet.Clients)...

- **A package brings a client feature:** a class that specializes [`ClientFeature`](ClientFeature.cs), and its driver, a
  [`ClientFeatureDriver<T>`](IClientFeatureDriver.cs) (an `[IsMultiple]` auto service) that creates the feature of a
  client from its configuration. A client feature declares its name:
  `[PartyClientFeature( "NgApp" )]` ([`PartyClientFeatureAttribute`](PartyClientFeatureAttribute.cs),
  not inherited: each concrete client feature declares its own). The engine reads it into the `PartyComponentDirectory`
  (`ClientFeature.Name`); the names are unique among the client features. A client feature is always opt-in: a client
  has it when it declares it (`true` or its section) or when one of
  its features requires it; a redundant `false` is a warning.
- **A party declares its clients**, in its "Local:PartyClient" section: only the configuration says which party has which
  client. The feature's model, [`PartyClientConfiguration`](PartyClientConfiguration.cs) (its engine reads it at build
  time, see [CK.AppIdentity.PartyClient.Engine](../CK.AppIdentity.PartyClient.Engine/README.md)), is the dictionary of the clients (its entries, see
  `[ConfigurationEntries]`); a client is a `ClientConfiguration`: its type set ("Types", "ExcludedTypes") and its
  features, the slots of kind "Client" (their section is their configuration):

```jsonc
"Local": {
  "PartyClient": {
    "App": {
      "Types": [ "..." ], "ExcludedTypes": [ "..." ],   // Its type set: compile time keys (not in "appsettings.json").
      // "TypeScript" is not written: "NgApp" requires it, the client has it (its section is written for its settings).
      "NgApp": { "RequestPath": "/", "DevServerPort": 4200 },  // Compile values: burnt (not in "appsettings.json").
      "Hosting": true                                   // A feature without configuration: true (an empty object is nothing).
    }
  }
}
```

## The space of a feature

A client feature may declare a space: `[PartyClientFeature( "TypeScript", Space = typeof( ITypeScriptSpaceKindAttribute ) )]`.
A space is a space kind (an interface that extends CK.Abstractions' `ISpaceKindAttribute` and only space kinds); a type is
in a space when one of its own attributes implements its space kind. A space kind may extend another one: "NgApp"
declares `INgAppSpaceKindAttribute`, that extends the TypeScript one, so it covers the TypeScript space too.

A client has the types of a space only through the feature that declares it: the engine checks that a type of the
`"Types"` of a client that is in a space is in the spaces of the client's features (all of them: an Angular package is
in the NgApp and the TypeScript spaces). An uncovered type is an error that names the feature to declare; a `Space`
that is not a space kind is an error too.

## The set of a client

The features of a client (a key `true` or a section, not `false`, and what they require) and the options that they enable are the roots
of its type set: a client never names a feature type in its `"Types"` (a warning: its key declares it). They don't
restrict the set: without `"Types"`, a client has every package of its App. Its `"Types"` restrict it: the types of
the spaces of its features and `"*, Assembly"` (the types of the assembly in these spaces): packages. Anything else is
an error: a Poco type travels by the frontier of the client (or a package of the client registers it), and a client
uses the services of its App (a service, a real object, a party feature, a package in no space are not its own). Its `"ExcludedTypes"` are its packages, features and options: a
service or a real object is an error, a Poco type too (exclude it from its frontier).

## The requirements of a feature

A client feature declares its requirements with `[Requires<T>]` (a party component is a resource group, see
`IPartyComponent`):

- **a feature of its party:** `[Requires<HttpEndpointFeatureDriver>]`: the party must allow it;
- **another feature of the client:** `[Requires<TypeScriptClientFeature>]`: the client has it, without writing it (its model
  has its defaults). Turning it off (`"TypeScript": false`) or excluding it is an error.
  `ClientConfiguration.GetEnabledFeatures` is the only definition of the features of a client: the build and the run time
  use it;
- **an abstraction implemented by another feature of the client:** `[Requires<IWebAppBuild>]`. An abstraction is an
  interface that extends `IPartyComponentAbstraction` and declares its cardinality: `[IsSingle]` (a client has at most
  one implementation of it) or `[IsMultiple]`. A requirement on an abstraction means "present": on a single
  abstraction, exactly one implementation. [`IWebAppBuild`](IWebAppBuild.cs) (the web build of a client: its `ProjectPath`, its
  `OutputPath`, its `RequestPath`, its `DevServerPort`, `GetDevServerStart`) is the one of this package.

The engine reads them (no runtime reflection): the `PartyComponentDirectory` of CK.AppIdentity has the requirements, the
abstractions and the order of every party component (a component after the ones it requires, after all the
implementations of a required abstraction).

## The "PartyClient" feature

[`PartyClientFeatureDriver`](PartyClientFeatureDriver.cs) creates the clients of the local parties: the root and the tenant
domains, those of the initial configuration and the dynamic ones (a remote has no clients here: its clients are known
by its description). It is **allowed by default**: `"PartyClient": false` makes a party without clients. The
clients of a party are its [`PartyClientFeature`](PartyClientFeature.cs) (`Clients`, `Find( name )`), in the order of their
declaration. For each client, it finds the driver of each feature, checks the requirements
(`PartyComponentDirectory.CheckScope`), creates the features in their order then, once they are all created, their
options.

The rules fail closed:

| Case | Result |
|---|---|
| A key of a client that is neither a client feature of the application nor its type set | An error: the party's setup fails. |
| A client without feature | An error. |
| A feature that requires a feature that the party doesn't have | An error. |
| A feature that requires an abstraction that no feature of the client implements | An error. |
| Two features of a client that implement a unique abstraction | An error. |
| A key of a feature that is neither a key of its model nor one of its options nor a key of its compile time model | An error. |

The declarations are read on the party only (`DefaultsMode.None`): a client in a "Defaults" section is an error.

## A client feature with a configuration model

A client feature may have a configuration model: its public constructor takes it (a parameter whose type is a
configuration model, an `IConfigurationModel`), its driver specializes `ClientFeatureDriver<T, TModel>` and creates the feature from the
model. `PartyClientFeatureDriver` reads it from the feature's section (a bare `true` is the defaults of the model), the
names of the options of the feature reserved: an unknown key, a missing required one or an invalid value is an error
before the driver is called.

**No model, no configuration:** a feature without model (its driver specializes `ClientFeatureDriver<T>`) has no key of
its own: its section has only its options, any other key is an error. A driver never checks its keys.

**The `[Compile]` values** of a model are read by the build (its Compile view, see CK.AppIdentity.PartyClient.Engine) and burnt:
they are never in the host's `appsettings.json` (the build describes them in the host's `architecture.md`), the model
gets them from the generated code.

## The options of a client feature

A package can add an option to a client feature: a class decorated with `[PartyClientFeatureOption( "Name" )]` (opt-in, or `OptOut = true`)
([`PartyClientFeatureOptionAttribute`](PartyClientFeatureOptionAttribute.cs)) that implements `IPartyComponentOption<TFeature>`. It
applies to `TFeature` and to the features derived from it. See
[the options of the party components](../CK.AppIdentity/PartyComponentOptions/README.md).

- **The feature driver of the party creates them:** once every feature of the client is created,
  `PartyClientFeatureDriver` selects the options of each feature from its section (their key is their name), creates
  them (each one reads its configuration in its constructor: an invalid one throws and makes the client an error) and
  gives them to the feature: `ClientFeature.Options`, in their order, and `ClientFeature.GetOption<T>()`.
- **An option can require a feature or an option:** a feature of the party (`[Requires<XXXFeatureDriver>]`, allowed by the
  party), another feature of the client (`[Requires<HostingClientFeature>]`), or an option of one of them
  (`[Requires<InProcessHttpEndpointOption>]`, enabled in the section of its feature): it is enabled only with it. The build
  checks it too.
- **The feature applies them:** applying an option is the feature's business (the base type of its options).
- **Before the setup:** `PartyClientFeatureDriver.TryFindOptionModels` finds the clients whose feature enables an option
  and reads the option's model from the configuration, for what must be known before the host starts (the window of a
  desktop application).

```jsonc
"Hosting": { "StaticFiles": { "AssetsMaxAge": "01:00:00" } }
```

## The description of the party

[`PartyClientFeatureDriver`](PartyClientFeatureDriver.cs) announces the clients of each local party (the root and the tenant
domains) in its description (`PartyDescription.ClientApplications`, see the description of a party in
[CK.AppIdentity](../CK.AppIdentity/README.md)). The description of a client (`PartyClient.Description`) is assembled from
its features (`ClientFeature.ContributeDescription`): its request path (the feature that serves it) and its facts. A
client that its party doesn't serve (no request path) is not announced.

## The facts of a client

A type that a client is built from states facts about it with
[`[PartyClientFact( key, value )]`](PartyClientFactAttribute.cs) (repeatable, not inherited, the value is optional): a
TypeScript package that is an approval page states `[PartyClientFact( "Enlistment", "app-identity/enlist" )]` (the path of
the page), an administration application `[PartyClientFact( "Admin" )]`. The engine that builds a client unions the facts
of the types the client is built from, once per build (the TypeScript engine does it for the client applications, from
their selected packages), and its build feature contributes them to the description. The result is a
[`ClientApplicationFacts`](../CK.AppIdentity.Abstractions/ClientApplicationFacts.cs), a multimap (a key has a set of
values, the union is associative, commutative and idempotent): the `Facts` of the client's description, announced with
it. Each consumer decides what it accepts for a key. Nothing is configured, nothing is computed at run time: what a
client is comes from what it is built from.
