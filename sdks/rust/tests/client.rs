mod common;

use std::time::Duration;

use common::{client, Mock, Reply, AC};
use serde_json::json;
use vinoc_omni::apis::{messages_api, numbers_api};
use vinoc_omni::models::SendMessageBody;
use vinoc_omni::{Client, Error, ErrorKind};

fn send_params(key: Option<&str>) -> messages_api::MessagesSendParams {
    messages_api::MessagesSendParams {
        ac: AC.to_string(),
        send_message_body: SendMessageBody::new("Hola".into(), "+5215522222222".into()),
        idempotency_key: key.map(str::to_string),
    }
}

fn list_params(cursor: Option<&str>, limit: Option<i32>) -> numbers_api::NumbersListParams {
    numbers_api::NumbersListParams {
        ac: AC.to_string(),
        routed_to: None,
        group: None,
        q: None,
        routing: None,
        limit,
        cursor: cursor.map(str::to_string),
    }
}

#[tokio::test]
async fn basic_auth_base_url_user_agent_and_round_trip_of_send_sms() {
    let mock = Mock::start(|_, _| Reply::json(202, json!({}))).await;
    let c = client(&mock)
        .user_agent_suffix("MyApp/1.2")
        .build()
        .unwrap();
    messages_api::messages_send(c.config(), send_params(None))
        .await
        .map_err(Error::from)
        .unwrap();
    let r = mock.last();
    assert_eq!(r.method, "POST");
    assert_eq!(r.path(), format!("/api/v1/companies/{AC}/messages"));
    // base64("SK0123456789abcdef:s3cret-value")
    assert_eq!(
        r.header("authorization"),
        Some("Basic U0swMTIzNDU2Nzg5YWJjZGVmOnMzY3JldC12YWx1ZQ==")
    );
    assert_eq!(
        r.header("user-agent"),
        Some(format!("vinoc-omni-rust/{} MyApp/1.2", vinoc_omni::VERSION).as_str())
    );
    assert_eq!(r.json(), json!({"body": "Hola", "to": "+5215522222222"}));
}

#[tokio::test]
async fn bearer_token_and_query_of_list_numbers() {
    let mock = Mock::start(|_, _| Reply::json(200, json!({"data": [], "next_cursor": null}))).await;
    let c = Client::builder()
        .bearer_token("tok_123")
        .base_url(format!("{}/", mock.base_url()))
        .build()
        .unwrap();
    assert_eq!(
        c.base_url(),
        mock.base_url(),
        "the trailing slash is trimmed"
    );
    numbers_api::numbers_list(c.config(), list_params(Some("abc"), Some(25)))
        .await
        .map_err(Error::from)
        .unwrap();
    let r = mock.last();
    assert_eq!(r.header("authorization"), Some("Bearer tok_123"));
    assert_eq!(r.path(), format!("/api/v1/companies/{AC}/numbers"));
    assert_eq!(r.query("limit").as_deref(), Some("25"));
    assert_eq!(r.query("cursor").as_deref(), Some("abc"));
    assert_eq!(
        r.header("user-agent"),
        Some(format!("vinoc-omni-rust/{}", vinoc_omni::VERSION).as_str())
    );
}

