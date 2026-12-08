"""Verify Vinoc webhooks with only the standard library (the same code works in Flask/Django: pass the RAW body)."""

import os
from http.server import BaseHTTPRequestHandler, HTTPServer

from vinoc_omni import Webhook, WebhookSignatureError

SECRET = os.environ.get("VINOC_WEBHOOK_SECRET", "whsec_change_me")


class Handler(BaseHTTPRequestHandler):
    def do_POST(self):
        raw = self.rfile.read(int(self.headers.get("Content-Length", 0)))
        try:
            event = Webhook.construct_event(SECRET, raw, self.headers.get("X-Vinoc-Signature", ""))
        except WebhookSignatureError as e:
            self.send_response(400)
            self.end_headers()
            self.wfile.write(e.reason.encode())
            return
        print("event:", event)
        self.send_response(200)
        self.end_headers()


if __name__ == "__main__":
    HTTPServer(("127.0.0.1", 8080), Handler).serve_forever()
