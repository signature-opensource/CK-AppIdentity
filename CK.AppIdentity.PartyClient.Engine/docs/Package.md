The engine of the "PartyClient" feature (CK.AppIdentity.PartyClient): the clients of the root party of each App.

`PartyClientAppBuilderContributor` (an App builder contributor that takes the one of CK.AppIdentity.Engine) reads the
clients of the root party ("AppIdentity:Local:PartyClient"), gives each one its type set, reads the Compile views of its
features and exposes them (`Clients`) to the contributors that build them. The engine of `PartyClientFeatureDriver`
checks the scopes of the clients at build time: the types drive.

See the [README](https://github.com/signature-opensource/CK-AppIdentity/blob/stable/CK.AppIdentity.PartyClient.Engine/README.md).
