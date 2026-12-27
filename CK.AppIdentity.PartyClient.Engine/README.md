# CK.AppIdentity.PartyClient.Engine

The engine of the "PartyClient" feature ([CK.AppIdentity.PartyClient](../CK.AppIdentity.PartyClient/README.md)): the
clients of the root party of each App, at build time. It is a plugin of the AppIdentity engine
([CK.AppIdentity.Engine](../CK.AppIdentity.Engine/README.md)): it builds on the root party that its App builder
contributor exposes, and on the check of the party components that its engine returns in each App.

## The clients of the Apps ("ckonf.jsonc")

[`PartyClientAppBuilderContributor`](PartyClientAppBuilderContributor.cs) takes the `AppIdentityAppBuilderContributor` (a
constructor parameter: it runs after it) and reads the clients of the root party of each App
(`AppIdentityAppBuilderContributor.Parties`):

- **the clients are read by their model** ("AppIdentity:Local:PartyClient:{Name}", `PartyClientConfiguration`), as the
  run time reads them: an invalid client, a client declared in a "Defaults", is a build error. `"PartyClient": false`
  is a party without clients.
- **each client has its type set**, named after the client (`MiniApp`): the `Types` and `ExcludedTypes` of its section,
  compile time keys, computed inside the types of the App: a client that adds a type that the App excludes is an
  error, and a client can't have the name of a local party.
- **the Compile views:** the type of a feature of a client is found by its name among the configurable types of the App.
  When its model has `[Compile]` values, its Compile view is read from its section and its Compile keys are burnt. The
  contributors receive it, they never read the section: `DeclaredClient.GetCompileView<TModel>( featureName )`. What the
  configuration enables is known too: `DeclaredClient.IsOptionEnabled( featureName, optionType )`.
- **the clients are exposed** (`Clients`, their `Party`, their `Model`, their `Features` by name, their `TypeSet`) to the
  contributors that build them: the contributor of a build feature ("NgApp") takes this one in its constructor and calls
  `DeclaredClient.SetHandled( "NgApp" )`; a client has one build feature. A declared client that no contributor builds
  is an error: "No package builds the client...".
- **a client is an anchor** of the restrictions of the client features and their options: its section kind is "Client"
  (`SectionKinds`), and the models of the client features and of their options are read there (`ResolveModel`).
- **the architecture:** each client has its section in the host's `architecture.md` ("The client 'App' of '$Front'"): its
  type set, its features, their options and their compile time choices.

## The types drive: the check of the clients

`PartyClientFeatureDriver` carries `[PartyClientEngine]`: its engine
([`PartyClientEngineAttributeImpl`](PartyClientEngineAttributeImpl.cs)) takes the `PartyConfigurationCheck` of the App
(the product of the engine of CK.AppIdentity) and checks the clients that the root party declares, for each checked
party (each instance of a fleet App):

- a key that declares a client feature, or an option of a feature's section (`true` or a section), must name a member of
  the type set of the client: a key doesn't bring its type in;
- the features that a client has (its declared members and its opt-out members that are not turned off) follow the rules
  of the run time (`PartyComponentDirectory.CheckScope`), with the drivers of its party as their outer scope; an option
  may require a feature of the party, another feature of the client, or an option of one of them.

The run time applies the same rules at start (`PartyClientFeatureDriver`).
