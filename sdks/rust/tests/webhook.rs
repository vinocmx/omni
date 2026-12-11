use serde_json::Value;
use vinoc_omni::{Error, VerifyOptions, Webhook, WebhookFailure};

fn vectors() -> Vec<Value> {
    let doc: Value = serde_json::from_str(
        &std::fs::read_to_string(concat!(
            env!("CARGO_MANIFEST_DIR"),
            "/../conformance/webhook-vectors.json"
        ))
        .unwrap(),
    )
    .unwrap();
    doc["vectors"].as_array().unwrap().clone()
}

#[test]
fn every_shared_vector() {
    let vs = vectors();
    assert!(vs.len() >= 15, "only {} vectors", vs.len());
    for v in vs {
        let name = v["name"].as_str().unwrap();
        let opts = VerifyOptions {
            tolerance_secs: v["tolerance"].as_u64().unwrap(),
            now: Some(v["now"].as_i64().unwrap()),
        };
        let res = Webhook::verify_with(
            v["secret"].as_str().unwrap(),
            v["body"].as_str().unwrap().as_bytes(),
            v["header"].as_str().unwrap(),
            opts,
        );
        if v["valid"].as_bool().unwrap() {
            assert!(res.is_ok(), "{name}: {res:?}");
        } else {
            let want = v["reason"].as_str().unwrap();
            assert_eq!(res.unwrap_err().reason.as_str(), want, "{name}");
        }
    }
}

#[test]
fn sign_round_trips_and_construct_event_parses() {
    let body = br#"{"status":"delivered","segments":1}"#;
    let now = std::time::SystemTime::now()
        .duration_since(std::time::UNIX_EPOCH)
        .unwrap()
        .as_secs() as i64;
    let header = Webhook::sign("whsec_x", body, now);
    assert!(Webhook::is_valid("whsec_x", body, &header));
    assert!(!Webhook::is_valid("whsec_y", body, &header));
    let ev = Webhook::construct_event("whsec_x", body, &header).unwrap();
    assert_eq!(ev["status"], "delivered");
    let err = Webhook::construct_event("whsec_y", body, &header).unwrap_err();
    assert!(matches!(err, Error::WebhookSignature(ref e) if e.reason == WebhookFailure::Mismatch));
    let old = Webhook::sign("whsec_x", body, now - 1000);
    assert!(
        !Webhook::is_valid("whsec_x", body, &old),
        "older than the default 300 s tolerance"
    );
}
