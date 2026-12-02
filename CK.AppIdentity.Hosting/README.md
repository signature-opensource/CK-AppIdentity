# CK.AppIdentity.Hosting

One extension method. It initializes `CoreApplicationIdentity` from the configured `"AppIdentity"` singleton of the
application (the `AppIdentityConfiguration` of [CK.AppIdentity.Configuration](../CK.AppIdentity.Configuration/README.md)).

```csharp
public static HostApplicationBuilder AddApplicationIdentityServiceConfiguration( this HostApplicationBuilder builder,
                                                                                 string? contextDescriptor = null )
```

It extends the `HostApplicationBuilder` of a host: a party is a Generic Host (its web servers are the "HttpEndpoint"
feature, see CK.AppIdentity.HttpEndpoint), and a builder created inside a running host (the web application of an
endpoint) must not initialize the identity.

## What it actually does.

The work is deferred, not done at call time: the method registers a callback through `AddAutoConfigure`,
and that callback runs later, once the services of the application are registered. It then

1. takes the `AppIdentityConfiguration` instance registered in `builder.Services` (the configured singleton that the
   generated code registers, before the auto-configures run),
2. resolves the names of the application with the defaults of the host (`HostDefaults.FromHost`: its application name
   and its environment),
3. copies the triplet into `CoreApplicationIdentity` - `DomainName`, `PartyName`, `EnvironmentName`,
   plus the `ContextDescriptor` - and initializes it.

Nothing is registered: the `ApplicationIdentityService` receives the configured singleton and resolves the whole
configuration itself. Without a configured singleton, the callback logs a warning; with invalid names, an error: in both
cases `CoreApplicationIdentity` stays untouched.

## Two behaviours worth knowing before you call it.

**It is idempotent, and the last `contextDescriptor` wins.** Calling it twice is supported: the second
call does not register a second callback, it only replaces the descriptor - and logs an `Info` naming
both values when they differ. Once `CoreApplicationIdentity` is initialized the replacement is skipped
entirely, since it could no longer have an effect.

**Losing the race is a warning, not a failure.** The identity is configured through
`CoreApplicationIdentity.TryConfigure`, so if something initialized it earlier, this method logs

> Unable to configure CoreApplicationIdentity since it is already initialized: '...'

The application still gets its `ApplicationIdentityService`; what it loses is the process-level identity matching it.
When that matters, this call has to come before whatever initialized the identity first.

`contextDescriptor` defaults to the path of the application (the first command line argument). It describes the
running context, not the running instance (the `ContextualId` of the `CoreApplicationIdentity` is computed from it and
must be stable across restarts; the instance is its `InstanceId`). The arguments are not part of it: the descriptor
is logged and exported with the logs (in the identity card of the process), and arguments can carry secrets
(`--ConnectionStrings:Db="...;Password=..."`). A descriptor given explicitly is used as is.

## Getting the identity service itself.

The `ApplicationIdentityService` arrives on its own, because it is declared `ISingletonAutoService` and the StObj map
carries it, with the configured singleton. So in an application the call below is all there is:

```csharp
builder.AddApplicationIdentityServiceConfiguration();

var app = builder.CKBuild( map );
```

Two details in there are load-bearing. `CKBuild` rather than `Build`, because it is what runs the
`AddAutoConfigure` callback this method registered - without it the identity is never configured. And
`CKBuild( map )` **with the map**: the map is what makes the auto-service discovery happen, and
therefore what registers the configured singleton, the identity service and hooks its hosted lifecycle. Both come from
`CK.Monitoring.Hosting`.

Once the host is built, `IApplicationIdentityService` resolves like any other singleton, and
`InitializationTask` is what to await if you need the features ready.

### Without a map, you register it yourself.

