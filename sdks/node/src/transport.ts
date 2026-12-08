import { errorFromResponse, VinocConnectionError, VinocTimeoutError } from './errors.js';
import { newIdempotencyKey } from './idempotency.js';
import { mayRetry, parseRetryAfterMs, retryDelayMs, type SleepFn } from './retry.js';

/** What the optional `logger` receives. Never contains credentials or bodies. */
export interface LogEvent {
  type: 'request' | 'response' | 'retry' | 'error';
  method: string;
  url: string;
  /** 0-based attempt number. */
  attempt: number;
  /** Request headers with credentials replaced by `***`. */
  headers?: Record<string, string>;
  status?: number;
  requestId?: string;
  durationMs?: number;
  /** For `retry`: the delay before the next attempt. */
  delayMs?: number;
  /** For `retry`/`error`: a short reason (status code or error class). */
  reason?: string;
}
export type Logger = (event: LogEvent) => void;

export interface TransportConfig {
  authorization: string; // kept in this closure only
  userAgent: string;
  timeoutMs: number;
  maxRetries: number;
  maxRetryDelayMs: number;
  autoIdempotencyKey: boolean;
  fetch: typeof fetch;
  sleep: SleepFn;
  random: () => number;
  now: () => number;
  logger?: Logger;
}

export interface CallOptions {
  /** Whole-request timeout for this call (ms). */
  timeoutMs?: number;
}

const REDACTED_HEADERS = new Set(['authorization', 'proxy-authorization', 'cookie', 'x-api-key']);

export function redactHeaders(h: Headers): Record<string, string> {
  const out: Record<string, string> = {};
  h.forEach((v, k) => {
    out[k] = REDACTED_HEADERS.has(k.toLowerCase()) ? '***' : v;
  });
  return out;
}

interface Buffered {
  status: number;
  statusText: string;
  headers: Headers;
  body: Uint8Array;
}

const NULL_BODY = new Set([101, 204, 205, 304]);

/** The one place retry, idempotency, auth, user-agent and error mapping live. Passed to the generated Configuration as `fetchApi`. */
export function createTransport(cfg: TransportConfig) {
  async function attemptOnce(url: string, init: RequestInit, timeoutMs: number): Promise<Buffered> {
    const ctl = new AbortController();
    let timedOut = false;
    const timer = setTimeout(() => {
      timedOut = true;
      ctl.abort();
    }, timeoutMs);
    const outer = init.signal ?? undefined;
    const onOuter = () => ctl.abort(outer?.reason);
    if (outer) {
      if (outer.aborted) ctl.abort(outer.reason);
      else outer.addEventListener('abort', onOuter, { once: true });
    }
    try {
      const res = await cfg.fetch(url, { ...init, signal: ctl.signal });
      const body = new Uint8Array(await res.arrayBuffer());
      return { status: res.status, statusText: res.statusText, headers: res.headers, body };
    } catch (e) {
      if (outer?.aborted) throw e; // the caller cancelled: not ours to retry or wrap
      if (timedOut) throw new VinocTimeoutError(`request timed out after ${timeoutMs} ms`, { cause: e });
      const msg = e instanceof Error ? e.message : String(e);
      throw new VinocConnectionError(`connection error: ${msg}`, { cause: e });
    } finally {
      clearTimeout(timer);
      outer?.removeEventListener('abort', onOuter);
    }
  }

  return async function send(url: string, init: RequestInit = {}, call: CallOptions = {}): Promise<Response> {
    const method = (init.method ?? 'GET').toUpperCase();
    const headers = new Headers(init.headers);
    headers.set('Authorization', cfg.authorization);
    headers.set('User-Agent', cfg.userAgent);
    if (!headers.has('Accept')) headers.set('Accept', 'application/json');
    if (method === 'POST' && cfg.autoIdempotencyKey && !headers.has('Idempotency-Key')) {
      headers.set('Idempotency-Key', newIdempotencyKey()); // one key for every attempt of this call
    }
    const hasKey = headers.has('Idempotency-Key');
    const timeoutMs = call.timeoutMs ?? cfg.timeoutMs;
    const sentInit: RequestInit = { ...init, method, headers };

    for (let attempt = 0; ; attempt++) {
      const started = cfg.now();
      cfg.logger?.({ type: 'request', method, url, attempt, headers: redactHeaders(headers) });
      let res: Buffered;
      try {
        res = await attemptOnce(url, sentInit, timeoutMs);
      } catch (e) {
        const reason = e instanceof Error ? e.constructor.name : 'Error';
        if ((e instanceof VinocTimeoutError || e instanceof VinocConnectionError) && mayRetry(method, hasKey, undefined) && attempt < cfg.maxRetries) {
          const delayMs = retryDelayMs({ attempt, maxRetryDelayMs: cfg.maxRetryDelayMs, random: cfg.random });
          cfg.logger?.({ type: 'retry', method, url, attempt, delayMs, reason });
          await cfg.sleep(delayMs, init.signal ?? undefined);
          continue;
        }
        cfg.logger?.({ type: 'error', method, url, attempt, reason, durationMs: cfg.now() - started });
        throw e;
      }
      const requestId = res.headers.get('x-request-id') ?? undefined;
      cfg.logger?.({ type: 'response', method, url, attempt, status: res.status, requestId, durationMs: cfg.now() - started });
      if (res.status >= 200 && res.status < 300) {
        return new Response(NULL_BODY.has(res.status) ? null : res.body, {
          status: res.status,
          statusText: res.statusText,
          headers: res.headers,
        });
      }
      if (mayRetry(method, hasKey, res.status) && attempt < cfg.maxRetries) {
        const delayMs = retryDelayMs({
          attempt,
          retryAfterMs: parseRetryAfterMs(res.headers.get('retry-after'), cfg.now()),
          maxRetryDelayMs: cfg.maxRetryDelayMs,
          random: cfg.random,
        });
        cfg.logger?.({ type: 'retry', method, url, attempt, status: res.status, delayMs, reason: String(res.status) });
        await cfg.sleep(delayMs, init.signal ?? undefined);
        continue;
      }
      throw errorFromResponse(res.status, res.headers, new TextDecoder().decode(res.body));
    }
  };
}

export type Transport = ReturnType<typeof createTransport>;
