mod common;

use std::time::Duration;

use common::{client, Mock, Reply, AC};
use serde_json::json;
use vinoc_omni::{Error, WaitOptions};

const PN: &str = "PN4Q7M2XJ8VB";

#[tokio::test]
async fn the_wait_loops_on_timed_out_then_returns_the_message() {
    let mock = Mock::start(|_, i| {
        if i < 2 {
            Reply::json(200, json!({"timed_out": true, "data": null}))
        } else {
            Reply::json(
                200,
                json!({"timed_out": false, "data": {"id": "IM1", "body": "Code 4821"}}),
            )
        }
    })
    .await;
    let c = client(&mock).build().unwrap();
    let m = c
        .wait_for_message(
            AC,
            PN,
            WaitOptions {
                since: Some("IM0".into()),
                ..Default::default()
            },
        )
        .await
        .unwrap();
    assert_eq!(m["id"], "IM1");
    let reqs = mock.all();
    assert_eq!(reqs.len(), 3);
    assert_eq!(
        reqs[0].path(),
        format!("/api/v1/companies/{AC}/numbers/{PN}/messages:wait")
    );
    assert_eq!(reqs[0].query("since").as_deref(), Some("IM0"));
    assert_eq!(reqs[0].query("timeout").as_deref(), Some("25"));
}

#[tokio::test]
async fn a_match_filter_skips_messages_and_continues_after_them() {
    let mock = Mock::start(|r, _| match r.query("since").as_deref() {
        None => Reply::json(
            200,
            json!({"timed_out": false, "data": {"id": "IM1", "body": "promo"}}),
        ),
        Some("IM1") => Reply::json(
            200,
            json!({"timed_out": false, "data": {"id": "IM2", "body": "Your code is 7788"}}),
        ),
        Some(other) => panic!("unexpected since {other}"),
    })
    .await;
    let c = client(&mock).build().unwrap();
    let opts =
        WaitOptions::default().matching(|m| m["body"].as_str().unwrap_or("").contains("code"));
    let m = c.wait_for_message(AC, PN, opts).await.unwrap();
    assert_eq!(m["id"], "IM2");
    assert_eq!(mock.count(), 2);
}

#[tokio::test]
async fn wait_for_code_prefers_otp_candidates_then_the_body() {
    let mock = Mock::start(|_, _| Reply::json(200, json!({"timed_out": false, "data": {"id": "IM1", "body": "ref 99 code 123456", "otp_candidates": ["654321"]}}))).await;
    let c = client(&mock).build().unwrap();
    assert_eq!(
        c.wait_for_code(AC, PN, WaitOptions::default())
            .await
            .unwrap(),
        "654321"
    );

    let mock2 = Mock::start(|_, _| {
        Reply::json(
            200,
            json!({"timed_out": false, "data": {"id": "IM1", "body": "ref 99 code 123456"}}),
        )
    })
    .await;
    let c2 = client(&mock2).build().unwrap();
    assert_eq!(
        c2.wait_for_code(AC, PN, WaitOptions::default())
            .await
            .unwrap(),
        "123456"
    );
}

#[tokio::test]
async fn the_overall_timeout_is_a_timeout_error_and_the_http_timeout_exceeds_the_hold() {
    let mock = Mock::start(|_, _| Reply::json(200, json!({"timed_out": true, "data": null}))).await;
    let c = client(&mock).build().unwrap();
    let err = c
        .wait_for_message(
            AC,
            PN,
            WaitOptions {
                timeout: Duration::from_millis(300),
                poll_timeout: Duration::from_secs(1),
                ..Default::default()
            },
        )
        .await
        .unwrap_err();
    assert!(matches!(err, Error::Timeout(_)), "{err:?}");
    assert!(mock.count() >= 1);
    assert_eq!(mock.all()[0].query("timeout").as_deref(), Some("1"));
}
