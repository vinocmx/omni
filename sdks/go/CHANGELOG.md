# Changelog

All notable changes to the Vinoc Omni Go SDK are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the project uses [Semantic Versioning](https://semver.org/):
MAJOR.MINOR always equals the API spec's version; PATCH is SDK-only.

## [Unreleased]

## [1.4.0] - 2026-12-09

### Added
- Trunk inbound destinations: SIP trunks carry `inbound_targets` (at most 4 static addresses of the customer's PBX, each with `uri` host, port, transport `udp`, `tcp` or `tls`, and priority); calls to a number routed to the trunk go to them in priority order. Set on create and patch of a trunk; the `SipInboundTarget`, `SipInboundTargetIn` and `SipTargetTransport` models describe it. An empty list clears them.
- Campaign funnels: `campaign_analytics_funnel` (`GET /companies/{AC}/campaigns/{CID}/analytics/funnel`) returns the funnel
  of a campaign with the share and drop-off of every step (SMS: sent, delivered, clicked, replied, converted; voice: dialed,
  answered, handed to the flow, converted); a step that is not measured is null, never zero. The `CampaignFunnelReport`,
  `CampaignFunnelStep` and `CampaignConversionRule` models describe it.
- Campaign charges: `campaign_analytics_costs` (`GET /companies/{AC}/campaigns/{CID}/analytics/costs`) and
  `campaigns_analytics_costs` (`GET /companies/{AC}/campaign-analytics/costs`) return what a campaign (or all of them)
  charged you in the window, as exact decimal strings, by channel, destination country and operator (`CampaignCharges`,
  `CampaignChargeLine`, `CampaignMoney`).
- A/B tests: `ab_test` on `Campaign`, `CampaignCreateBody` and `CampaignPatchBody` (2 to 4 variants, `CampaignAbTest`,
  `CampaignAbVariant`); the funnel repeats per variant (`CampaignVariantFunnel`) and names a leader only with enough
  recipients (`CampaignAbWinner`).
- `flow_goals` (`GET /companies/{AC}/flow-goals`): how many executions of each flow reached each goal (the Goal
  reached flow step), how many of them for a campaign recipient, the value per currency and the goal names in use.
- The campaign funnel accepts `goal` to count one goal only; `conversion.goals` lists the goals reached and
  `conversion.source` is `flow_goal` once a flow of the campaign reached one.

## [1.3.0] - 2026-11-30

### Changed
- Refusals return one neutral code per surface with `details.support_ref`: `message_not_accepted`,
  `call_not_permitted`, `verification_not_available` and `action_not_permitted` (status codes unchanged).
  `rate_limited` keeps `Retry-After` and has no `details.reason`.
- Short link `disabled_reason` is `customer`, `vinoc` or null.
- Account webhook `sms.not_accepted` (`to`, `source`, `support_ref`, and `reason` only for a sending rule you can fix).
- `GET /companies/{AC}/content-policy` returns the content categories and your permits;
  `GET /companies/{AC}/content-reviews` lists your requests to support.

### Removed
- The `protection_get` operation and the `Protection` and `ProtectionRule` models.
- `Message.review` and the `MessageReview` model; the `review` field of a sent message.
- `ContentPolicy.reason_codes`, `ContentRules.protection`, `ContentRules.shorteners`, `ContentRules.links`,
  `ContentReview.kind`, `ContentReview.reason_code` and `CampaignContentCheck.reasons`.

## [1.2.0] - 2026-11-30

### Removed
- Internal fields that are no longer part of the API (absent from responses, not `null`): `SmppBind.node`,
  `SipRegistration.node`, `MessageAttempt.route`, `Protection.mode`, `Protection.policy_name`, `ProtectionRule.kind`,
  `ProtectionRule.window_secs` and `ProtectionRule.limit`.
- The `carrier`, `route_type` and `provider` query parameters of the reports and analytics operations (the API answers
  `422` when one is sent).

### Changed
- `error_code` and `MessageEvent.code` carry Vinoc's own stable codes (for example `rejected`, `expired`,
  `undeliverable`, `no_route`), and `sip_code` carries the public SIP code (server failures read `503`).

## [1.1.0] - 2026-11-29

### Added
- 90 operations regenerated from the 1.1.0 public spec (each in its company-scoped and API-key form where the spec has both):
  - Omni Clave: `verifications` create, list, get, `:check`, `:resend`, `:cancel`, settings, stats, template list and template requests (19).
  - Flows (Cauce): list, create, get, update, delete, draft, history, revisions, revision diff, `:validate`, `:publish`, `:pause`, `:resume`, `:rollback`, and the flow JSON schema (16).
  - Omni Velo (masking): services, number pool, sessions, participants, interactions (16).
  - Calls: create, list, get, hang up (8).
  - Short links: create, bulk create, list, get, delete, clicks, settings (8).
  - Numbers: search start/get/events, countries, bundles, order list/get, `:purchase`, `:batch`, voice-webhook `:test` (10).
  - Messages: delivery attempts, messages of a number, `:wait` (4).
  - Reports: events list, counts, export, get (4).
  - OAuth: authorization-server metadata, client registration, authorize, token, revoke (5).
- Nothing to add by hand: `client.API.OmniClaveAPI`, `CallsAPI`, `FlowsAPI`, `OmniVeloAPI`, `ShortLinksAPI` and `OAuthAPI` come with the generated client.
- `limit` is typed as an integer (1 to 200, default 50) on every list operation. A value above 200 is clamped by the API; 0, negative or
  non-numeric values answer `400 invalid_limit`, raised as the bad-request error with `code` `invalid_limit` (new conformance vector).
- Examples and README sections for Omni Clave, short links and the event log; tests for the new tags.
- 26 more operations from the same 1.1.0 spec:
  - Recordings (beta): list, get, media link, delete; company recording settings and per-number recording (get, update); live call
    recording `:start`, `:stop`, `:pause`, `:resume` (12).
  - Flow executions: start a flow, list, get, steps, summary, `:cancel` (6).
  - SMS content policy: content policy, content reviews list and create (3).
  - Usage bundles: `GET /billing/bundles` (API key) and `GET /companies/{ac}/billing/bundles` (2).
  - Speech settings: get and update the transcript retention (2).
  - Voices: `GET /voices`, the public text-to-speech voice catalog (1).
- 4 more operations from the same 1.1.0 spec: cancel a scheduled message (`POST /messages/{sm}/cancel` and
  `POST /companies/{ac}/messages/{sm}/cancel`; `send_at` and `valid_until` on send), flow execution usage
  (`GET /companies/{ac}/flow-usage`) and a flow's cost preview (`GET /companies/{ac}/flows/{fl}/cost-preview`); `/public/pricing`
  gains `recording` and `flow_executions`.
- 62 more operations from the same 1.1.0 spec:
  - Conferences: conferences (create, list, get, update, delete, `end`, `lock`) and participants (list, add, update,
    remove), each in its company-scoped and API-key form (22).
  - Data (Omni Cauce data stores): tables (list, create, get, update, delete), rows (list, create, get, update, delete),
    contacts (list, create, get, update, delete) and usage (16).
  - Voicemail (beta): voicemail boxes (create, list, get, update, delete) and voicemails (list, get, media link, mark heard,
    delete) (10).
  - Call queues: queues (create, list, get, update, delete), members, the live view and an agent's state (8).
  - Flow triggers: schedule triggers (list, update) and webhook endpoints (list, create, rotate, revoke) (6).
  - `/public/pricing` gains `media_stream_per_minute` and `conference`.
  - Flow simulator: simulate a flow, fixtures (get, replace, delete, run) and execution replay (6); creating a flow
    accepts a gallery `template`.

### Changed
- The `Verify` tag is now `Omni Clave` in the generated code: its API class is `OmniClaveApi` (was `VerifyApi`). The operations are the same;
  the hand-written `verify` accessor stays as an alias of `clave`.
- `limit` parameters changed from string to integer in the generated signatures (see above); callers pass numbers.

## [1.0.0] - 2026-11-29

### Added
- `omni.NewClient` with functional options (`WithAPIKey`, `WithBearerToken`, `WithBaseURL`, `WithTimeout`, `WithMaxRetries`,
  `WithHTTPClient`, `WithLogger`, `WithUserAgentSuffix`, `WithAutoIdempotencyKey`, ...) and environment fallback
  (`VINOC_KEY_SID`, `VINOC_KEY_SECRET`, `VINOC_BASE_URL`, `VINOC_COMPANY_ID`).
- The generated client for every operation of the public spec, exposed as `Client.API` (package `generated`).
- A single `http.RoundTripper` under the generated client and `Do`/`Raw`: auth, `User-Agent`, automatic `Idempotency-Key`
  on POST, retries (429, 500, 502, 503, 504, network errors) with `Retry-After` and full-jitter exponential backoff.
- Typed errors: `APIError` and `IdempotencyError`, `InsufficientBalanceError`, `ValidationError`, `BadRequestError`,
  `AuthenticationError`, `PermissionError`, `NotFoundError`, `ConflictError`, `RateLimitError`, `ServerError`, plus
  `ConnectionError`, `TimeoutError`, `WebhookSignatureError`; `AsError`, `Result` and `Check` adapters for generated calls.
- Generic pagination for every `{data, next_cursor}` list: `Paginate`, `Pages` (`iter.Seq2`), `PaginateObjects`, `PaginateRaw`.
- Webhook helpers: `VerifyWebhook`, `IsValidWebhook`, `SignWebhook`, `ConstructEvent`.
- OTP long poll: `WaitForMessage` and `WaitForCode`.
- Runnable examples under `examples/`.
