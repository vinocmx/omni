import base64
import logging
import threading

import pytest

import vinoc_omni
from vinoc_omni import (
    ApiError,
    NotFoundError,
    RateLimitError,
    SendMessageBody,
    ServerError,
    VinocClient,
    VinocConfigError,
    VinocConnectionError,
    VinocTimeoutError,
)
from vinoc_omni.generated.configuration import Configuration

from conftest import SECRET, SID, Reply

AC = "AC3F9D1B6E0A4C2"


def send(client, **kw):
    return client.messages.messages_send(
        ac=AC, send_message_body=SendMessageBody(to="+5215522222222", body="hola"), **kw
    )


def hdr(req, name):
    return {k.lower(): v for k, v in req["headers"].items()}.get(name.lower())


def test_version_matches_file():
    from pathlib import Path

    want = (Path(__file__).resolve().parents[2] / "VERSION").read_text().strip()
    assert vinoc_omni.__version__ == want


def test_basic_auth_ua_and_base_url(client, server):
    server.reply(Reply(200, {"data": [{"id": "PN1"}], "next_cursor": None}))
    page = client.numbers.numbers_list(ac=AC, limit=5)
    req = server.requests[0]
    assert req["path"] == f"/api/v1/companies/{AC}/numbers?limit=5"
    assert hdr(req, "authorization") == "Basic " + base64.b64encode(f"{SID}:{SECRET}".encode()).decode()
    assert hdr(req, "user-agent") == f"vinoc-omni-python/{vinoc_omni.__version__}"
    assert page.data == [{"id": "PN1"}] and page.next_cursor is None


def test_user_agent_suffix(make_client, server):
    c = make_client(user_agent_suffix="MyApp/1.2")
    c.raw("GET", "/x")
    assert hdr(server.requests[0], "user-agent") == f"vinoc-omni-python/{vinoc_omni.__version__} MyApp/1.2"


def test_bearer_auth(make_client, server):
    c = make_client(api_key=None, bearer_token="tok_fake_123")
    c.raw("GET", "/x")
    assert hdr(server.requests[0], "authorization") == "Bearer tok_fake_123"


def test_credentials_exactly_one(make_client, monkeypatch):
    monkeypatch.delenv("VINOC_KEY_SID", raising=False)
    monkeypatch.delenv("VINOC_KEY_SECRET", raising=False)
    with pytest.raises(VinocConfigError):
        VinocClient(api_key=(SID, SECRET), bearer_token="x")
    with pytest.raises(VinocConfigError):
        VinocClient()


def test_env_fallback(monkeypatch, server, sleeps):
    monkeypatch.setenv("VINOC_KEY_SID", SID)
    monkeypatch.setenv("VINOC_KEY_SECRET", SECRET)
    monkeypatch.setenv("VINOC_BASE_URL", server.url + "/")
    monkeypatch.setenv("VINOC_COMPANY_ID", AC)
    c = VinocClient(sleep=sleeps)
    assert c.company_id == AC and c.base_url == server.url
    c.raw("GET", "/x")
    assert hdr(server.requests[0], "authorization").startswith("Basic ")
    c.close()


def test_default_base_url_is_the_spec_server():
    assert vinoc_omni.DEFAULT_BASE_URL == Configuration().get_host_settings()[0]["url"]
    assert VinocClient(api_key=(SID, SECRET)).base_url == "https://omni.vinoc.mx/api/v1"


def test_post_round_trip_and_auto_idempotency_key(client, server):
    server.reply(Reply(202))
    send(client)
    req = server.requests[0]
    assert req["method"] == "POST" and req["path"] == f"/api/v1/companies/{AC}/messages"
    key = hdr(req, "idempotency-key")
    assert key and 8 <= len(key) <= 128
    import json

    assert json.loads(req["body"]) == {"body": "hola", "to": "+5215522222222"}


def test_user_supplied_key_wins(client, server):
    server.reply(Reply(202))
    send(client, idempotency_key="my-own-key-0001")
    assert hdr(server.requests[0], "idempotency-key") == "my-own-key-0001"


