import { VinocTimeoutError } from './errors.js';
import type { VinocClient } from './client.js';

/** An inbound SMS as returned by `messages:wait` (decoded JSON, snake_case as on the wire). */
export interface InboundMessage {
  id?: string;
  body?: string;
  from?: string;
  to?: string;
  otp_candidates?: string[];
  [key: string]: unknown;
}

export interface WaitForMessageOptions {
  /** Only messages after this MO id or RFC 3339 instant. */
  since?: string;
  /** Overall deadline in ms (default 120000). On expiry a `VinocTimeoutError` is thrown. */
  timeout?: number;
  /** Length of one long-poll request in seconds, 1..30 (default 25). */
  pollTimeout?: number;
  /** Accept only matching messages: predicate or RegExp tested against `body`. */
  match?: RegExp | ((message: InboundMessage) => boolean);
  signal?: AbortSignal;
}

export interface WaitForCodeOptions extends Omit<WaitForMessageOptions, 'match'> {
  /** Default `\d{4,8}`. */
  pattern?: RegExp;
}

interface WaitReply {
  timed_out?: boolean;
  data?: InboundMessage | null;
}

type Raw = Pick<VinocClient, 'raw'>;

/** Long-poll `GET /companies/{ac}/numbers/{pn}/messages:wait` until a (matching) message arrives. */
export async function waitForMessage(
  client: Raw,
  ac: string,
  pn: string,
  options: WaitForMessageOptions = {},
  now: () => number = Date.now,
): Promise<InboundMessage> {
  const overall = options.timeout ?? 120_000;
  const pollTimeout = Math.min(30, Math.max(1, options.pollTimeout ?? 25));
  const deadline = now() + overall;
  let since = options.since;
  const accepts = (m: InboundMessage): boolean => {
    const mt = options.match;
    if (!mt) return true;
    if (typeof mt === 'function') return mt(m);
    mt.lastIndex = 0;
    return mt.test(String(m.body ?? ''));
  };
  const path = `/companies/${encodeURIComponent(ac)}/numbers/${encodeURIComponent(pn)}/messages:wait`;
  for (;;) {
    const remainingMs = deadline - now();
    if (remainingMs <= 0) throw new VinocTimeoutError(`no matching message within ${overall} ms`);
    const ask = Math.max(1, Math.min(pollTimeout, Math.ceil(remainingMs / 1000)));
    const reply = await client.raw<WaitReply>('GET', path, {
      query: { since, timeout: ask },
      signal: options.signal,
      timeout: (ask + 10) * 1000,
    });
    if (reply && !reply.timed_out && reply.data) {
      if (accepts(reply.data)) return reply.data;
      if (reply.data.id) since = reply.data.id; // continue after it: nothing skipped, nothing seen twice
    }
  }
}

/** Convenience over {@link waitForMessage}: the first `otp_candidates` entry, else the first regex match in `body`. */
export async function waitForCode(
  client: Raw,
  ac: string,
  pn: string,
  options: WaitForCodeOptions = {},
  now: () => number = Date.now,
): Promise<string> {
  const { pattern = /\d{4,8}/, ...rest } = options;
  const fromMessage = (m: InboundMessage): string | undefined => {
    const c = m.otp_candidates?.[0];
    if (c) return c;
    pattern.lastIndex = 0;
    return pattern.exec(String(m.body ?? ''))?.[0];
  };
  const msg = await waitForMessage(client, ac, pn, { ...rest, match: (m) => fromMessage(m) !== undefined }, now);
  return fromMessage(msg) as string;
}
