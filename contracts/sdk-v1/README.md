# Pinned SDK v1 contract

This directory is the offline contract input for the C# SDK. The committed
`bundle/` directory is copied byte-for-byte from NodeTool's deterministic SDK
contract bundle. `contract.lock.json` records the producer identity and the
minimum server version supported by the current public SDK.

Normal builds and tests never fetch contract files. Update the pin explicitly
from the repository root:

```powershell
.\csharp\update-sdk-contract.ps1 `
  -BundleDirectory M:\path\to\sdk-contract-bundle `
  -MinimumServerVersion 0.7.0-rc.36
```

The update command verifies every file digest and the aggregate bundle digest
before replacing this directory. A bundle built from an unreleased NodeTool
commit remains identified as a candidate; the script never invents a release
name.

## Generator decision

General OpenAPI C# generators were evaluated against this SDK's boundary. They
produce public client surfaces, duplicate the existing domain API, or require
post-processing to preserve nullable annotations, snake-case wire names, and
additive response-field tolerance. That output would make source compatibility
harder to review.

The repository therefore uses a focused deterministic generator. It emits only
the internal endpoint/method/schema inventory and mechanically verifies the
handwritten DTO serialization metadata against the pinned schemas and goldens.
Public interfaces and domain types remain handwritten and source compatible.
