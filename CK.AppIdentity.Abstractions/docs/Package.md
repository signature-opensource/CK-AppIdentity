The application identity: the "AppIdentity" section of an application (its local party, its remotes and its tenant
domains), its resolution, and the running model built from it (its parties, their file stores and their features).
Built on CK.ConfigurationReader.

`AppIdentityConfiguration` is the root: its `Local` (`LocalPartyConfiguration`), its `Remotes` (`RemotePartyConfiguration`)
and its `Tenants` (`TenantConfiguration`), keyed by their party name. The parties declare their features by their keys
("AuthCenter": true, or a section; false turns off a feature allowed by default), read in their own section and in the
"Defaults" above them. `AppIdentityResolution` resolves it without touching the file system.

`IParty` and its specializations `IOwnedParty`, `ILocalParty`, `IRemoteParty` and `ITenantDomainParty`;
`IApplicationIdentityService` is the local party at the root. Every party exposes an `IFileStore` (`SharedFileStore`, and
`LocalFileStore` for local parties) and carries features (`AddFeature`, `GetFeature`, `GetRequiredFeature`). The contracts
of the party components: `IPartyComponent`, `IPartyComponentOption<TOwner>`, and `[PartyFeature]` with
`[PartyFeatureOption]` (the client features are CK.AppIdentity.PartyClient's).
