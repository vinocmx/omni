"""``VinocClient``: auth, User-Agent, retries, idempotency and typed errors for EVERY generated operation.

The generated ``ApiClient`` is subclassed (``call_api`` is its single HTTP choke point), and the generated ``*Api``
classes are exposed per spec tag by introspection, so a regenerated spec needs no hand-written change.
"""

from __future__ import annotations

import base64
import functools
import importlib
import inspect
import json
import logging
import os
import pkgutil
import socket
import time
from dataclasses import dataclass
from typing import Any, Callable, Dict, List, Mapping, Optional, Tuple, Union
from urllib.parse import urlencode

import urllib3

from . import numbers_wait
from ._retry import RetryPolicy, parse_retry_after
from ._version import USER_AGENT, __version__
from .errors import (
    VinocConfigError,
    VinocConnectionError,
    VinocTimeoutError,
    error_from_response,
)
from .generated.api_client import ApiClient
from .generated.configuration import Configuration
from .generated.exceptions import ApiException
from .idempotency import HEADER as IDEMPOTENCY_HEADER
from .idempotency import new_idempotency_key

DEFAULT_BASE_URL = "https://omni.vinoc.mx/api/v1"
DEFAULT_TIMEOUT = 30.0
DEFAULT_CONNECT_TIMEOUT = 10.0

_REDACTED = "***"
_SECRET_HEADERS = {"authorization", "proxy-authorization", "cookie", "set-cookie", "x-api-key"}

_BASE_LOGGER = logging.getLogger("vinoc_omni")


def redact_headers(headers: Optional[Mapping[str, Any]]) -> Dict[str, Any]:
    return {k: (_REDACTED if k.lower() in _SECRET_HEADERS else v) for k, v in dict(headers or {}).items()}


@dataclass
class RawResponse:
    status: int
    headers: Mapping[str, str]
    data: Any  # decoded JSON (None for an empty body)

    @property
    def idempotent_replayed(self) -> bool:
        return str(self.headers.get("Idempotent-Replayed", "")).lower() == "true"


class _Auth:
    """Holds the Authorization header value; every representation prints ``***``."""

    __slots__ = ("_value",)

    def __init__(self, value: str) -> None:
        self._value = value

    @property
    def header(self) -> str:
        return self._value

    def __repr__(self) -> str:
        return "<credentials ***>"

    __str__ = __repr__

    def __reduce__(self):  # never pickle secrets by accident
        raise TypeError("credentials are not picklable")


def _resolve_api_key(api_key: Any) -> Tuple[str, str]:
    if isinstance(api_key, Mapping):
        sid, secret = api_key.get("sid"), api_key.get("secret")
    elif isinstance(api_key, (tuple, list)) and len(api_key) == 2:
        sid, secret = api_key
    else:
        sid, secret = getattr(api_key, "sid", None), getattr(api_key, "secret", None)
    if not sid or not secret:
        raise VinocConfigError("api_key must be (sid, secret) or {'sid': ..., 'secret': ...}")
    return str(sid), str(secret)


class _Transport:
    """Retries, idempotency keys, auth and error mapping around ``RESTClientObject.request``."""

    def __init__(self, client: "VinocClient") -> None:
        self.c = client

    def execute(self, send: Callable[..., Any], method: str, url: str, headers, body, post_params, request_timeout):
        c = self.c
        method = method.upper()
        h: Dict[str, Any] = dict(headers or {})
        lower = {k.lower() for k in h}
        h = {k: v for k, v in h.items() if k.lower() != "authorization"}
        h["Authorization"] = c._auth.header
        if method == "POST" and c._auto_idempotency and "idempotency-key" not in lower:
            h[IDEMPOTENCY_HEADER] = new_idempotency_key()
            lower.add("idempotency-key")
        has_key = "idempotency-key" in lower
        timeout = request_timeout
        if timeout is None:
            timeout = (c._connect_timeout, c._timeout)
        elif isinstance(timeout, (int, float)):
            timeout = (c._connect_timeout, float(timeout))
        policy = c._retry
        attempt = 0
        while True:
            c._log("request", method=method, url=url, headers=redact_headers(h), attempt=attempt + 1)
            try:
                resp = send(method, url, headers=h, body=body, post_params=post_params, _request_timeout=timeout)
                data = resp.read()
            except ApiException as e:  # rest.py wraps TLS failures
                raise VinocConnectionError(f"{method} {url}: {e.reason}") from e
            except Exception as e:  # noqa: BLE001
                kind = _classify(e)
                if kind is None:
                    raise
                c._log("error", method=method, url=url, error=type(e).__name__, attempt=attempt + 1)
                if policy.should_retry_error(method, has_key, attempt):
                    policy.sleep(policy.delay(attempt))
                    attempt += 1
                    continue
                if kind == "timeout":
                    raise VinocTimeoutError(f"{method} {url} timed out") from e
                raise VinocConnectionError(f"{method} {url}: {type(e).__name__}") from e
            status = resp.status
            c._log(
                "response",
                method=method,
                url=url,
                status=status,
                request_id=resp.headers.get("X-Request-Id"),
                attempt=attempt + 1,
            )
            if status < 400:
                return resp
            if policy.should_retry_status(status, method, has_key, attempt):
                policy.sleep(policy.delay(attempt, parse_retry_after(resp.headers.get("Retry-After"))))
                attempt += 1
                continue
            raise error_from_response(status, dict(resp.headers.items()), data)


