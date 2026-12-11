//! Long poll of `GET /companies/{ac}/numbers/{pn}/messages:wait` (the OTP flow), built on [`Client::raw`] so it works
//! whether or not the endpoint is in the generated code.

use std::time::{Duration, Instant};

use serde_json::Value;

use crate::client::{Client, RawOptions};
use crate::error::{Error, Result};

/// A caller filter over a message.
pub type Matcher = Box<dyn Fn(&Value) -> bool + Send + Sync>;
/// Pulls a value out of a message.
type Extractor<'a> = dyn Fn(&Value) -> Option<String> + 'a;

/// Options of [`Client::wait_for_message`] and [`Client::wait_for_code`].
pub struct WaitOptions {
    /// Start after this inbound message id (or an RFC 3339 instant).
    pub since: Option<String>,
    /// Bounds the whole wait (default 120 s).
    pub timeout: Duration,
    /// Server-side hold of each request (default 25 s, at most 30 s).
    pub poll_timeout: Duration,
    /// Only accept messages for which this returns true; others are skipped and never seen twice.
    pub matcher: Option<Matcher>,
    /// What [`Client::wait_for_code`] looks for in the body when the API found no candidate: digits, 4 to 8 of them.
    pub code_min_len: usize,
    /// Longest code looked for in the body.
    pub code_max_len: usize,
}

impl Default for WaitOptions {
    fn default() -> Self {
        WaitOptions {
            since: None,
            timeout: Duration::from_secs(120),
            poll_timeout: Duration::from_secs(25),
            matcher: None,
            code_min_len: 4,
            code_max_len: 8,
        }
    }
}

impl WaitOptions {
    /// Only accept messages for which `f` returns true.
    pub fn matching(mut self, f: impl Fn(&Value) -> bool + Send + Sync + 'static) -> Self {
        self.matcher = Some(Box::new(f));
        self
    }
}

/// The first run of `min..=max` ASCII digits in `s` (the default OTP pattern `\d{4,8}`, without a regex dependency).
fn first_code(s: &str, min: usize, max: usize) -> Option<String> {
    let bytes = s.as_bytes();
    let mut i = 0;
    while i < bytes.len() {
        if bytes[i].is_ascii_digit() {
            let start = i;
            while i < bytes.len() && bytes[i].is_ascii_digit() {
                i += 1;
            }
            // Same as the regex \d{4,8}: the leftmost match, as long as possible, up to `max` digits.
            if i - start >= min {
                return Some(s[start..start + (i - start).min(max)].to_string());
            }
        } else {
            i += 1;
        }
    }
    None
}

impl Client {
    /// Long-polls for the next inbound message on `pn` (a number you own) and returns it as JSON. Fails with
    /// [`Error::Timeout`] when [`WaitOptions::timeout`] elapses first.
    pub async fn wait_for_message(&self, ac: &str, pn: &str, opts: WaitOptions) -> Result<Value> {
        self.wait_for(ac, pn, &opts, None).await
    }

    /// Waits for the next inbound message that carries a one-time code and returns the code: the first `otp_candidates`
    /// entry the API extracted, else the first run of 4 to 8 digits of the body.
    pub async fn wait_for_code(&self, ac: &str, pn: &str, opts: WaitOptions) -> Result<String> {
        let (min, max) = (opts.code_min_len, opts.code_max_len);
        let pick = |m: &Value| -> Option<String> {
            if let Some(c) = m
                .get("otp_candidates")
                .and_then(Value::as_array)
                .and_then(|a| a.iter().filter_map(Value::as_str).find(|s| !s.is_empty()))
            {
                return Some(c.to_string());
            }
            m.get("body")
                .and_then(Value::as_str)
                .and_then(|b| first_code(b, min, max))
        };
        let msg = self.wait_for(ac, pn, &opts, Some(&pick)).await?;
        pick(&msg).ok_or_else(|| Error::Decode("message without a code".into()))
    }

    async fn wait_for(
        &self,
        ac: &str,
        pn: &str,
        opts: &WaitOptions,
        accept: Option<&Extractor<'_>>,
    ) -> Result<Value> {
        let enc = |s: &str| url::form_urlencoded::byte_serialize(s.as_bytes()).collect::<String>();
        let path = format!("/companies/{}/numbers/{}/messages:wait", enc(ac), enc(pn));
        let poll = if opts.poll_timeout.is_zero() || opts.poll_timeout > Duration::from_secs(30) {
            Duration::from_secs(25)
        } else {
            opts.poll_timeout
        };
        let deadline = Instant::now() + opts.timeout;
        let mut since = opts.since.clone();
        loop {
            let remaining = deadline.saturating_duration_since(Instant::now());
            if remaining.is_zero() {
                return Err(Error::Timeout(format!(
                    "no matching message within {:?}",
                    opts.timeout
                )));
            }
            let secs = poll.min(remaining).as_secs_f64().ceil().clamp(1.0, 30.0) as u64;
            let mut ro = RawOptions::default().query("timeout", secs);
            if let Some(s) = &since {
                ro = ro.query("since", s);
            }
            // The HTTP timeout must exceed the server-side hold.
            ro.timeout = Some(Duration::from_secs(secs + 10));
            let res = self.raw(reqwest::Method::GET, &path, ro).await?;
            // `timed_out` (or no message): hold again until the overall deadline.
            let Some(data) = res.get("data").filter(|d| !d.is_null()) else {
                continue;
            };
            let ok_user = opts.matcher.as_ref().is_none_or(|m| m(data));
            let ok = ok_user && accept.is_none_or(|a| a(data).is_some());
            if ok {
                return Ok(data.clone());
            }
            if let Some(id) = data
                .get("id")
                .and_then(Value::as_str)
                .filter(|s| !s.is_empty())
            {
                since = Some(id.to_string()); // continue after the skipped message: nothing is seen twice
            }
        }
    }
}

#[cfg(test)]
mod tests {
    use super::first_code;

    #[test]
    fn code_pattern_matches_like_the_regex() {
        assert_eq!(
            first_code("Your code is 123456.", 4, 8).as_deref(),
            Some("123456")
        );
        assert_eq!(
            first_code("ref 12 then 4821", 4, 8).as_deref(),
            Some("4821")
        );
        assert_eq!(first_code("no digits", 4, 8), None);
        assert_eq!(first_code("123", 4, 8), None);
        assert_eq!(first_code("1234567890", 4, 8).as_deref(), Some("12345678"));
    }
}