#[tokio::test]
async fn credentials_come_from_the_environment_and_exactly_one_kind_is_allowed() {
    // Process-wide variables: this is the only test that touches them.
    std::env::set_var("VINOC_KEY_SID", "SKenv");
    std::env::set_var("VINOC_KEY_SECRET", "envsecret");
    std::env::set_var("VINOC_COMPANY_ID", "ACenv");
    std::env::set_var("VINOC_BASE_URL", "http://127.0.0.1:9/api/v1/");
    let c = Client::from_env().unwrap();
    assert_eq!(c.company_id(), Some("ACenv"));
    assert_eq!(c.base_url(), "http://127.0.0.1:9/api/v1");
    for k in [
        "VINOC_KEY_SID",
        "VINOC_KEY_SECRET",
        "VINOC_COMPANY_ID",
        "VINOC_BASE_URL",
    ] {
        std::env::remove_var(k);
    }
    assert!(
        matches!(Client::from_env(), Err(Error::Config(_))),
        "no credentials"
    );
    assert!(
        matches!(
            Client::builder()
                .api_key("SK1", "x")
                .bearer_token("t")
                .build(),
            Err(Error::Config(_))
        ),
        "both kinds"
    );
    assert!(matches!(
        Client::builder()
            .bearer_token("t")
            .base_url("not a url")
            .build(),
        Err(Error::Config(_))
    ));
    assert_eq!(
        Client::builder()
            .bearer_token("t")
            .build()
            .unwrap()
            .base_url(),
        vinoc_omni::DEFAULT_BASE_URL
    );
}

#[tokio::test]
async fn the_secret_never_appears_in_debug_output() {
    let mock = Mock::start(|_, _| Reply::json(200, json!({}))).await;
    let b = client(&mock).company_id("AC1");
    let shown_builder = format!("{b:?}");
    let c = b.build().unwrap();
    let shown = format!("{c:?} {:?} {c:#?}", c.config());
    for text in [shown, shown_builder] {
        assert!(!text.contains("s3cret-value"), "{text}");
        assert!(!text.contains("U0swMTIz"), "{text}");
    }
    let c2 = Client::builder()
        .bearer_token("tok_very_secret")
        .build()
        .unwrap();
    assert!(!format!("{c2:?} {:?}", c2.config()).contains("tok_very_secret"));
}

#[tokio::test]
async fn idempotency_key_is_added_stable_across_retries_and_overridable() {
    let mock = Mock::start(|_, i| {
        if i < 2 {
            Reply::json(
                503,
                json!({"error": {"code": "unavailable", "message": "x"}}),
            )
        } else {
            Reply::json(202, json!({}))
        }
    })
    .await;
    let c = client(&mock).build().unwrap();
    messages_api::messages_send(c.config(), send_params(None))
        .await
        .map_err(Error::from)
        .unwrap();
    let reqs = mock.all();
    assert_eq!(reqs.len(), 3);
    let keys: Vec<_> = reqs
        .iter()
        .map(|r| r.header("idempotency-key").unwrap().to_string())
        .collect();
    assert!(keys[0].len() >= 8 && keys[0].len() <= 128, "{}", keys[0]);
    assert!(
        keys.iter().all(|k| *k == keys[0]),
        "same key on every attempt: {keys:?}"
    );

    let mock2 = Mock::start(|_, _| Reply::json(202, json!({"data": []}))).await;
    let c2 = client(&mock2).build().unwrap();
    messages_api::messages_send(c2.config(), send_params(Some("my-own-key-1")))
        .await
        .map_err(Error::from)
        .unwrap();
    assert_eq!(mock2.last().header("idempotency-key"), Some("my-own-key-1"));

    let off = client(&mock2).auto_idempotency_key(false).build().unwrap();
    messages_api::messages_send(off.config(), send_params(None))
        .await
        .map_err(Error::from)
        .unwrap();
    assert_eq!(mock2.last().header("idempotency-key"), None);

    // GET never gets one.
    numbers_api::numbers_list(c2.config(), list_params(None, None))
        .await
        .map_err(Error::from)
        .unwrap();
    assert_eq!(mock2.last().header("idempotency-key"), None);
}

