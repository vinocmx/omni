use std::time::Duration;

use reqwest::Method;
use serde_json::Value;

use crate::apis::configuration::Configuration;
use crate::error::{Error, Result};
use crate::transport::{origin_of, Auth, Secret, Transport};

/// The default base URL (`servers[0].url` of the spec).
pub const DEFAULT_BASE_URL: &str = "https://omni.vinoc.mx/api/v1";

/// The client: credentials, base URL and the HTTP client with retries, idempotency keys and typed errors built in.
///
/// Cheap to clone (the connection pool is shared). Every generated call takes [`Client::config`]:
///
/// ```no_run
/// # async fn demo() -> vinoc_omni::Result<()> {
/// use vinoc_omni::{apis::numbers_api, Client};
/// let client = Client::builder().api_key("SK0123456789abcdef", "secret").company_id("AC0123456789abcdef0123456789abcdez").build()?;
/// let numbers = numbers_api::numbers_list(
///     client.config(),
///     numbers_api::NumbersListParams {
///         ac: client.company_id().unwrap().to_string(),
///         routed_to: None,
///         group: None,
///         q: None,
///         routing: None,
///         limit: Some(50),
///         cursor: None,
///     },
/// )
/// .await?;
/// # let _ = numbers; Ok(()) }
/// ```
#[derive(Clone)]
pub struct Client {
    config: Configuration,
    base_url: String,
    company_id: Option<String>,
    auth: Auth,
}

impl std::fmt::Debug for Client {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        f.debug_struct("Client")
            .field("base_url", &self.base_url)
            .field("company_id", &self.company_id)
            .field("auth", &self.auth)
            .finish()
    }
}

/// Builds a [`Client`]. Exactly one of [`api_key`](ClientBuilder::api_key) and [`bearer_token`](ClientBuilder::bearer_token);
/// without either, `VINOC_KEY_SID` + `VINOC_KEY_SECRET` are read from the environment. `VINOC_BASE_URL` overrides the base
/// URL and `VINOC_COMPANY_ID` sets [`Client::company_id`] unless given here.
#[derive(Default)]
pub struct ClientBuilder {
    api_key: Option<(String, String)>,
    bearer: Option<String>,
    base_url: Option<String>,
    company_id: Option<String>,
    timeout: Option<Duration>,
    connect_timeout: Option<Duration>,
    max_retries: Option<u32>,
    max_retry_delay: Option<Duration>,
    auto_idempotency_key: Option<bool>,
    user_agent_suffix: Option<String>,
    http: Option<reqwest::Client>,
}

impl std::fmt::Debug for ClientBuilder {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        f.debug_struct("ClientBuilder")
            .field(
                "api_key",
                &self.api_key.as_ref().map(|(sid, _)| format!("{sid}:***")),
            )
            .field("bearer", &self.bearer.as_ref().map(|_| "***"))
            .field("base_url", &self.base_url)
            .field("company_id", &self.company_id)
            .finish_non_exhaustive()
    }
}

impl ClientBuilder {
    /// HTTP Basic with an API key: `sid` (`SK...`) and its secret.
    pub fn api_key(mut self, sid: impl Into<String>, secret: impl Into<String>) -> Self {
        self.api_key = Some((sid.into(), secret.into()));
        self
    }

    /// `Authorization: Bearer <token>`.
    pub fn bearer_token(mut self, token: impl Into<String>) -> Self {
        self.bearer = Some(token.into());
        self
    }

    /// Overrides [`DEFAULT_BASE_URL`] (a trailing `/` is trimmed).
    pub fn base_url(mut self, url: impl Into<String>) -> Self {
        self.base_url = Some(url.into());
        self
    }

    /// The company id (`AC...`) exposed as [`Client::company_id`].
    pub fn company_id(mut self, id: impl Into<String>) -> Self {
        self.company_id = Some(id.into());
        self
    }

    /// Whole-request timeout of one attempt (default 30 s).
    pub fn timeout(mut self, d: Duration) -> Self {
        self.timeout = Some(d);
        self
    }

