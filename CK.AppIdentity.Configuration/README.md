# Application identity model configuration

The goal of this configuration is to be the single central point of configuration for an application (called a Party)
and its peers (its Parties) and to "carry" all the communication and interaction services with its parties:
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

## Configuration keys

| Key | Where | Description |
|-----|-------|-------------|
| `FullName` | root, parties | `"Domain/$Party/#Environment"`. The party and the environment can be omitted. |
| `DomainName`, `PartyName`, `EnvironmentName` | root, parties | The 3 parts of the full name, when `FullName` doesn't define them (`DomainName` cannot be used with `FullName`). A party inherits the domain and environment names of its parent. |
| `Parties` | root, tenant domains, groups | The parties. An item with no `PartyName` (nor `FullName`) is a group: its `Parties` are flattened into the enclosing list. An item with no `Address` whose `PartyName` is the last segment of its domain (`"AcmeCorp/$AcmeCorp"`) is a tenant domain; any other item is a remote party. |
| `Address` | remote parties | Where the remote can be reached. The party that declares the address initiates the communication (the client); the other side listens (the server). |
| `Local` | root, tenant domains | The configuration of the local party: the application (or the tenant), see the [samples](docs/Samples.md#the-local-and-the-defaults-configurations). |
| `Defaults` | root, tenant domains, groups | The default values of the parties below this level (its `Local` included): see [the levels and the defaults](#the-structural-levels-and-the-defaults). |
| `PublicUrl` | `Local`, `Defaults` | The public URL of a local party: the one it states in its description, when its endpoints are not reached directly (a reverse proxy). |
| *a feature name* | parties (`Local`, remotes), `Defaults` | The declaration of a feature (case insensitive): `true` or its section declares it, `false` turns off a feature allowed by default; the settings of the feature and of its options are in its section. The party's own key, otherwise the nearest `Defaults` above the party. Any other key of a party is an error (a warning, unless `StrictConfigurationMode`). |
| `DefaultAssembly`, `Assemblies` | parties (`Local`, remotes), `Defaults` | The [`AssemblyConfiguration`](https://github.com/signature-opensource/CK-Configuration/blob/stable/CK.Configuration/README.md#assemblyconfiguration) of CK.Configuration: the "plugins/dynamic extension" assemblies. Combined along the `Defaults` above the party. |
| `StrictConfigurationMode` | root | Whether warnings are errors (see [below](#strictly-checking-the-configuration-or-not)). |
| `StoreRootPath` | root | When not configured, the store is private and defaults to `ApplicationIdentityServiceConfiguration.DefaultStoreRootPath` (the `CK-AppIdentity` folder in `Environment.SpecialFolder.LocalApplicationData`); a host in Development that runs from a solution uses the `#Dev/Store` of the solution instead (`IsDevStore`, see CK.AppIdentity.Hosting). A relative path is resolved against the content root of the host (`IHostEnvironment.ContentRootPath`): the store is private (`IsRelativeStore`). A fully qualified path is a shared store. Whatever its place, the root of a store has a `.gitignore` file (`*`, written when missing): a store holds private keys and trust anchors, it is never committed. |
| `TrashBinRetention` | root | How long trashed files are kept: a `TimeSpan` like `"7.00:00:00"` (the default, 7 days). |

The DomainName, PartyName and EnvironmentName are strictly defined
(see [CK.Core.CoreApplicationIdentity](https://github.com/signature-opensource/CK-Core/tree/stable/CK.Core/CoreApplicationIdentity)).

The FullName identifies a Party: it must be unique **regardless of the case**. "AcmeCorp/$Trolley1/#Production" and
"acmecorp/$trolley1/#production" denote the same Party, so a configuration that defines both is invalid, and a dynamic
party whose name differs only by case from an existing one is rejected. This is stricter than CoreApplicationIdentity
(which only states that the DomainName is case sensitive) and avoids clashes between the Parties' file stores on
case insensitive file systems. The file stores belong to the running model, which is built on this package: for their
layout, see [The FileStore](../CK.AppIdentity.Abstractions/README.md#the-filestore) in CK.AppIdentity.Abstractions.

## The structural levels and the defaults

The root, a tenant domain and a group of parties are **structural levels**: their own keys are only their identity and
their structure (the names, `Parties`, `Local`, `Defaults`, and at the root `StoreRootPath`, `TrashBinRetention` and
`StrictConfigurationMode`). Any other key on a level is an error: nothing is implicitly inherited from a level.

- The configuration of a **local party** (the application, or a tenant) is its `"Local"` section.
- The configuration of a **remote party** is its own entry (a remote has no `"Local"` and no `"Defaults"`).
- A level's **`"Defaults"`** section holds the default values of all the parties below it, its `"Local"` included. A
  value is the party's own key, otherwise the one of the nearest `"Defaults"` above it. `"Defaults"` cannot hold an
  identity or a structure (names, `Parties`, `Local`, `Defaults`, `Address`...).

```jsonc
{
  "FullName": "Acme/$App",
  "Defaults": { "KeyManagement": true },                // For all the parties below, the root's "Local" included.
  "Local": { "AuthCenter": true },                      // The application: KeyManagement and AuthCenter.
  "Parties": [
    { "PartyName": "Front" },                            // KeyManagement.
    { "PartyName": "Box", "KeyManagement": false }
  ]
}
```

**A party declares a feature by its key** (`ApplicationIdentityConfiguration.GetFeatureDeclaration`): `true` or a
section (`"HttpEndpoint": { ... }`) declares it, `false` turns off a feature that is allowed by default. The declaration
is the party's own key, otherwise the one of the nearest `"Defaults"` above it (`HasOwnKey` says whether the party
declares a key itself: a check that refuses a feature on some parties, like a feature of a local party on a remote,
looks at the own keys only, since a `"Defaults"` holds the keys of all the parties below it). The assemblies combine along the levels (`AssemblyConfiguration.Resolve` of CK.Configuration, with its locking). The feature
drivers read a local party in its `LocalConfiguration` and a remote in its configuration. **Nothing reads the
configuration of a party by hand:** its raw sections are internal (their `ConfigurationPath` gives the path for the
messages), the settings of a feature are its model, read key by key along the levels by its driver; the code that runs
before the drivers reads it the same way (`FeatureModelReader.TryReadFeatureModel<TModel>` of CK.AppIdentity).

### The templates of parties

An entry of `"Parties"` with `"InstanceCount": n` or `"Instances": [ "Paris", "Lyon" ]` is a template (the
`ConfigurationTemplate` of CK.Configuration): it is a tenant domain or a remote per instance, its placeholders resolved
(`{Index}`, 1-based, `{Name}`, `{n+Index}`). The instances are then ordinary parties, with their template and instance
(`RemotePartyConfiguration.Template`, `RemotePartyConfiguration.Instance` for the remotes,
`TenantDomainPartyConfiguration.Template`, `TenantDomainPartyConfiguration.Instance` for the tenant domains of an Opened
tenant template).

```jsonc
"Parties": [
  { "FullName": "Shop-{Name}/$Shop-{Name}", "Instances": [ "Paris", "Lyon" ] },          // two tenant domains
  { "PartyName": "Trolley-{Name}", "InstanceCount": 3, "Address": "tcp:10.0.0.1:{37300+Index}" }, // three remotes
  { "PartyName": "Worker-{Name}", "InstanceCount": 2, "MaxInstanceCount": 4 },            // two remotes, at most four
  { "DomainName": "Sample/Customers/{Name}", "PartyName": "${Name}", "MaxInstanceCount": 10 } // run-time tenant domains
]
```

A template whose party name is the last part of its domain, with their placeholders (`"Shop-{Name}/$Shop-{Name}"`), and
that has no `"Address"`, is a **tenant template** (`TenantDomainTemplate.IsTenantTemplate`): one tenant domain per
instance. In its inner templates, its placeholders are qualified by `Tenant` (`{Tenant.Name}`, `{n+Tenant.Index}`); a
tenant template inside a tenant template is an error, and so is a party name inside it that uses `{Tenant.Index}` (the
index of a run-time tenant can change, its name can't).

A template with `"MaxInstanceCount"` is Opened: its dynamic instances are not configured.
- **A remote template:** its dynamic instances (`$Worker-3`, `$Worker-4`, named by their index) are accepted at run time
  (see CK.AppIdentity). Its party name must use `{Name}` or `{Index}`. The configuration keeps it as a
  `RemotePartyTemplate` (`ApplicationIdentityServiceConfiguration.RemoteTemplates`,
  `TenantDomainPartyConfiguration.RemoteTemplates`): `RemotePartyTemplate.MatchDynamic` recognizes the full name of a
  dynamic instance, `RemotePartyTemplate.CreateInstance` creates its configuration.
- **A tenant template:** its run-time instances are created by the application, each one named by its creator
  (`Acme`), its index kept with it (see CK.AppIdentity). It is written with a `"DomainName"` that ends with `/{Name}` and
  the `"PartyName"` `"${Name}"` (no `"FullName"`): the tenant domain of `Acme` is `Sample/Customers/Acme/$Acme`. The
  template owns its `DomainPrefix` (`Sample/Customers`): no other party of the System has its domain directly under it
  (checked by the central configuration). The configuration keeps it as a `TenantDomainTemplate`
  (`ApplicationIdentityServiceConfiguration.TenantTemplates`): `TenantDomainTemplate.GetFullName` gives the full name of
  an instance name, `TenantDomainTemplate.CreateInstance` creates its configuration.

The configuration is provided by the .NET abstraction
[IConfigurationSection](https://learn.microsoft.com/fr-fr/dotnet/api/microsoft.extensions.configuration.iconfigurationsection)
that can originate from multiple configuration providers (the samples are in JSON).

## Mutable and immutable IConfigurationSection helpers (from CK.Configuration).

To manage this lower level of configuration (and guaranty its immutability), we use [CK.Configuration](https://github.com/signature-opensource/CK-Configuration/blob/stable/CK.Configuration/README.md).

A `ImmutableConfigurationSection` is a `IConfigurationSection` that captures once for all the content and path of any other `IConfigurationSection`.

Each application identity objects is bound and exposes its immutable configuration section.

The `MutableConfigurationSection` acts as a builder for immutable configuration and hence is used to
initialize dynamic parties.


### Strictly checking the configuration (or not)

A `StrictConfigurationMode` boolean property drives whether warnings must be considered as errors.
This defaults to false only when environment name is "#Dev" (the default, non configured environment
name) but can always be explicitly configured at the root configuration level.

The goal is to be strict but some configuration may emit annoying warnings. When this happens,
the global approach is to temporarily set the `StrictConfigurationMode` to false and to consider
those annoying warning as "bugs" that must be fixed by emitting an Info instead of a Warn. Once done,
strict mode can be set back to true.


### The Configuration model
A `ImmutableConfigurationSection` successfully analyzed results in multiple objects described below:

![Application Identity Configuration](docs/ApplicationIdentityConfiguration.png)

Two things the diagram makes plain. `ApplicationIdentityLocalConfiguration` is **not** a party
configuration - it derives straight from the base, which is why a `"Local"` section carries settings
and not an identity. And the feature declarations (`GetFeatureDeclaration`) and the `AssemblyConfiguration` sit on the base
class: they are resolved for the parties (a `"Local"`, a remote) and empty for the structural levels (the root and the
tenant domains, whose local party is their `LocalConfiguration`).

This model shows the 3 main types of identity objects:
- **ApplicationIdentity** is the root object.
- It holds a collection of **TenantDomains** and a collection of **Remotes**.
- A **TenantDomain** also holds a collection of **Remotes**.
- All configurations keep their `ImmutableConfigurationSection` internal (`ConfigurationPath` for the messages) and
  expose an `AssemblyConfiguration` that captures possible "plugins/dynamic extension" assemblies.

The "runtime" model is initialized from these configuration objects. It is described by
[CK.AppIdentity.Abstractions](../CK.AppIdentity.Abstractions/README.md), which depends on this package.
