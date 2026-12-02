Wires the application identity into a host: `AddApplicationIdentityServiceConfiguration` initializes
`CK.Core.CoreApplicationIdentity` from the configured "AppIdentity" singleton of the application (its
`AppIdentityConfiguration`), with the defaults of the host.

It also ships the MSBuild targets of the "#Dev" folder of a development solution (the parties' manifests and the
generated `#Dev/Start.ps1`).
