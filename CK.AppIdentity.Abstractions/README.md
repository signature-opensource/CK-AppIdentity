# Application identity

The configuration of an application identity, its resolution and the running model built from it: its parties, their
file stores and the contracts of their components. [CK.AppIdentity](../CK.AppIdentity/README.md) is the runtime: it
resolves the configuration of the application, creates its store and builds the running model.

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
case insensitive file systems. For the layout of the file stores, see [The FileStore](#the-filestore).

## The resolution

`AppIdentityConfiguration` is what is written: its names are not resolved. `AppIdentityResolution.Resolve` resolves
it: the names of the application (the `HostDefaults` of the host: its application name, its environment, its content
root), the names of the remotes and of the tenant domains, their full names and their unicity, the instances of the
templates, where the store is (a `StoreLocation`) and the strictness. `AppIdentityResolution.TryResolveNames` resolves
the names only (to initialize the `CoreApplicationIdentity` at start).

The resolution doesn't touch the file system: the engine resolves the configuration of each App at build time, and the
`ApplicationIdentityService` of CK.AppIdentity resolves it in its constructor (an invalid configuration throws), then
creates the store.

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

## The running model

The running model is built from the `AppIdentityConfiguration` and nothing else: an identity object exists because a
configuration section described it, or because it was added dynamically at runtime through the same configuration shape.

The resulting `IApplicationIdentityService` obtained is a "nearly" immutable object: configured Parties
are immutable but this can be extended by "dynamic parties". These dynamic parties are then also
immutable and, in the case of a `ITenantDomainParty` can also be extended by dynamic `IRemoteParty`. 

### The parties

![Application Identity Model](docs/ApplicationIdentityModel.png)

`ITenantDomainParty` is the only type that is both owned and local: it belongs to the service **and**
holds remotes of its own. `IApplicationIdentityService` is local but owned by nobody, and it is an
`ISingletonAutoService`, so it is resolved rather than constructed.

This model is "totally typed", there is no need for any property to be cast into a more precise
type: `IRemoteParty.Configuration` is its `RemotePartyConfiguration`, `ITenantDomainParty.Configuration` its
`TenantConfiguration`, `IApplicationIdentityService.Configuration` the `AppIdentityConfiguration` and
`ILocalParty.LocalConfiguration` the `LocalPartyConfiguration` of a local party (its `"Local"` section). These are what is
written: the names of the parties are resolved (`IParty.DomainName`, `IParty.PartyName`, `IParty.EnvironmentName`,
`IParty.FullName`), and the instance of a template has its template and its instance (`IRemoteParty.Template`,
`IRemoteParty.Instance`, `ITenantDomainParty.Template`, `ITenantDomainParty.Instance`).

The identity of a party across the System is its `FullName`: it is unique, and the keys of the party are bound to it.
It is the identity of the party when it calls another one, or when it receives a command directly (the caller party of
the authentication information). A party that has an actors database maps it to an actor where it needs one (the
PartyActor of CK.DB.AppIdentity): no actor identifier is distributed across the System.

## The FileStore

An [`IFileStore`](IFileStore.cs) is simply a local directory in the file system. The file's physical path
is exposed (it's simple and transparent): Features can use basic file and directory management APIs to
exploit them.

These directories are automatically created and made available and are machine-dependent: by default, they are in the
[Environment.SpecialFolder.LocalApplicationData](https://stackoverflow.com/a/9709394/190380)/CK-AppIdentity folder:
-	On Windows : C:\Users\username\AppData\Local\CK-AppIdentity
-	On Linux: /home/username/.local/share/CK-AppIdentity
 
This means that these directories are, in effect, shared by different applications using CK-AppIdentity on the same machine...
And this is perfectly deliberate! It may seem surprising, but this choice allows :

- Unify (at last!) application working directories. Whether it's a Web application, a console or something else,
  the "ACMELogistics/EN/$Portal" Party is necessarily unique (in the logical sense, not necessarily at all times, given
  application recycling and other artifacts). It doesn't matter how it's positioned on the file system: host (exe) applications
  can be moved freely.
- The ability to move Tenants between different hosts, whether they're on the same machine or transferred to another host: all
  application data for a local Tenant must be stored in its LocalFileStore.

This requires applications using CK-AppIdentity to use this directory as the root of all their "application data".

Each Party has a **SharedFileStore** which is accessible to all Parties running on the same machine. RemoteParty are Parties:
their SharedFileStore is a cache that is used to manage information related to that Remote (independently of any local Party).
Typically, this is where you'll find a Remote's public keys.

If different local applications (different processes) interact with the same remote, then the work of obtaining public keys
will be "mutualized": this directory is a cache that **can be updated by any of the local applications** as they interact with it.

Since the files of a store can change under a reader, they are read and written through the store:
- `WriteAllBytes` (or `WriteAtomically`) replaces a file atomically: a reader sees the previous file or the new one,
  never a partial one.
- `ReadAllBytes` (or `OpenReadStream`) opens the file shared for reading and deleting: on Windows, a reader that doesn't
  share the deletion prevents the file from being replaced or trashed. Code outside the store (a test, a tool) reads
  with [`StoreFileReader`](StoreFileReader.cs).
- A file listed in a folder can be gone when it is read: `TryReadAllBytes` returns null for a file that is gone.
  It is not an invalid file, it must not be treated like one (a list of files is read again instead).

Each LocalParty exposes a **LocalFileStore**: this space is dedicated to information that is (and should be) of interest only to
the local Party. 

In theory, it doesn't matter how these directories are structured on the file system (hash codes could be used, for example).
However, we believe that these stores should be easy to understand. In practice, we have decided that the environment ("#Dev",
"#Prod", etc.) should form the first level. Then, naturally, we exploit the Domain and its potentially hierarchical path, followed
by the $PartyName: this directory is the **SharedFileStore**.

Because the SharedFileStore path is derived from the Party's FullName, FullNames are unique regardless of the case:
two Parties whose names differ only by case cannot coexist, so they can never share the same directory on a case
insensitive file system (typically Windows). Once this is guaranteed, the `IParty.FullName` (a `NormalizedPath`) can
safely be compared with its ordinal (case sensitive) equality.

The **LocalFileStore** is inside the **SharedFileStore** of the Party: it is the "*-Local*" folder. This results in a rather readable structure.
Here's a very simple example (with a test store root, which explains why we're not in %LOCALAPPDATA%) with two Parties in the same "Test" domain.

```
TestStore/
├── .gitignore                                            <- "*": a store is never committed
└── #Dev/                                                 <- the environment is the first level
    └── Test/                                             <- then the Domain and its path
        ├── $Listener/                                    <- SharedFileStore of Test/$Listener
        │   ├── -Local/                                   <- its LocalFileStore
        │   │   └── Keys/
        │   └── Identity.<seq>.trust                      <- a file written by a feature
        └── $Sender/                                      <- SharedFileStore of Test/$Sender
            └── -Local/
```

The presence of "-Local" in the 2 Party directories indicates that they both run on the same machine. While a local party
runs, its process holds the lock file "-Local/$Lock.Party": a local party runs in one process at a time (see
[CK.AppIdentity](../CK.AppIdentity/README.md#one-process-per-local-party)). The ".trust" file is
what a key management feature stores in the SharedFileStore of the remote "$Listener": the pinned identity of that remote.
For an example of such a feature, see
[CK.AppIdentity.KeyManagement](https://github.com/signature-opensource/CK-AppIdentity-Transport/tree/stable/CK.AppIdentity.KeyManagement)
in the CK-AppIdentity-Transport repository, which is built on this package.

## And here come the Features...

These objects don't do more by themselves than being what they are. This can be seen as a "configurable
structure" on which the "Features" come into play. Features can decorate any of these objects and carry
the actual functionalities like managing the Key store of a Remote party, exposing the Google API of
a Google external Remote, etc.

This package only exposes how a party carries them (`IParty.AddFeature`, `GetFeature<T>` and
`GetRequiredFeature<T>`). The feature drivers that create and configure them are implemented by `CK.AppIdentity`,
which depends on this package: see its [Features](../CK.AppIdentity/Features/README.md) documentation.

## The party components

[`IPartyComponent`](PartyComponents/IPartyComponent.cs) marks a configurable component of a party: a feature driver
([`IApplicationIdentityFeatureDriver`](PartyComponents/IApplicationIdentityFeatureDriver.cs)) or a feature of a client
of a party ([`IPartyClientFeature`](PartyComponents/IPartyClientFeature.cs)). A party component is configured in its
party's configuration and can receive options from other packages.

These are the two levels of the CKomposable configuration that have configurable packages (the configurable types
themselves are declared in CK.Abstractions, see
[its configuration](https://github.com/signature-opensource/CK-Abstractions/blob/stable/CK.Abstractions/Configuration/README.md)).
Each level has its configurable packages (a package decorated by the attribute of its level), their options (packages
configured in the section of their owner) and an owner kind (what the options of the level attach to):

| Level | Configurable package | Option attribute | Owner kind | Built by |
|---|---|---|---|---|
| Party features | [`[PartyFeature]`](PartyComponents/PartyFeatureAttribute.cs) | [`[PartyFeatureOption]`](PartyComponents/PartyFeatureOptionAttribute.cs) | [`IApplicationIdentityFeatureDriver`](PartyComponents/IApplicationIdentityFeatureDriver.cs) | the AppIdentity engine, per party |
| Client features | [`[PartyClientFeature]`](PartyComponents/PartyClientFeatureAttribute.cs) | [`[PartyClientFeatureOption]`](PartyComponents/PartyClientFeatureOptionAttribute.cs) | [`IPartyClientFeature`](PartyComponents/IPartyClientFeature.cs) | the AppIdentity engine, per client of a party |

An option implements [`IPartyComponentOption<TOwner>`](PartyComponents/IPartyComponentOption.cs) and is decorated with
the option attribute of its level (its name, opt-in or `OptOut = true`). A client also states facts about itself with
[`[PartyClientFact]`](PartyComponents/PartyClientFactAttribute.cs) (a key and an optional value).

These declarations hold no logic: the engine of CK.AppIdentity, the App builder (CK.AppBuilder) and the tools (the
configurator) give them their meaning. See
[the options of the party components](../CK.AppIdentity/PartyComponentOptions/README.md).