#[tokio::test]
async fn retries_429_with_retry_after_and_503_on_get() {
    let mock = Mock::start(|_, i| match i {
        0 => Reply::json(
            429,
            json!({"error": {"code": "rate_limited", "message": "slow"}}),
        )
        .header("Retry-After", "7"),
        1 => Reply::json(
            503,
            json!({"error": {"code": "unavailable", "message": "x"}}),
        ),
        _ => Reply::json(200, json!({"data": [], "next_cursor": null})),
    })
    .await;
    // Retry-After 7 s is capped at max_retry_delay (5 ms here): the call finishes at once.
    let started = std::time::Instant::now();
    let c = client(&mock).build().unwrap();
    numbers_api::numbers_list(c.config(), list_params(None, None))
        .await
        .map_err(Error::from)
        .unwrap();
    assert_eq!(mock.count(), 3);
    assert!(started.elapsed() < Duration::from_secs(2));
}

#[tokio::test]
async fn retry_after_is_honoured_up_to_the_cap() {
    let mock = Mock::start(|_, i| {
        if i == 0 {
            Reply::json(
                429,
                json!({"error": {"code": "rate_limited", "message": "slow"}}),
            )
            .header("Retry-After", "1")
        } else {
            Reply::json(200, json!({"data": [], "next_cursor": null}))
        }
    })
    .await;
    let c = client(&mock)
        .max_retry_delay(Duration::from_secs(5))
        .build()
        .unwrap();
    let started = std::time::Instant::now();
    numbers_api::numbers_list(c.config(), list_params(None, None))
        .await
        .map_err(Error::from)
        .unwrap();
    assert!(
        started.elapsed() >= Duration::from_millis(990),
        "waited {:?}",
        started.elapsed()
    );
}

#[tokio::test]
async fn a_post_without_a_key_is_not_retried_on_500_but_on_429() {
    let mock = Mock::start(|_, _| {
        Reply::json(
            500,
            json!({"error": {"code": "internal", "message": "boom"}}),
        )
    })
    .await;
    let c = client(&mock).auto_idempotency_key(false).build().unwrap();
    let err: Error = messages_api::messages_send(c.config(), send_params(None))
        .await
        .unwrap_err()
        .into();
    assert_eq!(mock.count(), 1, "no retry of a keyless POST on 5xx");
    assert_eq!(err.kind(), Some(ErrorKind::Server));

    let mock2 = Mock::start(|_, i| {
        if i == 0 {
            Reply::json(
                429,
                json!({"error": {"code": "rate_limited", "message": "x"}}),
            )
        } else {
            Reply::json(202, json!({}))
        }
    })
    .await;
    let c2 = client(&mock2).auto_idempotency_key(false).build().unwrap();
    messages_api::messages_send(c2.config(), send_params(None))
        .await
        .map_err(Error::from)
        .unwrap();
    assert_eq!(mock2.count(), 2, "429 is always retried");
}

#[tokio::test]
async fn retries_are_exhausted_into_a_typed_error() {
    let mock = Mock::start(|_, _| {
        Reply::json(
            503,
            json!({"error": {"code": "upstream_unavailable", "message": "try later"}}),
        )
        .header("X-Request-Id", "req_9")
    })
    .await;
    let c = client(&mock).max_retries(2).build().unwrap();
    let err: Error = numbers_api::numbers_list(c.config(), list_params(None, None))
        .await
        .unwrap_err()
        .into();
    assert_eq!(mock.count(), 3, "first attempt + 2 retries");
    let api = err.as_api().expect("an API error");
    assert_eq!(
        (api.status, api.code.as_str(), api.kind),
        (503, "upstream_unavailable", ErrorKind::Server)
    );
    assert_eq!(api.request_id.as_deref(), Some("req_9"));
    assert!(!err.to_string().to_lowercase().contains("authorization"));

    let zero = client(&mock).max_retries(0).build().unwrap();
    let before = mock.count();
    let _ = numbers_api::numbers_list(zero.config(), list_params(None, None))
        .await
        .unwrap_err();
    assert_eq!(mock.count(), before + 1, "max_retries(0) turns retries off");
}

