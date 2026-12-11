//! Verifies the signature of a webhook with the RAW request body.
//!
//!     cargo run --example verify_webhook

use vinoc_omni::{Error, Webhook};

fn main() -> Result<(), Error> {
    let secret = "whsec_test_0123456789abcdef";
    let body = br#"{"schema":1,"status":"delivered"}"#; // the raw bytes you received, never re-serialized JSON
                                                        // In a real handler this is the `X-Vinoc-Signature` request header.
    let header = Webhook::sign(
        secret,
        body,
        std::time::SystemTime::now()
            .duration_since(std::time::UNIX_EPOCH)
            .unwrap()
            .as_secs() as i64,
    );
    let event = Webhook::construct_event(secret, body, &header)?; // WebhookSignatureError (`malformed`, `expired`, `mismatch`) otherwise
    println!("verified event: status={}", event["status"]);
    Ok(())
}
