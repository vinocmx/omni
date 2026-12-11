# Vinoc Omni SDKs

Official client libraries for the [Vinoc Omni API](https://omni.vinoc.mx/docs/): messaging, voice, numbers, number lookups,
Verify, flows, masking, campaigns and webhooks.

Every SDK gives you a typed client for every API operation, plus the parts you would otherwise write yourself:
authentication, automatic retries with backoff, idempotency keys, typed errors, pagination helpers and webhook signature checks.

| Language | Folder | Package | Install |
|---|---|---|---|
| Node.js / TypeScript | [`node`](node) | `@vinoc/omni` | `npm install @vinoc/omni` |
| Python | [`python`](python) | `vinoc-omni` | `pip install vinoc-omni` |
| PHP | [`php`](php) | `vinoc/omni` | `composer require vinoc/omni` |
| Java | [`java`](java) | `mx.vinoc:omni` | Maven / Gradle, see [`java`](java) |
| Go | [`go`](go) | `github.com/vinocmx/omni/sdks/go` | `go get github.com/vinocmx/omni/sdks/go` |
| .NET | [`dotnet`](dotnet) | `Vinoc.Omni` | `dotnet add package Vinoc.Omni` |
| Rust | [`rust`](rust) | `vinoc-omni` | `cargo add vinoc-omni` |

Each folder has its own README (English and Spanish), examples and changelog.

## Quick start

1. Create an API key in the Vinoc Omni console: **Developers → API keys**.
2. Install the SDK for your language (table above).
3. Follow the quick start in that language's README.

## Behaviour shared by all SDKs

All seven SDKs behave the same way; [`CONTRACT.md`](CONTRACT.md) describes it (retries, timeouts, errors, pagination,
idempotency, webhooks). The test vectors in [`conformance/`](conformance) keep them in line.

## Versions

All seven SDKs share one version (see [`VERSION`](VERSION)); its MAJOR.MINOR matches the API version they were built for.
Each SDK has a `CHANGELOG.md`.

## Support

Documentation: https://omni.vinoc.mx/docs/ · Questions: open an issue in this repository or contact Vinoc support.
