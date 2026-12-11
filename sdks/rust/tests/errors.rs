mod common;

use common::{client, Mock, Reply};
use serde_json::{json, Value};
use vinoc_omni::apis::numbers_api;
use vinoc_omni::{Error, ErrorKind};

fn kind_of(class: &str) -> ErrorKind {
    match class {
        "IdempotencyError" => ErrorKind::Idempotency,
        "InsufficientBalanceError" => ErrorKind::InsufficientBalance,
        "ValidationError" => ErrorKind::Validation,
        "BadRequestError" => ErrorKind::BadRequest,
        "AuthenticationError" => ErrorKind::Authentication,
        "PermissionError" => ErrorKind::Permission,
        "NotFoundError" => ErrorKind::NotFound,
        "ConflictError" => ErrorKind::Conflict,
        "RateLimitError" => ErrorKind::RateLimit,
        "ServerError" => ErrorKind::Server,
        "ApiError" => ErrorKind::Other,
        other => panic!("unknown class {other}"),
    }
}

#[tokio::test]
async fn every_case_of_the_shared_error_conformance_file() {
    let doc: Value = serde_json::from_str(
        &std::fs::read_to_string(concat!(
            env!("CARGO_MANIFEST_DIR"),
            "/../conformance/errors.json"
        ))
        .unwrap(),
    )
    .unwrap();
    let cases = doc["cases"].as_array().unwrap();
    assert!(cases.len() >= 15, "only {} cases", cases.len());
    for case in cases {
        let case = case.clone();
        let c2 = case.clone();
        let mock = Mock::start(move |_, _| {
            let status = c2["status"].as_u64().unwrap() as u16;
            let mut reply = match c2.get("raw_body").and_then(Value::as_str) {
                Some(raw) => Reply::raw(status, raw),
                None => Reply::json(status, c2["body"].clone()),
            };
            if let Some(h) = c2.get("headers").and_then(Value::as_object) {
                for (k, v) in h {
                    reply = reply.header(k, v.as_str().unwrap());
                }
            }
            reply.header("X-Request-Id", "req_123")
        })
        .await;
        // No retries: 429 and 5xx cases are about the mapping.
        let c = client(&mock).max_retries(0).build().unwrap();
        let params = numbers_api::NumbersListParams {
            ac: "AC1".into(),
            routed_to: None,
            group: None,
            q: None,
            routing: None,
            limit: None,
            cursor: None,
        };
        let err: Error = numbers_api::numbers_list(c.config(), params)
            .await
            .unwrap_err()
            .into();
        let api = err
            .as_api()
            .unwrap_or_else(|| panic!("not an API error: {err:?} for {case}"));
        let name = format!("{}/{}", case["class"], case["code"]);
        assert_eq!(api.kind, kind_of(case["class"].as_str().unwrap()), "{name}");
        assert_eq!(api.code, case["code"].as_str().unwrap(), "{name}");
        assert_eq!(
            api.status as u64,
            case["status"].as_u64().unwrap(),
            "{name}"
        );
        assert_eq!(api.request_id.as_deref(), Some("req_123"), "{name}");
        if let Some(top) = case.get("top_up") {
            assert_eq!(api.top_up(), Some(top), "{name}");
        }
        if let Some(fields) = case.get("fields") {
            assert_eq!(api.fields(), Some(fields), "{name}");
        }
        if let Some(ra) = case.get("retry_after").and_then(Value::as_f64) {
            assert_eq!(api.retry_after.map(|d| d.as_secs_f64()), Some(ra), "{name}");
        }
        if case.get("raw_body").is_some() {
            assert!(api.message.chars().count() <= 200, "{name}");
        }
    }
}

#[tokio::test]
async fn a_long_non_json_body_is_truncated_and_headers_are_kept() {
    let long = "x".repeat(5000);
    let mock = Mock::start(move |_, _| Reply::raw(502, &long).header("X-Custom", "yes")).await;
    let c = client(&mock).max_retries(0).build().unwrap();
    let params = numbers_api::NumbersListParams {
        ac: "AC1".into(),
        routed_to: None,
        group: None,
        q: None,
        routing: None,
        limit: None,
        cursor: None,
    };
    let err: Error = numbers_api::numbers_list(c.config(), params)
        .await
        .unwrap_err()
        .into();
    let api = err.as_api().unwrap();
    assert_eq!((api.code.as_str(), api.message.len()), ("http_502", 200));
    assert_eq!(api.headers.get("x-custom").map(String::as_str), Some("yes"));
}

#[tokio::test]
async fn invalid_limit_is_a_bad_request_with_its_code() {
    let mock = Mock::start(|_, _| Reply::json(400, json!({"error": {"code": "invalid_limit", "message": "limit must be between 1 and 200."}}))).await;
    let c = client(&mock).build().unwrap();
    let params = numbers_api::NumbersListParams {
        ac: "AC1".into(),
        routed_to: None,
        group: None,
        q: None,
        routing: None,
        limit: Some(0),
        cursor: None,
    };
    let err: Error = numbers_api::numbers_list(c.config(), params)
        .await
        .unwrap_err()
        .into();
    assert_eq!(
        (err.kind(), err.code()),
        (Some(ErrorKind::BadRequest), Some("invalid_limit"))
    );
    assert_eq!(mock.count(), 1, "a 400 is not retried");
}
