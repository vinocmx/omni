export const RETRY_STATUSES: ReadonlySet<number> = new Set([429, 500, 502, 503, 504]);
const SAFE_METHODS = new Set(['GET', 'HEAD', 'PUT', 'DELETE', 'OPTIONS']);

/** Whether an attempt that failed with `status` (or a network error when `status` is undefined) may be repeated. */
export function mayRetry(method: string, hasIdempotencyKey: boolean, status: number | undefined): boolean {
  if (status === 429) return true; // never processed
  if (status !== undefined && !RETRY_STATUSES.has(status)) return false;
  return SAFE_METHODS.has(method.toUpperCase()) || hasIdempotencyKey;
}

/** `Retry-After` (delta-seconds or HTTP-date) in milliseconds, or undefined. */
export function parseRetryAfterMs(value: string | null | undefined, nowMs: number): number | undefined {
  if (value == null) return undefined;
  const v = value.trim();
  if (v === '') return undefined;
  if (/^\d+(\.\d+)?$/.test(v)) return Math.round(Number(v) * 1000);
  const when = Date.parse(v);
  if (Number.isNaN(when)) return undefined;
  return Math.max(0, when - nowMs);
}

export interface DelayInput {
  attempt: number; // 0 for the first retry
  retryAfterMs?: number;
  maxRetryDelayMs: number;
  random: () => number;
}

/** `Retry-After` capped at the max, else full jitter: random(0, min(max, 0.5 s * 2^attempt)). */
export function retryDelayMs(i: DelayInput): number {
  if (i.retryAfterMs !== undefined) return Math.min(i.retryAfterMs, i.maxRetryDelayMs);
  return Math.floor(i.random() * Math.min(i.maxRetryDelayMs, 500 * 2 ** i.attempt));
}

export type SleepFn = (ms: number, signal?: AbortSignal) => Promise<void>;

export const defaultSleep: SleepFn = (ms, signal) =>
  new Promise<void>((resolve, reject) => {
    if (signal?.aborted) return reject(signal.reason);
    const t = setTimeout(() => {
      signal?.removeEventListener('abort', onAbort);
      resolve();
    }, ms);
    const onAbort = () => {
      clearTimeout(t);
      reject(signal?.reason);
    };
    signal?.addEventListener('abort', onAbort, { once: true });
  });
