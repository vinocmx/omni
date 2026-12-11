/// A fresh `Idempotency-Key`: a UUID v4 (36 characters of `[0-9a-f-]`, inside the 8-128 the API accepts).
///
/// Every `POST` gets one automatically (and keeps it across retries); call this when you want to remember the key, for
/// example to repeat a request after a crash.
pub fn new_idempotency_key() -> String {
    uuid::Uuid::new_v4().to_string()
}
