import json

import pytest

from vinoc_omni import Webhook, WebhookSignatureError

from conftest import conformance

V = conformance("webhook-vectors.json")["vectors"]


@pytest.mark.parametrize("v", V, ids=lambda v: v["name"])
def test_vectors(v):
    kw = {"tolerance": v["tolerance"], "now": v["now"]}
    assert Webhook.is_valid(v["secret"], v["body"], v["header"], **kw) is v["valid"]
    assert Webhook.is_valid(v["secret"], v["body"].encode("utf-8"), v["header"], **kw) is v["valid"]
    if v["valid"]:
        Webhook.verify(v["secret"], v["body"], v["header"], **kw)
    else:
        with pytest.raises(WebhookSignatureError) as ei:
            Webhook.verify(v["secret"], v["body"], v["header"], **kw)
        assert ei.value.reason == v["reason"]


def test_sign_matches_vector():
    v = V[0]
    assert Webhook.sign(v["secret"], v["body"], 1731312000) == v["header"]


def test_construct_event():
    body = '{"status":"delivered"}'
    h = Webhook.sign("k", body, 1000)
    assert Webhook.construct_event("k", body, h, now=1100) == {"status": "delivered"}
    with pytest.raises(WebhookSignatureError):
        Webhook.construct_event("k", body + " ", h, now=1100)


def test_default_clock_and_tolerance():
    import time

    h = Webhook.sign("k", b"x", int(time.time()))
    assert Webhook.is_valid("k", b"x", h)
    assert not Webhook.is_valid("k", b"x", Webhook.sign("k", b"x", int(time.time()) - 1000))
    assert Webhook.is_valid("k", b"x", Webhook.sign("k", b"x", int(time.time()) - 1000), tolerance=2000)