    /// Connection timeout (default 10 s).
    pub fn connect_timeout(mut self, d: Duration) -> Self {
        self.connect_timeout = Some(d);
        self
    }

    /// Retries after the first attempt (default 3; 0 turns retries off).
    pub fn max_retries(mut self, n: u32) -> Self {
        self.max_retries = Some(n);
        self
    }

    /// The longest wait between attempts, `Retry-After` included (default 30 s).
    pub fn max_retry_delay(mut self, d: Duration) -> Self {
        self.max_retry_delay = Some(d);
        self
    }

    /// Adds an `Idempotency-Key` to every `POST` that has none (default true).
    pub fn auto_idempotency_key(mut self, on: bool) -> Self {
        self.auto_idempotency_key = Some(on);
        self
    }

    /// Appended to the User-Agent: `vinoc-omni-rust/<version> MyApp/1.2`.
    pub fn user_agent_suffix(mut self, s: impl Into<String>) -> Self {
        self.user_agent_suffix = Some(s.into());
        self
    }

    /// Uses your own `reqwest::Client` (proxy, TLS roots, pool); `timeout` and `connect_timeout` are then yours to set on it.
    /// Keep redirects off (`reqwest::redirect::Policy::none()`): the API never redirects.
    pub fn http_client(mut self, c: reqwest::Client) -> Self {
        self.http = Some(c);
        self
    }

    /// Builds the client.
    pub fn build(self) -> Result<Client> {
        let env = |k: &str| std::env::var(k).ok().filter(|v| !v.is_empty());
        let auth = match (self.api_key, self.bearer) {
            (Some(_), Some(_)) => return Err(Error::Config("give either an API key or a bearer token, not both".into())),
            (Some((sid, secret)), None) => Auth::Basic { sid, secret: Secret(secret) },
            (None, Some(t)) => Auth::Bearer(Secret(t)),
            (None, None) => match (env("VINOC_KEY_SID"), env("VINOC_KEY_SECRET")) {
                (Some(sid), Some(secret)) => Auth::Basic { sid, secret: Secret(secret) },
                _ => return Err(Error::Config("no credentials: call api_key() or bearer_token(), or set VINOC_KEY_SID and VINOC_KEY_SECRET".into())),
            },
        };
        let base_url = self
            .base_url
            .or_else(|| env("VINOC_BASE_URL"))
            .unwrap_or_else(|| DEFAULT_BASE_URL.to_string());
        let base_url = base_url.trim_end_matches('/').to_string();
        let parsed = url::Url::parse(&base_url)
            .map_err(|e| Error::Config(format!("invalid base URL: {e}")))?;
        if !matches!(parsed.scheme(), "http" | "https") || parsed.host_str().is_none() {
            return Err(Error::Config(
                "the base URL must be http(s)://host/...".into(),
            ));
        }
        // Credentials are sent on every request: plain HTTP is only accepted for a loopback host (local mocks, tunnels).
        if parsed.scheme() == "http" && !is_loopback(&parsed) {
            return Err(Error::Config(
                "the base URL must use https (plain http is only accepted for localhost)".into(),
            ));
        }
        let company_id = self.company_id.or_else(|| env("VINOC_COMPANY_ID"));
        let user_agent = crate::version::user_agent(self.user_agent_suffix.as_deref());
        let http = match self.http {
            Some(c) => c,
            None => reqwest::Client::builder()
                .timeout(self.timeout.unwrap_or(Duration::from_secs(30)))
                .connect_timeout(self.connect_timeout.unwrap_or(Duration::from_secs(10)))
                .redirect(reqwest::redirect::Policy::none())
                .build()
                .map_err(|e| Error::Config(e.to_string()))?,
        };
        let transport = Transport {
            auth: auth.clone(),
            user_agent: user_agent.clone(),
            max_retries: self.max_retries.unwrap_or(3),
            max_retry_delay: self.max_retry_delay.unwrap_or(Duration::from_secs(30)),
            auto_idempotency_key: self.auto_idempotency_key.unwrap_or(true),
            origin: origin_of(&parsed),
        };
        let mut config = Configuration::new();
        config.base_path = base_url.clone();
        config.user_agent = Some(user_agent);
        config.client = reqwest_middleware::ClientBuilder::new(http)
            .with(transport)
            .build();
        Ok(Client {
            config,
            base_url,
            company_id,
            auth,
        })
    }
}

