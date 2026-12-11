//! The middleware installed under every generated call and [`crate::Client::raw`]: it adds the credentials, the
//! `User-Agent` and the `Idempotency-Key`, retries (`429`, `5xx`, network errors) and maps every error answer to the
//! typed [`crate::Error`].

use std::collections::BTreeMap;
use std::time::Duration;

use async_trait::async_trait;
use http::header::{HeaderName, HeaderValue, AUTHORIZATION, USER_AGENT};
use reqwest::{Request, Response};
use reqwest_middleware::{Middleware, Next};

use crate::error::{self, ApiError, Error};
use crate::retry;

/// How the client signs in. The secret is never printed.
#[derive(Clone)]
pub(crate) enum Auth {
    Basic { sid: String, secret: Secret },
    Bearer(Secret),
}

/// A string whose `Debug` and `Display` print `***`.
#[derive(Clone)]
pub(crate) struct Secret(pub(crate) String);

impl std::fmt::Debug for Secret {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        f.write_str("***")
    }
}

impl Auth {
    pub(crate) fn header(&self) -> Option<HeaderValue> {
        use base64::Engine as _;
        let raw = match self {
            Auth::Basic { sid, secret } => format!(
                "Basic {}",
                base64::engine::general_purpose::STANDARD.encode(format!("{sid}:{}", secret.0))
            ),
            Auth::Bearer(t) => format!("Bearer {}", t.0),
        };
        let mut v = HeaderValue::from_str(&raw).ok()?;
        v.set_sensitive(true);
        Some(v)
    }
}

impl std::fmt::Debug for Auth {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        match self {
            Auth::Basic { sid, .. } => write!(f, "Auth::Basic {{ sid: {sid:?}, secret: *** }}"),
            Auth::Bearer(_) => f.write_str("Auth::Bearer(***)"),
        }
    }
}

pub(crate) struct Transport {
    pub(crate) auth: Auth,
    pub(crate) user_agent: String,
    pub(crate) max_retries: u32,
    pub(crate) max_retry_delay: Duration,
    pub(crate) auto_idempotency_key: bool,
    /// `scheme://host:port` of the base URL: credentials are only sent there.
    pub(crate) origin: String,
}

pub(crate) fn origin_of(u: &url::Url) -> String {
    format!(
        "{}://{}:{}",
        u.scheme(),
        u.host_str().unwrap_or_default(),
        u.port_or_known_default().unwrap_or(0)
    )
}

const IDEMPOTENCY_KEY: HeaderName = HeaderName::from_static("idempotency-key");

fn headers_of(resp: &Response) -> BTreeMap<String, String> {
    resp.headers()
        .iter()
        .filter_map(|(k, v)| {
            v.to_str()
                .ok()
                .map(|v| (k.as_str().to_string(), v.to_string()))
        })
        .collect()
}

fn into_mw(e: Error) -> reqwest_middleware::Error {
    reqwest_middleware::Error::Middleware(anyhow::Error::new(e))
}

#[async_trait]
impl Middleware for Transport {
    async fn handle(
        &self,
        mut req: Request,
        ext: &mut http::Extensions,
        next: Next<'_>,
    ) -> reqwest_middleware::Result<Response> {
        let method = req.method().clone();
        {
            let h = req.headers_mut();
            if !h.contains_key(USER_AGENT)
                || h.get(USER_AGENT)
                    .is_some_and(|v| v.as_bytes().starts_with(b"OpenAPI-Generator"))
            {
                if let Ok(v) = HeaderValue::from_str(&self.user_agent) {
                    h.insert(USER_AGENT, v);
                }
            }
        }
        if origin_of(req.url()) == self.origin {
            if let Some(v) = self.auth.header() {
                req.headers_mut().insert(AUTHORIZATION, v);
            }
        } else {
            req.headers_mut().remove(AUTHORIZATION);
        }
        if self.auto_idempotency_key
            && method == http::Method::POST
            && !req.headers().contains_key(IDEMPOTENCY_KEY)
        {
            // One key for the whole logical call: every retry below clones this request, header included.
            if let Ok(v) = HeaderValue::from_str(&crate::new_idempotency_key()) {
                req.headers_mut().insert(IDEMPOTENCY_KEY, v);
            }
        }
        // 429 means the request was not processed; the rest is repeated only when that is safe.
        let repeatable = retry::safe_method(&method) || req.headers().contains_key(IDEMPOTENCY_KEY);
        let can_clone = req.try_clone().is_some();
        let mut original = Some(req);
        let mut attempt: u32 = 0;
        loop {
            let this = if can_clone {
                original.as_ref().and_then(Request::try_clone)
            } else {
                original.take()
            };
            let Some(this) = this else {
                return Err(into_mw(Error::Config(
                    "the request body cannot be sent twice".into(),
                )));
            };
            let more = can_clone && attempt < self.max_retries;
            match next.clone().run(this, ext).await {
                Ok(resp) => {
                    let status = resp.status().as_u16();
                    if status < 300 {
                        return Ok(resp);
                    }
                    let retry_after = resp
                        .headers()
                        .get(http::header::RETRY_AFTER)
                        .and_then(|v| v.to_str().ok())
                        .and_then(|v| retry::parse_retry_after(v, std::time::SystemTime::now()));
                    if more && retry::retryable_status(status) && (status == 429 || repeatable) {
                        drop(resp);
                        tokio::time::sleep(retry::delay(
                            attempt,
                            retry_after,
                            self.max_retry_delay,
                        ))
                        .await;
                        attempt += 1;
                        continue;
                    }
                    let headers = headers_of(&resp);
                    let body = match resp.bytes().await {
                        Ok(b) => b,
                        Err(e) => return Err(into_mw(error::from_reqwest(&e))),
                    };
                    return Err(into_mw(Error::Api(Box::new(ApiError::from_response(
                        status, headers, &body,
                    )))));
                }
                Err(reqwest_middleware::Error::Reqwest(e)) => {
                    let transient =
                        e.is_timeout() || e.is_connect() || (e.is_request() && !e.is_builder());
                    if more && repeatable && transient {
                        tokio::time::sleep(retry::delay(attempt, None, self.max_retry_delay)).await;
                        attempt += 1;
                        continue;
                    }
                    return Err(into_mw(error::from_reqwest(&e)));
                }
                Err(e) => return Err(e),
            }
        }
    }
}