def test_auto_key_disabled_for_raw_post(make_client, server):
    c = make_client(auto_idempotency_key=False)
    c.raw("POST", "/x", body={})
    assert hdr(server.requests[0], "idempotency-key") is None


def test_raw_post_gets_key_and_user_header_wins(client, server):
    client.raw("POST", "/x", body={"a": 1})
    client.raw("POST", "/x", body={"a": 1}, headers={"idempotency-key": "mine-12345678"})
    assert hdr(server.requests[0], "idempotency-key")
    assert hdr(server.requests[1], "idempotency-key") == "mine-12345678"


def test_key_stable_across_retries(client, server, sleeps):
    server.reply(Reply(503, {"error": {"code": "x", "message": "m"}}), Reply(500, raw="boom"), Reply(202))
    send(client)
    keys = {hdr(r, "idempotency-key") for r in server.requests}
    assert len(server.requests) == 3 and len(keys) == 1


def test_retry_429_retry_after(client, server, sleeps):
    server.reply(Reply(429, {"error": {"code": "rate_limited", "message": "s"}}, {"Retry-After": "2"}), Reply(200, {"ok": 1}))
    assert client.raw("GET", "/x") == {"ok": 1}
    assert sleeps.sleeps == [2.0]


def test_retry_after_capped(make_client, server, sleeps):
    c = make_client(max_retry_delay=5)
    server.reply(Reply(429, raw="", headers={"Retry-After": "120"}), Reply(200, {}))
    c.raw("GET", "/x")
    assert sleeps.sleeps == [5.0]


def test_retry_after_http_date(client, server, sleeps):
    import email.utils
    import time

    date = email.utils.formatdate(time.time() + 10, usegmt=True)
    server.reply(Reply(429, raw="", headers={"Retry-After": date}), Reply(200, {}))
    client.raw("GET", "/x")
    assert 5 <= sleeps.sleeps[0] <= 10


def test_retry_503_then_success_with_backoff(client, server, sleeps):
    server.reply(Reply(503, raw=""), Reply(503, raw=""), Reply(200, {"ok": True}))
    assert client.raw("GET", "/x") == {"ok": True}
    assert sleeps.sleeps == [0.5, 1.0]  # jitter fixed at 1.0 => full cap: 0.5 * 2^attempt


def test_full_jitter_range(make_client, server, sleeps):
    c = make_client(jitter=lambda: 0.5)
    server.reply(Reply(503, raw=""), Reply(200, {}))
    c.raw("GET", "/x")
    assert sleeps.sleeps == [0.25]


def test_keyless_post_not_retried_on_500(make_client, server, sleeps):
    c = make_client(auto_idempotency_key=False)
    server.reply(Reply(500, {"error": {"code": "internal", "message": "oops"}}), Reply(200, {}))
    with pytest.raises(ServerError):
        c.raw("POST", "/x", body={})
    assert len(server.requests) == 1 and sleeps.sleeps == []


def test_keyless_post_retried_on_429(make_client, server, sleeps):
    c = make_client(auto_idempotency_key=False)
    server.reply(Reply(429, raw=""), Reply(200, {}))
    c.raw("POST", "/x", body={})
    assert len(server.requests) == 2


def test_retries_exhausted_raises_typed_error(client, server, sleeps):
    server.reply(*[Reply(503, {"error": {"code": "upstream_unavailable", "message": "later"}}, {"X-Request-Id": "req-1"})] * 4)
    with pytest.raises(ServerError) as ei:
        client.raw("GET", "/x")
    assert len(server.requests) == 4 and len(sleeps.sleeps) == 3
    assert ei.value.status == 503 and ei.value.code == "upstream_unavailable" and ei.value.request_id == "req-1"


def test_max_retries_zero(make_client, server):
    c = make_client(max_retries=0)
    server.reply(Reply(429, raw=""), Reply(200, {}))
    with pytest.raises(RateLimitError):
        c.raw("GET", "/x")
    assert len(server.requests) == 1


