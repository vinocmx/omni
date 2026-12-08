"""In-process mock HTTP server (http.server in a thread) + helpers. No real network, fake credentials only."""

import json
import threading
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

import pytest

from vinoc_omni import VinocClient

CONFORMANCE = Path(__file__).resolve().parents[2] / "conformance"
SID, SECRET = "SKTESTFAKE0001", "fake-secret-value-do-not-use"


class Reply:
    def __init__(self, status=200, body=None, headers=None, raw=None, delay=0.0):
        self.status, self.headers, self.delay = status, dict(headers or {}), delay
        if raw is not None:
            self.payload = raw.encode() if isinstance(raw, str) else raw
        elif body is None:
            self.payload = b""
        else:
            self.payload = json.dumps(body).encode()
            self.headers.setdefault("Content-Type", "application/json")


class MockServer:
    def __init__(self):
        self.queue, self.requests, self.lock = [], [], threading.Lock()
        outer = self

        class H(BaseHTTPRequestHandler):
            protocol_version = "HTTP/1.1"

            def log_message(self, *a):
                pass

            def _handle(self):
                n = int(self.headers.get("Content-Length") or 0)
                body = self.rfile.read(n) if n else b""
                with outer.lock:
                    outer.requests.append(
                        {"method": self.command, "path": self.path, "headers": dict(self.headers.items()), "body": body}
                    )
                    r = outer.queue.pop(0) if outer.queue else Reply(200, {})
                if r.delay:
                    time.sleep(r.delay)
                try:
                    self.send_response(r.status)
                    for k, v in r.headers.items():
                        self.send_header(k, v)
                    self.send_header("Content-Length", str(len(r.payload)))
                    self.end_headers()
                    self.wfile.write(r.payload)
                except OSError:
                    pass

            do_GET = do_POST = do_PUT = do_DELETE = do_PATCH = _handle

        self.httpd = ThreadingHTTPServer(("127.0.0.1", 0), H)
        self.httpd.daemon_threads = True
        self.url = f"http://127.0.0.1:{self.httpd.server_address[1]}/api/v1"
        threading.Thread(target=self.httpd.serve_forever, daemon=True).start()

    def reply(self, *replies):
        with self.lock:
            self.queue.extend(replies)

    def close(self):
        self.httpd.shutdown()
        self.httpd.server_close()


@pytest.fixture()
def server():
    s = MockServer()
    yield s
    s.close()


class Recorder:
    def __init__(self):
        self.sleeps = []

    def __call__(self, secs):
        self.sleeps.append(secs)


@pytest.fixture()
def sleeps():
    return Recorder()


@pytest.fixture()
def make_client(server, sleeps):
    clients = []

    def make(**kw):
        kw.setdefault("api_key", (SID, SECRET))
        kw.setdefault("base_url", server.url)
        kw.setdefault("sleep", sleeps)
        kw.setdefault("jitter", lambda: 1.0)  # deterministic: delay == the cap
        c = VinocClient(**kw)
        clients.append(c)
        return c

    yield make
    for c in clients:
        c.close()


@pytest.fixture()
def client(make_client):
    return make_client()


def conformance(name):
    return json.loads((CONFORMANCE / name).read_text(encoding="utf-8"))