def _classify(e: BaseException) -> Optional[str]:
    if isinstance(e, urllib3.exceptions.MaxRetryError):
        return _classify(e.reason) if isinstance(e.reason, BaseException) else "connection"
    if isinstance(e, urllib3.exceptions.NewConnectionError):  # subclasses ConnectTimeoutError in urllib3 2.x
        return "connection"
    if isinstance(e, (urllib3.exceptions.TimeoutError, socket.timeout, TimeoutError)):
        return "timeout"
    if isinstance(e, (urllib3.exceptions.HTTPError, OSError)):
        return "connection"
    return None


class _VinocApiClient(ApiClient):
    """Generated ``ApiClient`` whose HTTP call goes through the SDK transport."""

    def __init__(self, configuration: Configuration, owner: "VinocClient") -> None:
        super().__init__(configuration)
        self._owner = owner

    def call_api(self, method, url, header_params=None, body=None, post_params=None, _request_timeout=None):
        return self._owner._transport.execute(
            self.rest_client.request, method, url, header_params, body, post_params, _request_timeout
        )


class _ApiGroup:
    """One generated ``*Api`` (a spec tag). Methods with a required ``idempotency_key`` get one automatically."""

    def __init__(self, client: "VinocClient", api: Any, extras: Dict[str, Callable[..., Any]]) -> None:
        self._client = client
        self._api = api
        self._extras = extras
        self._cache: Dict[str, Callable[..., Any]] = {}

    def __getattr__(self, name: str) -> Any:
        if name.startswith("__"):
            raise AttributeError(name)
        if name in self._extras:
            return self._extras[name]
        if name in self._cache:
            return self._cache[name]
        attr = getattr(self._api, name)
        if name.startswith("_") or not callable(attr):
            return attr
        wrapped = self._wrap(attr)
        self._cache[name] = wrapped
        return wrapped

    def _wrap(self, fn: Callable[..., Any]) -> Callable[..., Any]:
        try:
            params = list(inspect.signature(fn).parameters.values())
        except (TypeError, ValueError):
            return fn
        names = [p.name for p in params]
        if "idempotency_key" not in names:
            return fn
        idx = names.index("idempotency_key")
        if params[idx].default is not inspect.Parameter.empty:
            return fn  # optional: the transport still adds one to every POST

        client = self._client

        @functools.wraps(fn)
        def call(*args: Any, **kwargs: Any) -> Any:
            if client._auto_idempotency and len(args) <= idx and kwargs.get("idempotency_key") is None:
                kwargs["idempotency_key"] = new_idempotency_key()
            return fn(*args, **kwargs)

        return call

    def __dir__(self) -> List[str]:
        return sorted(set(dir(self._api)) | set(self._extras))

    def __repr__(self) -> str:
        return f"<VinocClient.{type(self._api).__name__}>"


# Friendly names for tags whose generated module name is awkward or was renamed (Verify became Omni Clave in 1.1).
_TAG_ALIASES: Dict[str, str] = {
    "clave": "omni_clave",
    "verify": "omni_clave",
    "masking": "omni_velo",
    "oauth": "o_auth",
}