/// Options of [`Client::raw`].
#[derive(Debug, Clone, Default)]
pub struct RawOptions {
    /// Query parameters.
    pub query: Vec<(String, String)>,
    /// JSON body.
    pub body: Option<Value>,
    /// Extra headers.
    pub headers: Vec<(String, String)>,
    /// Replaces the client's timeout for this call.
    pub timeout: Option<Duration>,
    /// The `Idempotency-Key` of a POST (default: generated).
    pub idempotency_key: Option<String>,
}

impl RawOptions {
    /// Adds a query parameter.
    pub fn query(mut self, k: impl Into<String>, v: impl ToString) -> Self {
        self.query.push((k.into(), v.to_string()));
        self
    }

    /// Sets the JSON body.
    pub fn json(mut self, v: impl serde::Serialize) -> Self {
        self.body = serde_json::to_value(v).ok();
        self
    }
}

impl Client {
    /// A builder.
    pub fn builder() -> ClientBuilder {
        ClientBuilder::default()
    }

    /// A client configured from `VINOC_KEY_SID`, `VINOC_KEY_SECRET`, `VINOC_BASE_URL` and `VINOC_COMPANY_ID`.
    pub fn from_env() -> Result<Client> {
        ClientBuilder::default().build()
    }

    /// The configuration to pass as the first argument of every generated call.
    pub fn config(&self) -> &Configuration {
        &self.config
    }

    /// The company id from the builder or `VINOC_COMPANY_ID`. Generated calls still take the company path parameter (`ac`).
    pub fn company_id(&self) -> Option<&str> {
        self.company_id.as_deref()
    }

    /// The base URL without a trailing slash.
    pub fn base_url(&self) -> &str {
        &self.base_url
    }

    /// A generic request through the SAME transport as the generated calls (credentials, retries, idempotency, errors): the
    /// escape hatch for endpoints newer than the SDK. `path` starts with `/` and is relative to the base URL; escape path
    /// segments yourself. Returns the decoded JSON (`Value::Null` for an empty answer).
    pub async fn raw(&self, method: Method, path: &str, opts: RawOptions) -> Result<Value> {
        let url = format!("{}/{}", self.base_url, path.trim_start_matches('/'));
        let mut rb = self.config.client.request(method, url);
        if !opts.query.is_empty() {
            rb = rb.query(&opts.query);
        }
        for (k, v) in &opts.headers {
            rb = rb.header(k.as_str(), v.as_str());
        }
        if let Some(k) = &opts.idempotency_key {
            rb = rb.header("Idempotency-Key", k.as_str());
        }
        if let Some(t) = opts.timeout {
            rb = rb.timeout(t);
        }
        if let Some(b) = &opts.body {
            rb = rb.json(b);
        }
        let resp = rb.send().await?;
        let bytes = resp
            .bytes()
            .await
            .map_err(|e| crate::error::from_reqwest(&e))?;
        if bytes.iter().all(u8::is_ascii_whitespace) {
            return Ok(Value::Null);
        }
        serde_json::from_slice(&bytes).map_err(|e| Error::Decode(e.to_string()))
    }
}

fn is_loopback(u: &url::Url) -> bool {
    match u.host() {
        Some(url::Host::Domain(d)) => d.eq_ignore_ascii_case("localhost"),
        Some(url::Host::Ipv4(ip)) => ip.is_loopback(),
        Some(url::Host::Ipv6(ip)) => ip.is_loopback(),
        None => false,
    }
}
