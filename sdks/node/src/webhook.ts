import { createHmac, timingSafeEqual } from 'node:crypto';
import { WebhookSignatureError } from './errors.js';

export const SIGNATURE_HEADER = 'X-Vinoc-Signature';

export interface VerifyOptions {
  /** Max |now - t| in seconds (default 300). */
  tolerance?: number;
  /** Verifier clock, unix seconds (default: the system clock). */
  now?: number;
}

type RawBody = string | Uint8Array;

function bytes(body: RawBody): Buffer {
  return typeof body === 'string' ? Buffer.from(body, 'utf8') : Buffer.from(body.buffer, body.byteOffset, body.byteLength);
}

function mac(secret: string | Uint8Array, body: RawBody, t: number): Buffer {
  return createHmac('sha256', secret).update(`${t}.`).update(bytes(body)).digest();
}

/** Webhook signature helpers (`X-Vinoc-Signature: t=<unix>,v1=<hex>[,v1=<hex>...]`). Always pass the RAW body. */
export const Webhook = {
  /** Header value for `body` (for tests and local simulators). */
  sign(secret: string | Uint8Array, body: RawBody, t: number = Math.floor(Date.now() / 1000)): string {
    return `t=${t},v1=${mac(secret, body, t).toString('hex')}`;
  },

  /** Throws {@link WebhookSignatureError} (`reason`: malformed | expired | mismatch) unless some `v1` matches in time. */
  verify(secret: string | Uint8Array, rawBody: RawBody, header: string, options: VerifyOptions = {}): void {
    const tolerance = options.tolerance ?? 300;
    const now = options.now ?? Math.floor(Date.now() / 1000);
    let t: number | undefined;
    const sigs: Buffer[] = [];
    for (const part of String(header ?? '').split(',')) {
      const trimmed = part.trim();
      const eq = trimmed.indexOf('=');
      if (eq < 0) throw new WebhookSignatureError('malformed', 'malformed signature header');
      const k = trimmed.slice(0, eq);
      const v = trimmed.slice(eq + 1);
      if (k === 't') {
        if (!/^-?\d+$/.test(v)) throw new WebhookSignatureError('malformed', 'malformed signature header');
        t = Number(v);
      } else if (k === 'v1') {
        if (v.length === 0 || v.length % 2 !== 0 || !/^[0-9a-fA-F]+$/.test(v)) {
          throw new WebhookSignatureError('malformed', 'malformed signature header');
        }
        sigs.push(Buffer.from(v, 'hex'));
      }
    }
    if (t === undefined || sigs.length === 0) throw new WebhookSignatureError('malformed', 'malformed signature header');
    if (Math.abs(now - t) > tolerance) throw new WebhookSignatureError('expired', 'signature timestamp outside tolerance');
    const expected = mac(secret, rawBody, t);
    let ok = false;
    for (const s of sigs) {
      // no short-circuit: compare every candidate in constant time
      ok = (s.length === expected.length && timingSafeEqual(s, expected)) || ok;
    }
    if (!ok) throw new WebhookSignatureError('mismatch', 'signature mismatch');
  },

  isValid(secret: string | Uint8Array, rawBody: RawBody, header: string, options: VerifyOptions = {}): boolean {
    try {
      Webhook.verify(secret, rawBody, header, options);
      return true;
    } catch (e) {
      if (e instanceof WebhookSignatureError) return false;
      throw e;
    }
  },

  /** Verify, then parse the JSON body. */
  constructEvent<T = Record<string, unknown>>(
    secret: string | Uint8Array,
    rawBody: RawBody,
    header: string,
    options: VerifyOptions = {},
  ): T {
    Webhook.verify(secret, rawBody, header, options);
    const text = typeof rawBody === 'string' ? rawBody : Buffer.from(rawBody).toString('utf8');
    return JSON.parse(text) as T;
  },
};
