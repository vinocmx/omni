//! Typed errors (`sdks/conformance/errors.json`).
//!
//! [`Error`] is the one error type of the SDK. An answer of the API is [`Error::Api`] with an [`ApiError`]; its
//! [`ErrorKind`] is chosen by the error `code` first (idempotency, insufficient balance), then by the HTTP status.
//! The calls of the generated modules ([`crate::apis`]) return `Result<_, apis::Error<E>>`; `?` converts that into
//! [`Error`], so a function returning [`crate::Result`] can use them directly.

use std::collections::BTreeMap;
use std::fmt;
use std::time::Duration;

use serde_json::Value;

use crate::apis;

/// Result of the SDK.
pub type Result<T> = std::result::Result<T, Error>;

/// The longest part of a non-JSON answer kept as the message.
const MAX_MESSAGE_BODY: usize = 200;

/// Every failure of the SDK.
#[derive(Debug)]
#[non_exhaustive]
pub enum Error {
    /// The API answered with an error status.
    Api(Box<ApiError>),
    /// The server could not be reached (DNS, connection refused or reset, TLS).
    Connection(String),
    /// The request timed out (the whole request, or the overall wait of a long poll).
    Timeout(String),
    /// The answer was received but is not what the SDK expected (not JSON, wrong shape).
    Decode(String),
    /// The client was configured wrongly (no credentials, bad base URL, ...).
    Config(String),
    /// A webhook signature did not verify.
    WebhookSignature(WebhookSignatureError),
}

/// Why a webhook signature was refused.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum WebhookFailure {
    /// The `X-Vinoc-Signature` header is missing or not `t=<unix>,v1=<hex>`.
    Malformed,
    /// The timestamp is outside the tolerance.
    Expired,
    /// No `v1` value matches the body.
    Mismatch,
}

impl WebhookFailure {
    /// `malformed`, `expired` or `mismatch`.
    pub fn as_str(self) -> &'static str {
        match self {
            WebhookFailure::Malformed => "malformed",
            WebhookFailure::Expired => "expired",
            WebhookFailure::Mismatch => "mismatch",
        }
    }
}

/// Error of [`crate::Webhook::verify`].
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct WebhookSignatureError {
    /// What was wrong.
    pub reason: WebhookFailure,
}

impl fmt::Display for WebhookSignatureError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        write!(f, "webhook signature refused ({})", self.reason.as_str())
    }
}

impl std::error::Error for WebhookSignatureError {}

/// The class of an [`ApiError`] (the canonical names of `sdks/CONTRACT.md`).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
#[non_exhaustive]
pub enum ErrorKind {
    /// `idempotency_key_required`, `invalid_idempotency_key`, `idempotency_key_reuse`, `idempotency_in_progress`.
    Idempotency,
    /// `insufficient_balance` (see [`ApiError::top_up`]).
    InsufficientBalance,
    /// 422 `validation_error` (see [`ApiError::fields`]).
    Validation,
    /// Any other 400, including `invalid_limit`.
    BadRequest,
    /// 401.
    Authentication,
    /// 403.
    Permission,
    /// 404.
    NotFound,
    /// Any other 409.
    Conflict,
    /// 429.
    RateLimit,
    /// 500 and above.
    Server,
    /// Anything else.
    Other,
}

/// An error answer of the API: `{"error": {"code", "message", "details"?}}`.
#[derive(Debug, Clone)]
pub struct ApiError {
    /// HTTP status.
    pub status: u16,
    /// Stable error code (`insufficient_balance`, `validation_error`, ...); `http_<status>` when the body is not the envelope.
    pub code: String,
    /// Human-readable message (for a body that is not the envelope: its first 200 characters).
    pub message: String,
    /// `error.details`, when the API sent any.
    pub details: Option<Value>,
    /// The `X-Request-Id` header: quote it to support.
    pub request_id: Option<String>,
    /// The `Retry-After` header.
    pub retry_after: Option<Duration>,
    /// Response headers (lower-case names; values that are not text are dropped).
    pub headers: BTreeMap<String, String>,
    /// The class of the error.
    pub kind: ErrorKind,
}

impl ApiError {
    /// Maps an answer to its typed error.
    pub fn from_response(status: u16, headers: BTreeMap<String, String>, body: &[u8]) -> ApiError {
        let request_id = headers
            .get("x-request-id")
            .cloned()
            .filter(|s| !s.is_empty());
        let retry_after = headers
            .get("retry-after")
            .and_then(|v| crate::retry::parse_retry_after(v, std::time::SystemTime::now()));
        let envelope = serde_json::from_slice::<Value>(body)
            .ok()
            .and_then(|v| v.get("error").cloned());
        let (code, message, details) = match envelope
            .as_ref()
            .and_then(|e| e.get("code"))
            .and_then(Value::as_str)
        {
            Some(code) if !code.is_empty() => (
                code.to_string(),
                envelope
                    .as_ref()
                    .and_then(|e| e.get("message"))
                    .and_then(Value::as_str)
                    .unwrap_or_default()
                    .to_string(),
                envelope
                    .as_ref()
                    .and_then(|e| e.get("details"))
                    .filter(|d| !d.is_null())
                    .cloned(),
            ),
            _ => {
                let text = String::from_utf8_lossy(body);
                let mut msg: String = text.trim().chars().take(MAX_MESSAGE_BODY).collect();
                if msg.is_empty() {
                    msg = http::StatusCode::from_u16(status)
                        .ok()
                        .and_then(|s| s.canonical_reason())
                        .unwrap_or("error")
                        .to_string();
                }
                (format!("http_{status}"), msg, None)
            }
        };
        let kind = match code.as_str() {
            "idempotency_key_required"
            | "invalid_idempotency_key"
            | "idempotency_key_reuse"
            | "idempotency_in_progress" => ErrorKind::Idempotency,
            "insufficient_balance" => ErrorKind::InsufficientBalance,
            _ => match status {
                422 if code == "validation_error" => ErrorKind::Validation,
                400 => ErrorKind::BadRequest,
                401 => ErrorKind::Authentication,
                403 => ErrorKind::Permission,
                404 => ErrorKind::NotFound,
                409 => ErrorKind::Conflict,
                429 => ErrorKind::RateLimit,
                500.. => ErrorKind::Server,
                _ => ErrorKind::Other,
            },
        };
        ApiError {
            status,
            code,
            message,
            details,
            request_id,
            retry_after,
            headers,
            kind,
        }
    }

