//! Retry rules (`sdks/CONTRACT.md`): which answers are retried and for how long to wait.

use std::time::{Duration, SystemTime};

use rand::Rng;

/// Base of the exponential backoff.
pub(crate) const BASE_DELAY: Duration = Duration::from_millis(500);

/// 429 and the transient 5xx answers.
pub(crate) fn retryable_status(status: u16) -> bool {
    matches!(status, 429 | 500 | 502 | 503 | 504)
}

/// Methods that can be repeated without a second effect.
pub(crate) fn safe_method(m: &http::Method) -> bool {
    matches!(m.as_str(), "GET" | "HEAD" | "PUT" | "DELETE" | "OPTIONS")
}

/// `Retry-After`: delta-seconds (also fractional) or an HTTP-date.
pub(crate) fn parse_retry_after(v: &str, now: SystemTime) -> Option<Duration> {
    let v = v.trim();
    if v.is_empty() {
        return None;
    }
    if let Ok(secs) = v.parse::<f64>() {
        return (secs.is_finite() && secs >= 0.0).then(|| Duration::from_secs_f64(secs.min(1.0e9)));
    }
    let when = chrono::DateTime::parse_from_rfc2822(v).ok()?;
    let when: SystemTime = when.with_timezone(&chrono::Utc).into();
    Some(when.duration_since(now).unwrap_or_default())
}

/// Full jitter: a uniform delay in `[0, min(max, 0.5 s * 2^attempt)]`.
pub(crate) fn backoff(attempt: u32, max: Duration, unit: f64) -> Duration {
    let ceil = BASE_DELAY
        .checked_mul(1u32 << attempt.min(20))
        .unwrap_or(max)
        .min(max);
    ceil.mul_f64(unit.clamp(0.0, 1.0))
}

/// The wait before retry number `attempt + 1`: `Retry-After` (capped at `max`) when the server sent one, else the backoff.
pub(crate) fn delay(attempt: u32, retry_after: Option<Duration>, max: Duration) -> Duration {
    match retry_after {
        Some(d) => d.min(max),
        None => backoff(attempt, max, rand::thread_rng().gen::<f64>()),
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn retry_after_seconds_and_dates() {
        let now = SystemTime::UNIX_EPOCH + Duration::from_secs(1_445_412_480); // Wed, 21 Oct 2015 07:28:00 GMT
        assert_eq!(parse_retry_after("7", now), Some(Duration::from_secs(7)));
        assert_eq!(parse_retry_after(" 0 ", now), Some(Duration::ZERO));
        assert_eq!(
            parse_retry_after("1.5", now),
            Some(Duration::from_millis(1500))
        );
        assert_eq!(
            parse_retry_after("Wed, 21 Oct 2015 07:28:10 GMT", now),
            Some(Duration::from_secs(10))
        );
        assert_eq!(
            parse_retry_after("Wed, 21 Oct 2015 07:27:00 GMT", now),
            Some(Duration::ZERO)
        );
        assert_eq!(parse_retry_after("soon", now), None);
        assert_eq!(parse_retry_after("-3", now), None);
        assert_eq!(parse_retry_after("", now), None);
    }

    #[test]
    fn backoff_is_bounded_full_jitter() {
        let max = Duration::from_secs(30);
        assert_eq!(backoff(0, max, 1.0), Duration::from_millis(500));
        assert_eq!(backoff(1, max, 1.0), Duration::from_secs(1));
        assert_eq!(backoff(3, max, 0.5), Duration::from_secs(2));
        assert_eq!(backoff(40, max, 1.0), max);
        assert_eq!(backoff(2, max, 0.0), Duration::ZERO);
        for a in 0..10 {
            assert!(backoff(a, Duration::from_secs(2), 0.999) <= Duration::from_secs(2));
        }
    }

    #[test]
    fn retry_after_wins_and_is_capped() {
        assert_eq!(
            delay(0, Some(Duration::from_secs(7)), Duration::from_secs(30)),
            Duration::from_secs(7)
        );
        assert_eq!(
            delay(0, Some(Duration::from_secs(99)), Duration::from_secs(30)),
            Duration::from_secs(30)
        );
        assert!(delay(2, None, Duration::from_secs(30)) <= Duration::from_secs(2));
    }

    #[test]
    fn what_is_retried() {
        for s in [429, 500, 502, 503, 504] {
            assert!(retryable_status(s));
        }
        for s in [200, 400, 401, 404, 409, 422, 501] {
            assert!(!retryable_status(s));
        }
        assert!(
            safe_method(&http::Method::GET)
                && safe_method(&http::Method::PUT)
                && safe_method(&http::Method::DELETE)
        );
        assert!(!safe_method(&http::Method::POST) && !safe_method(&http::Method::PATCH));
    }
}