Some tests build a host through `CKBuild()` with no map. There is then no discovery: the configuration and the service
are registered by hand. CK.Testing.AppIdentity does it (`AddAppIdentityConfigurationForTests` reads the "AppIdentity"
section of the builder's configuration, `AddApplicationIdentityForTests` registers the service and the feature drivers):

```csharp
builder.Services.AddSingleton( configuration );
builder.Services.AddSingleton<ApplicationIdentityService>();
builder.Services.AddSingleton<IHostedService>( sp => sp.GetRequiredService<ApplicationIdentityService>() );
```

**The last line is the one to get right.** The service is both what you resolve and the hosted
service that initializes it, so both registrations have to yield the *same* instance - hence the
factory. Writing `AddSingleton<IHostedService, ApplicationIdentityService>()` instead builds a second
instance: the hosted one initializes, the one you resolve never leaves its initial state, and nothing
reports it anywhere.

With no host at all, the service takes its configuration directly and starts through the
`IHostedService` cast:

```csharp
var c = AppIdentityConfiguration.Create( monitor, s => s["FullName"] = "Test/$App" )!;
var identity = new ApplicationIdentityService( c, new SimpleServiceContainer() );
await ((IHostedService)identity).StartAsync( default );
await identity.InitializationTask;
```

## The "#Dev" folder of a development solution.

The `#Dev` folder holds the development data of a solution, at the root of its git working folder. It is automatic:
nothing to commit, nothing to configure.
- **The build of each party creates it** (with a `.gitignore` that is `*`: git ignores its content), writes the party's
  manifest `#Dev/Parties/<Project>.json` (its project folder, its executable) and copies the generated scripts in `#Dev`
  (`Start.ps1`). They are generated: don't edit them. This package ships these MSBuild targets (`buildTransitive`): they
  reach every project that references it, directly or transitively.
- **A party in Development uses `#Dev/Store`** when it doesn't configure its `StoreRootPath` (see
  [CK.AppIdentity.Configuration](../CK.AppIdentity.Configuration/README.md)): its identity keys, its pinned remotes, its
  running status. Deleting `#Dev/Store` resets the identities of the parties.

The git working folder is the closest folder above the project with a `.git` folder (a main checkout) or a `.git` file (a
linked worktree, a submodule): the same rule as `LocalDevSolution.SolutionFolder` (CK.ActivityMonitor) at run time. Each
worktree has its own `#Dev`. A build outside a git working folder (a downloaded source archive) does nothing, and
`<CKAppIdentityDevFolder>false</CKAppIdentityDevFolder>` opts a project out.

**A project is a party** when its `CKAppIdentityParty` property is `true`. The host package CK.AppHost (CK-AspNet) sets
it in the host project that references it: in an App/Builder/Host solution, the party is the host. A project that doesn't
use CK.AppHost sets `<CKAppIdentityParty>true</CKAppIdentityParty>` itself.

**`#Dev/Start.ps1`** starts all the parties at once, in their own window, in the Development environment
(`DOTNET_ENVIRONMENT`), and waits until they are ready:
- **The readiness:** each party's `DevRunningStatus.json` (written by the "DevRunningStatus" feature of
  [CK.AppIdentity](../CK.AppIdentity/README.md) in the party's folder of `#Dev/Store`) says `Ready`. Then its client
  applications are served. A client application that has an `Error` (its dev server failed) stops the wait with that
  error.
- **Then it prints their URLs, and opens the browser** on the default client application. It also prints what an
  operator must do for a party: the `Pending` messages of the sections of its `DevRunningStatus.json` (a party that waits
  for an approval is ready, its approval is pending).
- **Enter stops the parties like Ctrl+C** in their window: a hidden helper attaches to their console. A party that
  doesn't exit in time is killed with its process tree.
- **Unless `-SkipBuild`,** it builds the parties first (the TypeScript integration of the build installs the packages of
  the client applications when needed).
- **A fleet is started once per configured instance:** a host whose `appsettings.json` has `"InstanceCount"`,
  `"Instances"` or `"MaxInstanceCount"` is started with `--Instance=<Name>` for each of its configured instances
  (CK.AppHost chooses the instance from it); a started party is followed by its process (the instances share their
  content root). The dynamic instances of an Opened fleet are started by hand (`dotnet run -- --Instance=3`).
- **`-NoBrowser`** doesn't open the browser; **`-Timeout`** sets the seconds to wait (180 by default).

The parties' status files require the `#Dev` environment and the `#Dev/Store` (no configured `StoreRootPath`).

## Requires.

- `CK.AppIdentity`, which brings the configuration types transitively, and `CK.Monitoring.Hosting` for
  `AddAutoConfigure` and the builder monitor.
