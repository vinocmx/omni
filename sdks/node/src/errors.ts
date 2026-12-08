/** Every failure raised by the SDK extends this. */
export class VinocError extends Error {
  constructor(message: string, options?: { cause?: unknown }) {
    super(message, options);
    this.name = new.target.name;
    Object.setPrototypeOf(this, new.target.prototype);
  }
}

export interface ApiErrorInit {
  status: number;
  code: string;
  message: string;
  details?: unknown;
  requestId?: string;
  retryAfter?: number;
  headers?: Record<string, string>;
}

/** The API answered with a non-2xx status. */
export class ApiError extends VinocError {
  readonly status: number;
  readonly code: string;
  readonly details: unknown;
  readonly requestId: string | undefined;
  /** Seconds, from the `Retry-After` header. */
  readonly retryAfter: number | undefined;
  /** Response headers (lower-case names). Never contains request headers. */
  readonly headers: Record<string, string>;

  constructor(init: ApiErrorInit) {
    super(init.message);
    this.status = init.status;
    this.code = init.code;
    this.details = init.details;
    this.requestId = init.requestId;
    this.retryAfter = init.retryAfter;
    this.headers = init.headers ?? {};
  }

  override toString(): string {
    const rid = this.requestId ? ` (request_id=${this.requestId})` : '';
    return `${this.name}: [${this.status} ${this.code}] ${this.message}${rid}`;
  }
}

export class IdempotencyError extends ApiError {}
export class InsufficientBalanceError extends ApiError {
  /** `details.top_up`: suggested top-up (`{currency, suggested_minor}`). */
  get topUp(): unknown {
    return (this.details as { top_up?: unknown } | undefined)?.top_up;
  }
}
export class ValidationError extends ApiError {
  /** `details.fields`: field name -> reason. */
  get fields(): Record<string, string> {
    return ((this.details as { fields?: Record<string, string> } | undefined)?.fields) ?? {};
  }
}
export class BadRequestError extends ApiError {}
export class AuthenticationError extends ApiError {}
export class PermissionError extends ApiError {}
export class NotFoundError extends ApiError {}
export class ConflictError extends ApiError {}
export class RateLimitError extends ApiError {}
export class ServerError extends ApiError {}

/** The request never produced an HTTP answer (DNS, refused, reset...). */
export class VinocConnectionError extends VinocError {}
/** The request exceeded `timeout` (or a long-poll deadline passed). */
export class VinocTimeoutError extends VinocError {}

export type WebhookFailureReason = 'malformed' | 'expired' | 'mismatch';

/** Webhook signature verification failed. */
export class WebhookSignatureError extends VinocError {
  readonly reason: WebhookFailureReason;
  constructor(reason: WebhookFailureReason, message?: string) {
    super(message ?? `webhook signature ${reason}`);
    this.reason = reason;
  }
}

const IDEMPOTENCY_CODES = new Set([
  'idempotency_key_required',
  'invalid_idempotency_key',
  'idempotency_key_reuse',
  'idempotency_in_progress',
]);

/** Map an HTTP answer to the typed error: by `error.code` first, then by status. */
export function errorFromResponse(status: number, headers: Headers, text: string): ApiError {
  let code = `http_${status}`;
  let message = text.length > 200 ? text.slice(0, 200) : text;
  let details: unknown;
  let enveloped = false;
  try {
    const parsed = JSON.parse(text) as { error?: { code?: unknown; message?: unknown; details?: unknown } };
    const e = parsed?.error;
    if (e && typeof e === 'object' && typeof e.code === 'string') {
      enveloped = true;
      code = e.code;
      message = typeof e.message === 'string' ? e.message : '';
      details = e.details;
    }
  } catch {
    /* not JSON: keep the truncated body */
  }
  if (!enveloped && message === '') message = `HTTP ${status}`;
  const ra = headers.get('retry-after');
  const raNum = ra !== null && /^\s*\d+(\.\d+)?\s*$/.test(ra) ? Number(ra) : undefined;
  const flat: Record<string, string> = {};
  headers.forEach((v, k) => {
    flat[k.toLowerCase()] = v;
  });
  const init: ApiErrorInit = {
    status,
    code,
    message,
    details,
    requestId: headers.get('x-request-id') ?? undefined,
    retryAfter: raNum,
    headers: flat,
  };
  if (IDEMPOTENCY_CODES.has(code)) return new IdempotencyError(init);
  if (code === 'insufficient_balance') return new InsufficientBalanceError(init);
  if (status === 422 && code === 'validation_error') return new ValidationError(init);
  if (status === 400) return new BadRequestError(init);
  if (status === 401) return new AuthenticationError(init);
  if (status === 403) return new PermissionError(init);
  if (status === 404) return new NotFoundError(init);
  if (status === 409) return new ConflictError(init);
  if (status === 429) return new RateLimitError(init);
  if (status >= 500) return new ServerError(init);
  return new ApiError(init);
}
