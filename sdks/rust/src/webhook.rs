//! Webhook signature verification (`sdks/conformance/webhook-vectors.json`).
//!
//! Header `X-Vinoc-Signature: t=<unix>,v1=<hex>[,v1=<hex>...]`; the MAC is HMAC-SHA256(secret, `"<t>.<raw body>"`).
//! An event is accepted when ANY `v1` matches (secret rotation), compared in constant time, and `|now - t|` is within the
//! tolerance (default 300 s). Always pass the RAW request body, never a re-serialized one.

use hmac::{Hmac, Mac};
use sha2::Sha256;
use subtle::ConstantTimeEq;

use crate::error::{Error, Result, WebhookFailure, WebhookSignatureError};

/// Default tolerance between the signed timestamp and now.
pub const DEFAULT_WEBHOOK_TOLERANCE_SECS: u64 = 300;

/// Options of [`Webhook::verify_with`].
#[derive(Debug, Clone, Copy)]
pub struct VerifyOptions {
    /// Allowed distance between the signed time and `now`, in seconds (default 300).
    pub tolerance_secs: u64,
    /// The verifier's clock, unix seconds; `None`: the system clock.
    pub now: Option<i64>,
}

impl Default for VerifyOptions {
    fn default() -> Self {
        VerifyOptions {
            tolerance_secs: DEFAULT_WEBHOOK_TOLERANCE_SECS,
            now: None,
        }
    }
}

/// Namespace of the webhook helpers.
pub struct Webhook;

fn mac(secret: &str, body: &[u8], t: i64) -> Vec<u8> {
    let mut m =
        Hmac::<Sha256>::new_from_slice(secret.as_bytes()).expect("HMAC accepts any key length");
    m.update(t.to_string().as_bytes());
    m.update(b".");
    m.update(body);
    m.finalize().into_bytes().to_vec()
}

fn fail(reason: WebhookFailure) -> WebhookSignatureError {
    WebhookSignatureError { reason }
}

impl Webhook {
    /// The header value `t=<unix>,v1=<hex>` for `body` (for tests and local simulators).
    pub fn sign(secret: &str, body: &[u8], unix: i64) -> String {
        format!("t={unix},v1={}", hex::encode(mac(secret, body, unix)))
    }

    /// Verifies `header` against the raw `body` with the default tolerance and the system clock.
    pub fn verify(
        secret: &str,
        body: &[u8],
        header: &str,
    ) -> std::result::Result<(), WebhookSignatureError> {
        Self::verify_with(secret, body, header, VerifyOptions::default())
    }

    /// [`Webhook::verify`] with a tolerance and a clock.
    pub fn verify_with(
        secret: &str,
        body: &[u8],
        header: &str,
        opts: VerifyOptions,
    ) -> std::result::Result<(), WebhookSignatureError> {
        let mut ts: Option<i64> = None;
        let mut sigs: Vec<Vec<u8>> = Vec::new();
        for part in header.split(',') {
            let Some((k, v)) = part.trim().split_once('=') else {
                return Err(fail(WebhookFailure::Malformed));
            };
            match k {
                "t" => {
                    ts = Some(
                        v.parse::<i64>()
                            .map_err(|_| fail(WebhookFailure::Malformed))?,
                    )
                }
                "v1" => sigs.push(hex::decode(v).map_err(|_| fail(WebhookFailure::Malformed))?),
                _ => {}
            }
        }
        let (Some(ts), false) = (ts, sigs.is_empty()) else {
            return Err(fail(WebhookFailure::Malformed));
        };
        let now = opts.now.unwrap_or_else(|| {
            std::time::SystemTime::now()
                .duration_since(std::time::UNIX_EPOCH)
                .map(|d| d.as_secs() as i64)
                .unwrap_or(0)
        });
        if now.saturating_sub(ts).unsigned_abs() > opts.tolerance_secs {
            return Err(fail(WebhookFailure::Expired));
        }
        let want = mac(secret, body, ts);
        // No short-circuit: every candidate is compared.
        let mut ok = false;
        for s in &sigs {
            ok |= bool::from(s.as_slice().ct_eq(want.as_slice()));
        }
        if ok {
            Ok(())
        } else {
            Err(fail(WebhookFailure::Mismatch))
        }
    }

    /// [`Webhook::verify`] reduced to a bool.
    pub fn is_valid(secret: &str, body: &[u8], header: &str) -> bool {
        Self::verify(secret, body, header).is_ok()
    }

    /// Verifies the signature, then parses the JSON payload.
    pub fn construct_event(secret: &str, body: &[u8], header: &str) -> Result<serde_json::Value> {
        Self::construct_event_as(secret, body, header)
    }

    /// Verifies the signature, then parses the JSON payload into your own type.
    pub fn construct_event_as<T: serde::de::DeserializeOwned>(
        secret: &str,
        body: &[u8],
        header: &str,
    ) -> Result<T> {
        Self::verify(secret, body, header)?;
        serde_json::from_slice(body).map_err(|e| Error::Decode(format!("webhook payload: {e}")))
    }
}