def test_generated_call_gets_typed_error_and_retries(client, server):
    server.reply(Reply(404, {"error": {"code": "not_found", "message": "no"}}))
    with pytest.raises(NotFoundError):
        client.numbers.numbers_list(ac=AC)
    assert len(server.requests) == 1


def test_timeout(make_client, server):
    c = make_client(timeout=0.2, max_retries=0)
    server.reply(Reply(200, {}, delay=1.0))
    with pytest.raises(VinocTimeoutError):
        c.raw("GET", "/x")


def test_timeout_is_retried_for_get(make_client, server, sleeps):
    c = make_client(timeout=0.2, max_retries=1)
    server.reply(Reply(200, {}, delay=1.0), Reply(200, {"ok": 1}))
    assert c.raw("GET", "/x") == {"ok": 1}
    assert len(sleeps.sleeps) == 1


def test_connection_error(make_client, sleeps):
    c = make_client(base_url="http://127.0.0.1:1/api/v1", max_retries=2)
    with pytest.raises(VinocConnectionError):
        c.raw("GET", "/x")
    assert len(sleeps.sleeps) == 2


def test_tags_cover_generated_apis(client):
    assert {"messages", "numbers", "lookups", "webhooks"} <= set(client.tags)
    assert client.api("MessagesApi") is client.messages
    with pytest.raises(AttributeError):
        client.nope


def test_secret_never_in_repr_or_logs(make_client, server, caplog):
    events = []
    c = make_client(logger=events.append)
    server.reply(Reply(200, {}))
    c.raw("GET", "/x")
    blob = repr(c) + str(c) + repr(c.messages) + str(events)
    base = base64.b64encode(f"{SID}:{SECRET}".encode()).decode()
    for needle in (SECRET, base, "Basic "):
        assert needle not in blob
    assert "***" in repr(c)
    assert any(e["event"] == "request" and e["headers"]["Authorization"] == "***" for e in events)

    c2 = make_client(logger=logging.getLogger("vinoc_omni"))
    server.reply(Reply(200, {}))
    with caplog.at_level(logging.DEBUG, logger="vinoc_omni"):
        c2.raw("GET", "/x")
    assert caplog.records and SECRET not in caplog.text and base not in caplog.text


def test_raw_returns_json_and_query(client, server):
    server.reply(Reply(200, {"a": [1]}))
    assert client.raw("GET", "companies/x", query={"since": None, "n": 3, "f": True}) == {"a": [1]}
    assert server.requests[0]["path"] == "/api/v1/companies/x?n=3&f=true"


def test_raw_response_exposes_replay_header(client, server):
    server.reply(Reply(200, {}, {"Idempotent-Replayed": "true"}))
    assert client.raw_response("POST", "/x", body={}).idempotent_replayed is True


def test_thread_safety_smoke(client, server):
    errs = []

    def go():
        try:
            client.raw("GET", "/x")
        except Exception as e:  # noqa: BLE001
            errs.append(e)

    ts = [threading.Thread(target=go) for _ in range(8)]
    [t.start() for t in ts]
    [t.join() for t in ts]
    assert not errs and len(server.requests) == 8


def test_api_error_is_vinoc_error():
    assert issubclass(ServerError, ApiError)


def test_clave_check_round_trip_and_tag_aliases(client, server):
    import json

    from vinoc_omni import VerificationCheckBody

    server.reply(
        Reply(200, {"id": "VR1", "status": "approved", "valid": True, "verification_status": "approved", "attempts_left": 4})
    )
    assert client.verify is not None and type(client.verify) is type(client.clave)
    for tag in ("calls", "flows", "masking", "short_links", "oauth"):
        assert getattr(client, tag) is not None
    res = client.clave.verification_check(ac=AC, id="VR1", verification_check_body=VerificationCheckBody(code="123456"))
    assert res.valid is True and res.attempts_left == 4
    req = server.requests[0]
    assert req["method"] == "POST" and req["path"] == f"/api/v1/companies/{AC}/verifications/VR1:check"
    assert json.loads(req["body"]) == {"code": "123456"}
    assert 8 <= len(hdr(req, "idempotency-key")) <= 128
