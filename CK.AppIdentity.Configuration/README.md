# Application identity model configuration

The goal of this configuration is to be the single central point of configuration for an application (called a Party)
and its peers and to "carry" all the communication and interaction services with them:
- It is as simple as possible to configure.
- Once initially configured, no configuration change is possible during the execution **for what has been configured**.
- Dynamic parties are supported (these are the non initially configured beasts).

Application identity may be the only aspect that requires an explicit configuration. Any other aspect
can have a default behavior, but the remote parties an application interacts with, and how it interacts
with them, can hardly exist without configuration.

> One should be able to understand the role of an application and its interactions with the external world
by looking at its configuration.

The [configuration samples](docs/Samples.md) introduce the basic concepts of CK.AppIdentity step by step: remote
parties, which side is the client and which is the server, tenant domains, the "Local" sections and the "Defaults"
sections.

## The "AppIdentity" section

The configuration of an application is its `"AppIdentity"` section: the `AppIdentityConfiguration` configurable
singleton (`[ConfigurableSingleton( "AppIdentity" )]`), read once at start by the generated code. Its models are
configuration models of CK.ConfigurationReader: the keys they describe are read strictly (an unknown key is an error), the
other keys of a party are its **feature keys** (the `ConfigurationSlots Features` of `LocalPartyConfiguration` and
`RemotePartyConfiguration`).

```jsonc
"AppIdentity": {
  "FullName": "Sample/$Back",
  "Defaults": { "KeyManagement": true },          // Pulled by the parties below (their features).
  "Local": { "HttpEndpoint": { ... } },           // The local party: the application.
  "Remotes": { "Front": { "Address": "..." } },   // The remotes, keyed by their party name.
  "Tenants": { "Acme": { "Local": { ... } } }     // The tenant domains, keyed by their party name.
}
```

