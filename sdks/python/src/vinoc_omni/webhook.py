"""Webhook signature verification (same algorithm as the server: ``crates/auth/src/webhook.rs``).

Header ``X-Vinoc-Signature: t=<unix>,v1=<hex>[,v1=<hex>...]``; MAC = HMAC-SHA256(secret, ``"<t>.<raw body>"``).
"""

from __future__ import annotations

import hashlib
import hmac
import json
import re
import time
from typing import Any, Optional, Union

from .errors import WebhookSignatureError

SIGNATURE_HEADER = "X-Vinoc-Signature"
DEFAULT_TOLERANCE = 300

_INT = re.compile(r"^[+-]?[0-9]+$")
_HEX = re.compile(r"^(?:[0-9a-fA-F]{2})*$")

Bytesish = Union[str, bytes, bytearray]


def _b(v: Bytesish) -> bytes:
    return v.encode("utf-8") if isinstance(v, str) else bytes(v)


def _mac(secret: Bytesish, body: Bytesish, t: int) -> bytes:
    msg = str(t).encode() + b"." + _b(body)
    return hmac.new(_b(secret), msg, hashlib.sha256).digest()


class Webhook:
    """Static helpers; always pass the RAW request body (str or bytes), never a parsed object."""

    @staticmethod
    def sign(secret: Bytesish, body: Bytesish, t: int) -> str:
        """Header value ``t=<t>,v1=<hex>`` (for tests and local simulators)."""
        return f"t={int(t)},v1={_mac(secret, body, int(t)).hex()}"

    @staticmethod
    def verify(
        secret: Bytesish,
        body: Bytesish,
        header: Union[str, bytes],
        tolerance: int = DEFAULT_TOLERANCE,
        now: Optional[float] = None,
    ) -> None:
        """Raise ``WebhookSignatureError`` (reason ``malformed|expired|mismatch``) unless valid."""
        if isinstance(header, (bytes, bytearray)):
            header = bytes(header).decode("utf-8", "replace")
        if not isinstance(header, str):
            raise WebhookSignatureError("malformed", "malformed signature header")
        t: Optional[int] = None
        sigs = []
        for part in header.split(","):
            k, sep, v = part.strip().partition("=")
            if not sep:
                raise WebhookSignatureError("malformed", "malformed signature header")
            if k == "t":
                if not _INT.match(v):
                    raise WebhookSignatureError("malformed", "malformed signature header")
                t = int(v)
            elif k == "v1":
                if not _HEX.match(v):
                    raise WebhookSignatureError("malformed", "malformed signature header")
                sigs.append(bytes.fromhex(v))
        if t is None or not sigs:
            raise WebhookSignatureError("malformed", "malformed signature header")
        current = int(time.time() if now is None else now)
        if abs(current - t) > tolerance:
            raise WebhookSignatureError("expired", "signature timestamp outside tolerance")
        expected = _mac(secret, body, t)
        ok = False
        for s in sigs:  # no short circuit
            ok |= hmac.compare_digest(expected, s)
        if not ok:
            raise WebhookSignatureError("mismatch", "signature mismatch")

    @staticmethod
    def is_valid(
        secret: Bytesish,
        body: Bytesish,
        header: Union[str, bytes],
        tolerance: int = DEFAULT_TOLERANCE,
        now: Optional[float] = None,
    ) -> bool:
        try:
            Webhook.verify(secret, body, header, tolerance=tolerance, now=now)
            return True
        except WebhookSignatureError:
            return False

    @staticmethod
    def construct_event(
        secret: Bytesish,
        body: Bytesish,
        header: Union[str, bytes],
        tolerance: int = DEFAULT_TOLERANCE,
        now: Optional[float] = None,
    ) -> Any:
        """Verify, then parse the JSON body."""
        Webhook.verify(secret, body, header, tolerance=tolerance, now=now)
        return json.loads(_b(body).decode("utf-8"))