    /// `details.top_up` of an `insufficient_balance` answer (`currency`, `suggested_minor`).
    pub fn top_up(&self) -> Option<&Value> {
        if self.kind == ErrorKind::InsufficientBalance {
            self.details.as_ref()?.get("top_up")
        } else {
            None
        }
    }

    /// `details.fields` of a `validation_error` answer: field name to reason.
    pub fn fields(&self) -> Option<&Value> {
        if self.kind == ErrorKind::Validation {
            self.details.as_ref()?.get("fields")
        } else {
            None
        }
    }
}

impl fmt::Display for ApiError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        write!(f, "{} {}: {}", self.status, self.code, self.message)?;
        if let Some(id) = &self.request_id {
            write!(f, " (request {id})")?;
        }
        Ok(())
    }
}

impl std::error::Error for ApiError {}

impl Error {
    /// The API answer, when this is one.
    pub fn as_api(&self) -> Option<&ApiError> {
        match self {
            Error::Api(e) => Some(e.as_ref()),
            _ => None,
        }
    }

    /// The HTTP status, when this is an API answer.
    pub fn status(&self) -> Option<u16> {
        self.as_api().map(|e| e.status)
    }

    /// The error code, when this is an API answer.
    pub fn code(&self) -> Option<&str> {
        self.as_api().map(|e| e.code.as_str())
    }

    /// The class of the API answer, when this is one.
    pub fn kind(&self) -> Option<ErrorKind> {
        self.as_api().map(|e| e.kind)
    }

    /// True for a timeout (a request that timed out, or a wait that elapsed).
    pub fn is_timeout(&self) -> bool {
        matches!(self, Error::Timeout(_))
    }
}

impl fmt::Display for Error {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Error::Api(e) => e.fmt(f),
            Error::Connection(m) => write!(f, "connection error: {m}"),
            Error::Timeout(m) => write!(f, "timeout: {m}"),
            Error::Decode(m) => write!(f, "unexpected answer: {m}"),
            Error::Config(m) => write!(f, "configuration error: {m}"),
            Error::WebhookSignature(e) => e.fmt(f),
        }
    }
}

impl std::error::Error for Error {
    fn source(&self) -> Option<&(dyn std::error::Error + 'static)> {
        match self {
            Error::Api(e) => Some(e.as_ref()),
            Error::WebhookSignature(e) => Some(e),
            _ => None,
        }
    }
}

impl From<ApiError> for Error {
    fn from(e: ApiError) -> Self {
        Error::Api(Box::new(e))
    }
}

impl From<WebhookSignatureError> for Error {
    fn from(e: WebhookSignatureError) -> Self {
        Error::WebhookSignature(e)
    }
}

/// Classifies a failure of the HTTP client. reqwest's own text can include the URL, never headers or bodies.
pub(crate) fn from_reqwest(e: &reqwest::Error) -> Error {
    let msg = scrub(e);
    if e.is_timeout() {
        Error::Timeout(msg)
    } else if e.is_decode() || e.is_body() {
        Error::Decode(msg)
    } else if e.is_builder() {
        Error::Config(msg)
    } else {
        Error::Connection(msg)
    }
}

fn scrub(e: &reqwest::Error) -> String {
    // Without the URL: it may carry a query string the caller does not want in logs.
    let mut e2 = e.to_string();
    if let Some(u) = e.url() {
        e2 = e2.replace(u.as_str(), "<url>");
    }
    e2
}

impl From<reqwest::Error> for Error {
    fn from(e: reqwest::Error) -> Self {
        from_reqwest(&e)
    }
}

impl From<reqwest_middleware::Error> for Error {
    fn from(e: reqwest_middleware::Error) -> Self {
        match e {
            reqwest_middleware::Error::Reqwest(e) => from_reqwest(&e),
            reqwest_middleware::Error::Middleware(a) => match a.downcast::<Error>() {
                Ok(err) => err,
                Err(a) => Error::Connection(a.to_string()),
            },
        }
    }
}

/// The calls of the generated modules fail with `apis::Error<E>`; this maps every variant to [`Error`].
impl<T> From<apis::Error<T>> for Error {
    fn from(e: apis::Error<T>) -> Self {
        match e {
            apis::Error::Reqwest(e) => from_reqwest(&e),
            apis::Error::ReqwestMiddleware(e) => e.into(),
            apis::Error::Serde(e) => Error::Decode(e.to_string()),
            apis::Error::Io(e) => Error::Connection(e.to_string()),
            apis::Error::ResponseError(rc) => Error::Api(Box::new(ApiError::from_response(
                rc.status.as_u16(),
                BTreeMap::new(),
                rc.content.as_bytes(),
            ))),
        }
    }
}