def _discover_apis() -> Dict[str, type]:
    """{tag attribute -> generated *Api class}, e.g. ``messages`` -> ``MessagesApi``."""
    pkg = importlib.import_module("vinoc_omni.generated.api")
    found: Dict[str, type] = {}
    for mod in pkgutil.iter_modules(pkg.__path__):
        if not mod.name.endswith("_api"):
            continue
        m = importlib.import_module(f"{pkg.__name__}.{mod.name}")
        for obj in vars(m).values():
            if inspect.isclass(obj) and obj.__module__ == m.__name__ and obj.__name__.endswith("Api"):
                found[mod.name[: -len("_api")]] = obj
    return found


class VinocClient:
    """Vinoc Omni API client.

    ``VinocClient(api_key=("SK...", "secret"))`` or ``VinocClient(bearer_token="...")``; with neither, the environment
    (``VINOC_KEY_SID`` + ``VINOC_KEY_SECRET``) is used. Generated operations are grouped by tag:
    ``client.messages.messages_send(ac=..., send_message_body=...)``.
    """

    def __init__(
        self,
        api_key: Any = None,
        bearer_token: Optional[str] = None,
        *,
        base_url: Optional[str] = None,
        timeout: float = DEFAULT_TIMEOUT,
        connect_timeout: float = DEFAULT_CONNECT_TIMEOUT,
        max_retries: int = 3,
        max_retry_delay: float = 30.0,
        auto_idempotency_key: bool = True,
        user_agent_suffix: Optional[str] = None,
        logger: Union[None, logging.Logger, Callable[[Dict[str, Any]], None]] = None,
        company_id: Optional[str] = None,
        verify_ssl: bool = True,
        proxy: Optional[str] = None,
        sleep: Callable[[float], None] = time.sleep,
        jitter: Optional[Callable[[], float]] = None,
    ) -> None:
        env = os.environ
        if api_key is not None and bearer_token is not None:
            raise VinocConfigError("pass exactly one of api_key or bearer_token")
        if bearer_token is not None:
            if not bearer_token:
                raise VinocConfigError("bearer_token is empty")
            header = f"Bearer {bearer_token}"
        else:
            if api_key is None:
                if env.get("VINOC_KEY_SID") and env.get("VINOC_KEY_SECRET"):
                    api_key = (env["VINOC_KEY_SID"], env["VINOC_KEY_SECRET"])
                else:
                    raise VinocConfigError(
                        "no credentials: pass api_key / bearer_token or set VINOC_KEY_SID and VINOC_KEY_SECRET"
                    )
            sid, secret = _resolve_api_key(api_key)
            header = "Basic " + base64.b64encode(f"{sid}:{secret}".encode("utf-8")).decode("ascii")
        self._auth = _Auth(header)
        self._base_url = (base_url or env.get("VINOC_BASE_URL") or DEFAULT_BASE_URL).rstrip("/")
        self.company_id: Optional[str] = company_id or env.get("VINOC_COMPANY_ID") or None
        self._timeout = float(timeout)
        self._connect_timeout = float(connect_timeout)
        self._auto_idempotency = bool(auto_idempotency_key)
        self._logger = logger
        self._retry = RetryPolicy(max_retries, max_retry_delay, sleep, jitter)
        self.user_agent = USER_AGENT + (f" {user_agent_suffix}" if user_agent_suffix else "")

        cfg = Configuration(host=self._base_url)
        cfg.retries = False  # retries are ours (urllib3's would not know about idempotency)
        cfg.verify_ssl = verify_ssl
        if proxy:
            cfg.proxy = proxy
        self._transport = _Transport(self)
        self._api_client = _VinocApiClient(cfg, self)
        self._api_client.user_agent = self.user_agent
        self._tags = _discover_apis()
        self._groups: Dict[str, _ApiGroup] = {}

    # -- generated operations, per tag ---------------------------------------------------------------------------------
    @property
    def api_client(self) -> ApiClient:
        """The underlying generated ``ApiClient`` (already wired to this transport)."""
        return self._api_client

    @property
    def tags(self) -> List[str]:
        return sorted(self._tags)

    @property
    def base_url(self) -> str:
        return self._base_url

    def api(self, cls_or_name: Union[str, type]) -> Any:
        """A generated API object by class or name (``MessagesApi``), wired to this client."""
        name = cls_or_name if isinstance(cls_or_name, str) else cls_or_name.__name__
        for tag, cls in self._tags.items():
            if cls.__name__ == name or tag == name:
                return self._group(tag)
        raise KeyError(name)

    def _group(self, tag: str) -> _ApiGroup:
        g = self._groups.get(tag)
        if g is None:
            extras: Dict[str, Callable[..., Any]] = {}
            if tag == "numbers":
                extras = {"wait_for_message": self.wait_for_message, "wait_for_code": self.wait_for_code}
            g = _ApiGroup(self, self._tags[tag](self._api_client), extras)
            self._groups[tag] = g
        return g

    def __getattr__(self, name: str) -> Any:
        if name.startswith("_"):
            raise AttributeError(name)
        tags = self.__dict__.get("_tags") or {}
        name = _TAG_ALIASES.get(name, name) if _TAG_ALIASES.get(name, name) in tags else name
        if name in tags:
            return self._group(name)
        raise AttributeError(f"{type(self).__name__!r} has no attribute {name!r} (tags: {', '.join(sorted(tags))})")

    def __dir__(self) -> List[str]:
        return sorted(set(super().__dir__()) | set(self._tags) | set(a for a, t in _TAG_ALIASES.items() if t in self._tags))

    # -- raw ------------------------------------------------------------------------------------------------------------
    def raw_response(
        self,
        method: str,
        path: str,
        *,
        query: Optional[Mapping[str, Any]] = None,
        body: Any = None,
        headers: Optional[Mapping[str, str]] = None,
        timeout: Optional[float] = None,
    ) -> RawResponse:
        """Generic request through the same transport; returns status, headers and decoded JSON."""
        url = self._base_url + (path if path.startswith("/") else "/" + path)
        if query:
            q = {k: (str(v).lower() if isinstance(v, bool) else v) for k, v in query.items() if v is not None}
            if q:
                url += "?" + urlencode(q, doseq=True)
        h: Dict[str, Any] = {"Accept": "application/json", "User-Agent": self.user_agent}
        if body is not None:
            h["Content-Type"] = "application/json"
        h.update(headers or {})
        resp = self._transport.execute(
            self._api_client.rest_client.request,
            method,
            url,
            h,
            body,
            None,
            None if timeout is None else float(timeout),
        )
        raw = resp.read()
        data: Any = None
        if raw:
            try:
                data = json.loads(raw.decode("utf-8"))
            except ValueError:
                data = raw.decode("utf-8", "replace")
        return RawResponse(resp.status, dict(resp.headers.items()), data)

    def raw(
        self,
        method: str,
        path: str,
        *,
        query: Optional[Mapping[str, Any]] = None,
        body: Any = None,
        headers: Optional[Mapping[str, str]] = None,
        timeout: Optional[float] = None,
    ) -> Any:
        """Escape hatch for endpoints newer than the SDK; returns decoded JSON."""
        return self.raw_response(method, path, query=query, body=body, headers=headers, timeout=timeout).data

    # -- helpers --------------------------------------------------------------------------------------------------------
    def wait_for_message(self, ac: str, pn: str, **kwargs: Any) -> Dict[str, Any]:
        return numbers_wait.wait_for_message(self, ac, pn, **kwargs)

    def wait_for_code(self, ac: str, pn: str, **kwargs: Any) -> str:
        return numbers_wait.wait_for_code(self, ac, pn, **kwargs)

    def close(self) -> None:
        self._api_client.rest_client.pool_manager.clear()

    def __enter__(self) -> "VinocClient":
        return self

    def __exit__(self, *exc: Any) -> None:
        self.close()

    def _log(self, event: str, **fields: Any) -> None:
        lg = self._logger
        if lg is None:
            return
        try:
            if isinstance(lg, logging.Logger):
                lg.debug("vinoc_omni %s %s", event, fields)
            else:
                lg({"event": event, **fields})
        except Exception:  # noqa: BLE001 - logging must never break a call
            pass

    def __repr__(self) -> str:
        return (
            f"VinocClient(base_url={self._base_url!r}, auth=***, timeout={self._timeout:g}, "
            f"max_retries={self._retry.max_retries})"
        )

    __str__ = __repr__
