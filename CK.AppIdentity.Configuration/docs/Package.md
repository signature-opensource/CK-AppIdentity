The configuration of an application identity: the "AppIdentity" section of an application (its local party, its
remotes and its tenant domains) and its configuration models. Built on CK.ConfigurationReader.

`AppIdentityConfiguration` is the root: its `Local` (`LocalPartyConfiguration`), its `Remotes` (`RemotePartyConfiguration`)
and its `Tenants` (`TenantConfiguration`), keyed by their party name. The parties declare their features by their keys
("AuthCenter": true, or a section; false turns off a feature allowed by default), read in their own section and in the
"Defaults" above them.

See the [README](https://github.com/signature-opensource/CK-AppIdentity/blob/stable/CK.AppIdentity.Configuration/README.md).