| Key | Where | Description |
|-----|-------|-------------|
| `FullName` | root, remotes, tenants | `"Domain/$Party/#Environment"`. The party and the environment can be omitted. |
| `DomainName`, `PartyName`, `EnvironmentName` | root, remotes; `DomainName`, `EnvironmentName` for a tenant | The parts of the full name, when `FullName` doesn't give them (`DomainName` cannot be used with `FullName`). |
| `Local` | root, tenants | The local party (`LocalPartyConfiguration`): the application, or the tenant. |
| `Remotes` | root, tenants | The remotes (`RemotePartyConfiguration`), keyed by their party name without `$` (`"Front"`). A remote is in the domain and the environment of its level unless it writes them; its `PartyName` is its key unless it writes one. |
| `Tenants` | root | The tenant domains (`TenantConfiguration`), keyed by their party name: the party of a tenant is its key, the last part of its domain, `"{the domain of the application}/{key}"` unless it writes its `DomainName`. A tenant has `Local`, `Defaults` and `Remotes`, no `Tenants`. |
| `Address` | remotes | Where the remote can be reached (a value per deployment: `[ConfigurationPerDeployment]`). The party that declares the address initiates the communication (the client); the other side listens (the server). |
| `InstanceCount`, `Instances`, `MaxInstanceCount` | remotes, tenants | Make the entry a template: see [the templates](#the-templates-of-parties). |
| `PublicUrl` | `Local` | The public URL of a local party: the one it states in its description, when its endpoints are not reached directly (a reverse proxy). |
| `Defaults` | root, `Remotes`, tenants | The bag of the values that the parties below pull: see [the defaults](#the-defaults). |
| *a feature name* | `Local`, remotes, `Defaults` | The declaration of a feature (case insensitive): `true` or its section declares it, `false` turns off a feature allowed by default; the settings of the feature and of its options are in its section. |
| `StrictConfigurationMode` | root | Whether warnings are errors (see [below](#strictly-checking-the-configuration-or-not)). |
| `StoreRootPath` | root | When not configured, the store is private and defaults to `AppIdentityConfiguration.DefaultStoreRootPath` (the `CK-AppIdentity` folder in `Environment.SpecialFolder.LocalApplicationData`); a host in Development that runs from a solution uses the `#Dev/Store` of the solution instead (`IApplicationIdentityService.IsDevStore`). A relative path is resolved against the content root of the host (`IHostEnvironment.ContentRootPath`): the store is private (`IsRelativeStore`). A fully qualified path is a shared store. Whatever its place, the root of a store has a `.gitignore` file (`*`, written when missing): a store holds private keys and trust anchors, it is never committed. |
| `TrashBinRetention` | root | How long trashed files are kept: a `TimeSpan` like `"7.00:00:00"` (the default, 7 days). |

The model of the "PartyClient" feature (CK.AppIdentity.PartyClient) is here too: `PartyClientConfiguration`, the
clients of a local party (`ClientConfiguration` entries: a type set and the client features as slots of kind "Client").
The AppIdentity engine reads it at build time as the run time does: the type sets of the clients, the contributors that
build them.

The keys of a remote that start with `$` are refused: such keys are the markers of the configuration files (`$LOCK`,
`$PER_DEPLOYMENT`, `$schema`).

The DomainName, PartyName and EnvironmentName are strictly defined
(see [CK.Core.CoreApplicationIdentity](https://github.com/signature-opensource/CK-Core/tree/stable/CK.Core/CoreApplicationIdentity)).

The FullName identifies a Party: it must be unique **regardless of the case**. "AcmeCorp/$Trolley1/#Production" and
"acmecorp/$trolley1/#production" denote the same Party, so a configuration that defines both is invalid, and a dynamic
party whose name differs only by case from an existing one is rejected. This is stricter than CoreApplicationIdentity
(which only states that the DomainName is case sensitive) and avoids clashes between the Parties' file stores on
case insensitive file systems. The file stores belong to the running model, which is built on this package: for their
layout, see [The FileStore](../CK.AppIdentity.Abstractions/README.md#the-filestore) in CK.AppIdentity.Abstractions.

## The resolution

`AppIdentityConfiguration` is what is written: its names are not resolved. The `ApplicationIdentityService` of
CK.AppIdentity resolves it in its constructor (an invalid configuration throws): the names of the application (the
defaults of the host: its application name and its environment), the names of the remotes and of the tenant domains,
their full names and their unicity, the instances of the templates, the store and the strictness. The resolution is
internal; the auto-configure of CK.AppIdentity.Hosting resolves the names only (to initialize the
`CoreApplicationIdentity`), and the engine resolves the configuration of each App at build time.

For the tests and the tools, `AppIdentityConfiguration.Create( monitor, IConfigurationSection )` and
`AppIdentityConfiguration.Create( monitor, Action<MutableConfigurationSection> )` read an `"AppIdentity"` section (the
model is described by reflection): an application receives its configured singleton.

## The defaults

A `"Defaults"` section is a bag: it holds the values that the parties below it pull, and nothing else reads it.

- The configuration of a **local party** (the application, or a tenant) is its `"Local"` section.
- The configuration of a **remote party** is its own entry of `"Remotes"`.
- A feature of a party is read in its own section first, then in the `"Defaults"` of the levels above it, the nearest
  first: the declaration of a feature is the nearest one, its model is read key by key along the levels (the nearest
  value wins). The `"Defaults"` of a level apply to the sections below it, not to the level's own keys:
  `"AppIdentity:Defaults"` applies to the root's `"Local"`, its remotes and its tenants; `"Remotes:Defaults"` to the
  remotes of its level only.
- A value of a party itself can't come from a `"Defaults"` when it is the value of one party (`[ConfigurationNoDefaults]`:
  its names, its `Address`, its `PublicUrl`, the instance keys).

```jsonc
"AppIdentity": {
  "FullName": "Acme/$App",
  "Defaults": { "KeyManagement": true },                // For all the parties below, the root's "Local" included.
  "Local": { "AuthCenter": true },                      // The application: KeyManagement and AuthCenter.
  "Remotes": {
    "Front": { "Address": "..." },                      // KeyManagement.
    "Box": { "KeyManagement": false }
  }
}
```

The readings are tracked: at the end of its start, the application reports the values of the `"Defaults"` that nobody
read (see CK.AppIdentity): a value that a party can't take from a `"Defaults"` is an error, an unknown feature or an
unknown key of a feature is a warning (an error in strict mode), a value that every party below overrides (or a feature
that no party below has) is a warning.

## The templates of parties

An entry of `"Remotes"` or of `"Tenants"` with `"InstanceCount": n`, `"Instances": [ "Paris", "Lyon" ]` or
`"MaxInstanceCount": n` is a template (the `ConfigurationTemplate` of CK.Configuration): it is a remote or a tenant domain
per instance, its placeholders resolved (`{Index}`, 1-based, `{Name}`, `{n+Index}`). The instances are then ordinary
parties, with their template and instance (`IRemoteParty.Template`, `IRemoteParty.Instance`, `ITenantDomainParty.Template`,
`ITenantDomainParty.Instance`).

```jsonc
"Remotes": {
  "Trolley-{Name}": { "InstanceCount": 3, "Address": "tcp:10.0.0.1:{37300+Index}" }, // three remotes
  "Worker-{Name}": { "InstanceCount": 2, "MaxInstanceCount": 4 }                       // two remotes, at most four
},
"Tenants": {
  "Shop-{Name}": { "Instances": [ "Paris", "Lyon" ] },                                 // two tenant domains
  "{Name}": { "DomainName": "Sample/Customers/{Name}", "MaxInstanceCount": 10 }        // run-time tenant domains
}
```

The party name of a remote template is its `PartyName` (or the party of its `FullName`), otherwise its key: it must use
`{Name}` or `{Index}`. The party name of a tenant template is its key. In the remotes of a tenant template, the
placeholders of the tenant are qualified by `Tenant` (`{Tenant.Name}`, `{n+Tenant.Index}`); a remote of a tenant template
whose name uses `{Tenant.Index}` is an error (the index of a run-time tenant can change, its name can't).

A template with `"MaxInstanceCount"` is Opened: its dynamic instances are not configured.
- **A remote template:** its dynamic instances (`$Worker-3`, `$Worker-4`, named by their index) are accepted at run time
  (see CK.AppIdentity). It is a `RemotePartyTemplate` (`ILocalParty.RemoteTemplates`): `RemotePartyTemplate.MatchDynamic`
  recognizes the full name of a dynamic instance.
- **A tenant template:** its run-time instances are created by the application, each one named by its creator (`Acme`),
  its index kept with it (see CK.AppIdentity). It is keyed `"{Name}"`, with a domain that ends with `/{Name}` (its
  `"DomainName"`, or the default `"{the domain of the application}/{Name}"`; no `"FullName"`): the tenant domain of `Acme`
  is `Sample/Customers/Acme/$Acme`. The template owns its `DomainPrefix` (`Sample/Customers`): no other party of the
  System has its domain directly under it (checked by the central configuration). It is a `TenantDomainTemplate`
  (`IApplicationIdentityService.TenantTemplates`): `TenantDomainTemplate.GetFullName` gives the full name of an instance
  name.

## Strictly checking the configuration (or not)

A `StrictConfigurationMode` boolean property drives whether warnings must be considered as errors.
This defaults to false only when environment name is "#Dev" (the default, non configured environment
name) but can always be explicitly configured at the root configuration level.

The goal is to be strict but some configuration may emit annoying warnings. When this happens,
the global approach is to temporarily set the `StrictConfigurationMode` to false and to consider
those annoying warning as "bugs" that must be fixed by emitting an Info instead of a Warn. Once done,
strict mode can be set back to true.

## Dynamic parties

`ILocalParty.AddMultipleRemotesAsync` and `ILocalParty.AddRemoteAsync` take a callback that configures a `"Remotes"`
section keyed by name (`c["Back:Address"] = "..."`), anchored below the local party: the `"Defaults"` above it apply.
The `MutableConfigurationSection` of [CK.Configuration](https://github.com/signature-opensource/CK-Configuration/blob/stable/CK.Configuration/README.md)
acts as the builder of the immutable configuration.

The "runtime" model is initialized from the configuration. It is described by
[CK.AppIdentity.Abstractions](../CK.AppIdentity.Abstractions/README.md), which depends on this package.
