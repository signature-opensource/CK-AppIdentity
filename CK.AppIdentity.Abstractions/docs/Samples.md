# Configuration samples

These samples introduce the basic concepts of the CK.AppIdentity configuration, step by step.
The configuration keys are listed in the [CK.AppIdentity.Configuration README](../README.md).
They show the `"AppIdentity"` section of the configuration of each application.

## The simplest one
An application identity is a triple: DomainName, PartyName, EnvironmentName that are strictly defined
(see [CK.Core.CoreApplicationIdentity](https://github.com/signature-opensource/CK-Core/tree/stable/CK.Core/CoreApplicationIdentity)). The simplest valid configuration is an application without any parties:
```json
"AppIdentity": {
  "FullName": "AcmeCorp/$Trolley1/#Production"
}
```
This is a functional but lonely application. Dynamic parties can then be added to it at runtime and
subsequently destroyed.

In the following examples, Parties are defined statically, in the initial configuration: these are not dynamic
parties and cannot be destroyed.

## Standard ones
A simple application that interacts with 2 remote parties:
```json
"AppIdentity": {
  "FullName": "AcmeCorp/$Trolley1/#Production",
  "Remotes": {
    "LogTower": {
      "DomainName": "CentralHealth/Clients",
      "Address": "148.54.11.18:3712"
    },
    "SigBox": {
      "Address": "155.88.22.22"
    }
  }
}
```
There should be no more than that: Trolley1 sends its logs to a LogTower and can initiate communications
(see below) with the SigBox.

A remote is keyed by its party name. It is in the domain and the environment of the application unless it writes
them: the LogTower is not in the AcmeCorp domain but in the "CentralHealth/Clients" domain. We could have used the
`"FullName": "CentralHealth/Clients/$LogTower"` here.

The SigBox also sends its logs to the same LogTower and knows the Trolley1 but also the Trolley2 and the PickingStation.
```json
"AppIdentity": {
  "FullName": "AcmeCorp/$SigBox/#Production",
  "Remotes": {
    "LogTower": {
      "FullName": "CentralHealth/Clients/$LogTower",
      "Address": "148.54.11.18:3712"
    },
    "Trolley1": {},
    "Trolley2": {},
    "PickingStation": {}
  }
}
```
These 3 remotes have no Addresses: "AcmeCorp/$SigBox/#Production" is a server for these parties
and this is enough for the SigBox, 2 trolleys and one picking station to work together.

Now we want the SigBox to interact with a OneCS application (the supervision and operation portal).
The OneCS application typically lives in the cloud. If the SigBox can be reached from the outside,
we just need to declare the new OneCS remote on the SigBox.

_Notes:_
- From now on, we don't show the LogTower configuration. This is the same for every party
  (if we want to target the same LogTower).
- We also don't specify the EnvironmentName anymore. For the application itself, this defaults to the
  IHostEnvironment.EnvironmentName prefixed with '#': "Development" becomes "#Dev" but a default .NET host
  is in "Production", which gives "#Production" (where `StrictConfigurationMode` is on). The remotes are in
  the environment of the application unless they write one.

The name of this new Party is the same as the DomainName: **"AcmeCorp/$AcmeCorp"**.

When the PartyName is the same as the last segment of the Domain path, this Party conventionally designates the
"domain controller" which is the "default application" (we can call it "$Portal" or "$Root" or "$Main", etc.).
For example, the international customer BigCorp may have a root application (the world-wide portal) "BigCorp/$BigCorp"
and multiple country-specific applications "BigCorp/FR/$FR", "BigCorp/EN/$EN", etc.

This convention is simple and allows such "controllers" to be designated in a complex architecture. A
**TenantDomain**, presented next, follows this convention.

```json
"AppIdentity": {
  "FullName": "AcmeCorp/$SigBox",
  "Remotes": {
    "Trolley1": {},
    "Trolley2": {},
    "PickingStation": {},
    "AcmeCorp": {}
  }
}
```

Below is the OneCS configuration:
```json
"AppIdentity": {
  "FullName": "AcmeCorp/$AcmeCorp",
  "Remotes": {
    "SigBox": { "Address": "65.12.13.14" }
  }
}
```
If, for any reason, the SigBox cannot be reached from the outside (typically because of a firewall), we simply
change the place where the Address is defined. By moving the Address from the OneCS configuration to the SigBox,
the box becomes the initiator (the Client) and OneCS becomes a listener (a Server) for the box.

The configurations become:
```json
"AppIdentity": {
  "FullName": "AcmeCorp/$AcmeCorp",
  "Remotes": {
    "SigBox": {}
  }
}
```
And:
```json
"AppIdentity": {
  "FullName": "AcmeCorp/$SigBox",
  "Remotes": {
    "Trolley1": {},
    "Trolley2": {},
    "PickingStation": {},
    "AcmeCorp": { "Address": "27.28.29.30" }
  }
}
```

## Multi-tenancy support: the TenantDomain configuration

A **Tenant** is a subset of bigger system logically tied to some human concept like an organization or a "group
or resources" for which data specific to the Tenant must be handled potentially by code specific to that Tenant.

A multi-tenant application hosts one or more Tenants, each being logically disjointed from the others. The Application
identity models supports such Tenants definition through the **TenantDomain** concept. A TenantDomain is a Party
of an application (just like a Remote Party is) but it is a Party that contains other Parties. It is declared in the
`"Tenants"` of the application, keyed by its party name:
- Its name follows the "controller domain" convention: its party is its key, the last part of its domain (its full
  name is like "BigCorp/$BigCorp" or "BigCorp/EN/$EN"). Its domain is `"{the domain of the application}/{key}"` unless
  it writes its `"DomainName"`.
- It has no Address:
  - It can be somehow "virtual": no one will call it, it has no intrinsic capability;
  - Or it can play an active part in the "domain it controls" and then it is necessarily a Server for its Remote Parties.

The important point to understand here is that this structure is not recursive; it's not a tree structure. A Tenant
is a simple group with its Remote Parties (a tenant has no `"Tenants"`). Its Remote Parties are in the Domain of the
Tenant unless they write theirs.

The simplest TenantDomain definition is:
```json
"AppIdentity": {
  "FullName": "AcmeCorp/$SaaSApp",
  "Tenants": {
    "Shop": {}
  }
}
```
Its full name is "AcmeCorp/Shop/$Shop". It is initially empty but dynamic remotes can be programmatically added to it.

Because each Tenant has its own dedicated configuration space, its "Defaults" section can hold the default values of
its parties: its "Local" and its Remotes (and only them). See below.

## The "Local" and the "Defaults" configurations

The root and a tenant domain are *levels*: their own keys are their identity and their structure (the names,
"Local", "Remotes", "Tenants" and "Defaults") and the settings of the application (the store, the strictness). A feature
is never written on a level: it goes in one of these sections:

- **"Local"** is the configuration of the local application (or of the tenant): its features, its assemblies, the
  settings of its components.
- **"Defaults"** is a bag of values that the parties below the level pull: its "Local" and its remotes. A party's own
  value always wins, otherwise the nearest "Defaults" above it applies.

```jsonc
"AppIdentity": {
  "FullName": "Test/$App",
  // Default values for every party below (the "Local" included).
  "Defaults": {
     "KeyManagement": true
  },
  // The configuration of the application itself.
  "Local": {
     "AuthCenter": true
  },
  "Remotes": {
    "Box": {}
  }
}
```

The application has the KeyManagement and AuthCenter features, the Box only the KeyManagement. Allowing a feature in
the "Local" concerns only the application: nothing written in a "Local" applies to the remotes.

In a multi-tenant configuration, each Tenant has its "Local" and its "Defaults":

```jsonc
"AppIdentity": {
  "FullName": "Test/$SaaSApp",
  "Defaults": {
     // For every party of the configuration, the tenants' included.
  },
  "Local": {
     // The local application.
  },
  "Tenants": {
    "Tenant1": {
      "Defaults": {
         // For the parties of Tenant1 (its "Local" and its remotes): they win over the root's "Defaults".
      },
      "Local": {
         // The local configuration of Tenant1.
      },
      "Remotes": {
        "Box": { "Address": "126.87.1.1:4040" }
      }
    }
  }
}
```

The `"Remotes"` can also have a "Defaults" that applies to the remotes of its level only: this factorizes their common
configuration.

```jsonc
"Remotes": {
  "Defaults": { "KeyManagement": true },   // For Box1 and Box2, not for the "Local".
  "Box1": { "Address": "126.87.1.1:4040" },
  "Box2": { "Address": "126.87.1.2:4040" }
}
```

A value that a party can't take from a "Defaults" (its names, its "Address", its "PublicUrl") is an error in a
"Defaults". At the end of its start, the application reports the values of its "Defaults" that no party read.