#[tokio::test]
async fn a_slow_server_is_a_timeout_and_a_closed_port_a_connection_error() {
    let mock = Mock::start(|_, _| {
        Reply::json(200, json!({"data": [], "next_cursor": null}))
            .delayed(Duration::from_millis(600))
    })
    .await;
    let c = client(&mock)
        .timeout(Duration::from_millis(100))
        .max_retries(1)
        .build()
        .unwrap();
    let err: Error = numbers_api::numbers_list(c.config(), list_params(None, None))
        .await
        .unwrap_err()
        .into();
    assert!(err.is_timeout(), "{err:?}");
    assert_eq!(mock.count(), 2, "a timeout of a GET is retried");

    let gone = Client::builder()
        .api_key("SK1", "x")
        .base_url("http://127.0.0.1:1/api/v1")
        .max_retries(0)
        .build()
        .unwrap();
    let err: Error = numbers_api::numbers_list(gone.config(), list_params(None, None))
        .await
        .unwrap_err()
        .into();
    assert!(matches!(err, Error::Connection(_)), "{err:?}");
}

#[tokio::test]
async fn raw_goes_through_the_same_transport() {
    let mock = Mock::start(|r, i| match (r.path(), i) {
        (_, 0) => Reply::json(
            503,
            json!({"error": {"code": "unavailable", "message": "x"}}),
        ),
        ("/api/v1/future/thing", _) => Reply::json(200, json!({"ok": true, "n": 7})),
        _ => Reply::raw(404, ""),
    })
    .await;
    let c = client(&mock).build().unwrap();
    let v = c
        .raw(
            reqwest::Method::POST,
            "/future/thing",
            vinoc_omni::RawOptions::default()
                .query("a", 1)
                .json(json!({"x": "y"})),
        )
        .await
        .unwrap();
    assert_eq!(v, json!({"ok": true, "n": 7}));
    let reqs = mock.all();
    assert_eq!(reqs.len(), 2, "retried with the auto key");
    assert_eq!(reqs[1].query("a").as_deref(), Some("1"));
    assert_eq!(reqs[1].json(), json!({"x": "y"}));
    assert_eq!(
        reqs[0].header("idempotency-key"),
        reqs[1].header("idempotency-key")
    );
    assert_eq!(
        reqs[1]
            .header("authorization")
            .map(|a| a.starts_with("Basic ")),
        Some(true)
    );
    let err = c
        .raw(
            reqwest::Method::GET,
            "/missing",
            vinoc_omni::RawOptions::default(),
        )
        .await
        .unwrap_err();
    assert_eq!(err.kind(), Some(ErrorKind::NotFound));
    assert_eq!(err.code(), Some("http_404"));
}

#[test]
fn version_constant_equals_sdks_version_and_cargo_version() {
    let file = std::fs::read_to_string(concat!(env!("CARGO_MANIFEST_DIR"), "/../VERSION")).unwrap();
    assert_eq!(
        vinoc_omni::VERSION,
        file.trim(),
        "src/version.rs differs from sdks/VERSION"
    );
    assert_eq!(
        env!("CARGO_PKG_VERSION"),
        file.trim(),
        "Cargo.toml version differs from sdks/VERSION"
    );
}

#[test]
fn plain_http_is_only_accepted_for_loopback() {
    for ok in [
        "https://omni.vinoc.mx/api/v1",
        "http://127.0.0.1:8080/api/v1",
        "http://localhost/api/v1",
        "http://[::1]:9/api/v1",
    ] {
        assert!(
            Client::builder()
                .api_key("SK1", "x")
                .base_url(ok)
                .build()
                .is_ok(),
            "{ok}"
        );
    }
    for bad in [
        "http://omni.vinoc.mx/api/v1",
        "http://10.0.0.5/api/v1",
        "ftp://x/api",
        "http://localhost.evil.com/",
    ] {
        assert!(
            matches!(
                Client::builder().api_key("SK1", "x").base_url(bad).build(),
                Err(Error::Config(_))
            ),
            "{bad}"
        );
    }
}
