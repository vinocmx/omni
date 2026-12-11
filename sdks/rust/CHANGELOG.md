# Changelog

All notable changes to this SDK are documented here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/)
and the project adheres to [Semantic Versioning](https://semver.org/); MAJOR.MINOR equals the API spec version.

## [Unreleased]

## [1.4.0] - 2026-12-09

### Added
- Trunk inbound destinations: SIP trunks carry `inbound_targets` (at most 4 static addresses of the customer's PBX, each with `uri` host, port, transport `udp`, `tcp` or `tls`, and priority); calls to a number routed to the trunk go to them in priority order. Set on create and patch of a trunk; the `SipInboundTarget`, `SipInboundTargetIn` and `SipTargetTransport` models describe it. An empty list clears them.
- First release of the Rust SDK (crate `vinoc-omni`): a typed async client for every operation of the public API
  (`apis` and `models`, generated from the OpenAPI file) and the same hand-written layer as the other SDKs.
- `Client` and `ClientBuilder`: API key (HTTP Basic) or bearer token, environment fallback (`VINOC_KEY_SID`,
  `VINOC_KEY_SECRET`, `VINOC_BASE_URL`, `VINOC_COMPANY_ID`), timeouts, retries, user-agent suffix, your own `reqwest::Client`.
- Retries with exponential backoff and full jitter for `429`, `500`, `502`, `503`, `504` and network errors, honouring
  `Retry-After`; an automatic `Idempotency-Key` on every `POST`, identical on every retry.
- One `Error` type with an `ApiError` (`status`, `code`, `message`, `details`, `request_id`, `retry_after`) classified as
  `ErrorKind::{Idempotency, InsufficientBalance, Validation, BadRequest, Authentication, Permission, NotFound, Conflict,
  RateLimit, Server}`; `?` converts the errors of the generated calls.
- `paginate` (lazy, loop-safe cursor pagination for every list endpoint, with `Stream` adapters), `Webhook` (`verify`,
  `is_valid`, `sign`, `construct_event`), `Client::raw` for endpoints newer than the SDK and the OTP long poll
  (`wait_for_message`, `wait_for_code`).
- Everything of API 1.4 (campaign funnels, campaign charges, A/B tests, flow goals) is included; see the other SDKs'
  1.4.0 entry.
