The implementation of the application identity model: `ApplicationIdentityService`, the singleton hosted lifecycle
service that implements `IApplicationIdentityService`.

It is the local party at the root, with dynamic parties added and destroyed at runtime. `ApplicationIdentityFeatureDriver`
is the base class of the feature drivers, and the public `MicroAgent` serializes every mutation.

`AppIdentityHost.InitializeCoreIdentity` initializes the `CoreApplicationIdentity` of the host from its party (the
generated `ICKomposableMap.ConfigureHost` calls it), and the build targets of this package create the "#Dev" folder of a
development solution (the manifests of its parties, `Start.ps1`).
