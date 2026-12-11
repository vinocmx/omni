//! Official Rust SDK for the Vinoc Omni API.
//!
//! A typed client for every operation of the public API (generated from `openapi/omni-public.json`, in [`apis`] and
//! [`models`]) plus a small hand-written layer: credentials, retries with backoff, automatic `Idempotency-Key`, typed
//! [`Error`]s, cursor [`paginate`], webhook verification ([`Webhook`]) and the OTP long poll.
//!
//! ```no_run
//! use vinoc_omni::{apis::messages_api, models::SendMessageBody, Client};
//!
//! # async fn demo() -> vinoc_omni::Result<()> {
//! let client = Client::from_env()?; // VINOC_KEY_SID, VINOC_KEY_SECRET, VINOC_COMPANY_ID
//! messages_api::messages_send(
//!     client.config(),
//!     messages_api::MessagesSendParams {
//!         ac: client.company_id().unwrap().to_string(),
//!         send_message_body: SendMessageBody::new("Hello from Vinoc Omni".into(), "+5255YYYYYYYY".into()),
//!         idempotency_key: None, // the SDK adds one and reuses it on every retry
//!     },
//! )
//! .await?;
//! # Ok(()) }
//! ```

// `Error` carries the API answer by value (it is the cold path), so `Result<_, Error>` is large by design.
#![allow(clippy::too_many_arguments, clippy::result_large_err)]

#[rustfmt::skip]
#[allow(unused_imports, clippy::all, rustdoc::all, missing_docs)]
#[path = "generated/apis/mod.rs"]
pub mod apis;
#[rustfmt::skip]
#[allow(unused_imports, clippy::all, rustdoc::all, missing_docs)]
#[path = "generated/models/mod.rs"]
pub mod models;

mod client;
mod error;
mod idempotency;
mod pagination;
mod retry;
mod transport;
mod version;
mod wait;
mod webhook;

pub use client::{Client, ClientBuilder, RawOptions, DEFAULT_BASE_URL};
pub use error::{ApiError, Error, ErrorKind, Result, WebhookFailure, WebhookSignatureError};
pub use idempotency::new_idempotency_key;
pub use pagination::{paginate, Page, Paginator};
pub use version::VERSION;
pub use wait::WaitOptions;
pub use webhook::{VerifyOptions, Webhook, DEFAULT_WEBHOOK_TOLERANCE_SECS};
