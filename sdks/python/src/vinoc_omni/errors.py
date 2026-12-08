"""Typed errors. ``VinocError`` -> ``ApiError`` (an HTTP answer) -> subclasses chosen by ``error.code`` first, then status."""

from __future__ import annotations

import json
from typing import Any, Dict, Mapping, Optional

from ._retry import parse_retry_after

__all__ = [
    "VinocError",
    "VinocConfigError",
    "ApiError",
    "IdempotencyError",
    "InsufficientBalanceError",
    "ValidationError",
    "BadRequestError",
    "AuthenticationError",
    "PermissionError",
    "NotFoundError",
    "ConflictError",
    "RateLimitError",
    "ServerError",
    "VinocConnectionError",
    "VinocTimeoutError",
    "WebhookSignatureError",
    "error_from_response",
]

IDEMPOTENCY_CODES = frozenset(
    {
        "idempotency_key_required",
        "invalid_idempotency_key",
        "idempotency_key_reuse",
        "idempotency_in_progress",
    }
)


class VinocError(Exception):
    """Base class of every error raised by this SDK."""


class VinocConfigError(VinocError, ValueError):
    """Invalid client configuration (no credentials, both credential kinds...)."""


class VinocConnectionError(VinocError):
    """The request never produced an HTTP answer (DNS, refused, reset, TLS...)."""


class VinocTimeoutError(VinocError):
    """The request (or a long-poll wait) timed out."""


class WebhookSignatureError(VinocError):
    """Webhook signature check failed. ``reason`` is ``malformed``, ``expired`` or ``mismatch``."""

    def __init__(self, reason: str, message: Optional[str] = None) -> None:
        self.reason = reason
        super().__init__(message or f"webhook signature {reason}")


class ApiError(VinocError):
    """An HTTP error answer from the API."""

    def __init__(
        self,
        status: int,
        code: str,
        message: str,
        details: Any = None,
        request_id: Optional[str] = None,
        retry_after: Optional[float] = None,
        headers: Optional[Mapping[str, str]] = None,
        body: Optional[str] = None,
    ) -> None:
        super().__init__(message)
        self.status = status
        self.code = code
        self.message = message
        self.details = details
        self.request_id = request_id
        self.retry_after = retry_after
        self.headers: Dict[str, str] = dict(headers or {})
        self.body = body

    def __str__(self) -> str:
        s = f"{self.status} {self.code}: {self.message}"
        if self.request_id:
            s += f" (request_id={self.request_id})"
        return s

    def __repr__(self) -> str:
        return (
            f"{type(self).__name__}(status={self.status!r}, code={self.code!r}, "
            f"message={self.message!r}, request_id={self.request_id!r})"
        )


class IdempotencyError(ApiError):
    pass


class InsufficientBalanceError(ApiError):
    @property
    def top_up(self) -> Any:
        return self.details.get("top_up") if isinstance(self.details, dict) else None


class ValidationError(ApiError):
    @property
    def fields(self) -> Any:
        return self.details.get("fields") if isinstance(self.details, dict) else None


class BadRequestError(ApiError):
    pass


class AuthenticationError(ApiError):
    pass


class PermissionError(ApiError):  # noqa: A001 - canonical name from the SDK contract
    pass


class NotFoundError(ApiError):
    pass


class ConflictError(ApiError):
    pass


class RateLimitError(ApiError):
    pass


class ServerError(ApiError):
    pass


def _pick_class(status: int, code: str):
    if code in IDEMPOTENCY_CODES:
        return IdempotencyError
    if code == "insufficient_balance":
        return InsufficientBalanceError
    if status == 422 and code == "validation_error":
        return ValidationError
    if status == 400:
        return BadRequestError
    if status == 401:
        return AuthenticationError
    if status == 403:
        return PermissionError
    if status == 404:
        return NotFoundError
    if status == 409:
        return ConflictError
    if status == 429:
        return RateLimitError
    if status >= 500:
        return ServerError
    return ApiError


def error_from_response(status: int, headers: Mapping[str, str], body: Any) -> ApiError:
    """Map an HTTP answer to its typed error. ``body`` is bytes/str (raw) or None."""
    h = {str(k): str(v) for k, v in dict(headers or {}).items()}
    lower = {k.lower(): v for k, v in h.items()}
    if isinstance(body, (bytes, bytearray)):
        text = bytes(body).decode("utf-8", "replace")
    else:
        text = body or ""
    code = f"http_{status}"
    message = text[:200]
    details = None
    try:
        parsed = json.loads(text)
        env = parsed.get("error") if isinstance(parsed, dict) else None
        if isinstance(env, dict) and isinstance(env.get("code"), str):
            code = env["code"]
            message = str(env.get("message") or "")
            details = env.get("details")
    except ValueError:
        pass
    cls = _pick_class(status, code)
    return cls(
        status=status,
        code=code,
        message=message,
        details=details,
        request_id=lower.get("x-request-id"),
        retry_after=parse_retry_after(lower.get("retry-after")),
        headers=h,
        body=text[:2000],
    )
