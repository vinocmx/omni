import {
  AnalyticsApi,
  AuthorizedIPsApi,
  BaseAPI,
  BillingApi,
  CallsApi,
  CampaignsApi,
  CompaniesApi,
  Configuration,
  ContactsApi,
  ConversationsApi,
  FlowsApi,
  LookupsApi,
  MessagesApi,
  MetaApi,
  NumbersApi,
  OAuthApi,
  OmniClaveApi,
  OmniVeloApi,
  OptOutsApi,
  PricingApi,
  RCSApi,
  ReportsApi,
  SIPApi,
  SMPPApi,
  SenderPoolsApi,
  ShortLinksApi,
  TelegramApi,
  TestModeApi,
  WebhooksApi,
  WhatsAppApi,
  querystring,
  type HTTPQuery,
} from './generated/index.js';
import { VinocError } from './errors.js';
import { defaultSleep, type SleepFn } from './retry.js';
import { createTransport, type Logger } from './transport.js';
import { waitForCode, waitForMessage, type WaitForCodeOptions, type WaitForMessageOptions, type InboundMessage } from './numbers-wait.js';
import { DEFAULT_BASE_URL, USER_AGENT, SDK_VERSION } from './version.js';

export interface ApiKeyCredentials {
  /** `SK...` */
  sid: string;
  secret: string;
}

export interface VinocClientOptions {
  /** HTTP Basic credentials. Exactly one of `apiKey` / `bearerToken`; falls back to `VINOC_KEY_SID` + `VINOC_KEY_SECRET`. */
  apiKey?: ApiKeyCredentials;
  bearerToken?: string;
  /** Default `https://omni.vinoc.mx/api/v1` (or `VINOC_BASE_URL`). */
  baseUrl?: string;
  /** Whole-request timeout in ms (default 30000). */
  timeout?: number;
  /** Retries after the first attempt (default 3; 0 disables). */
  maxRetries?: number;
  /** Cap on any retry delay in ms (default 30000). */
  maxRetryDelay?: number;
  /** Add an `Idempotency-Key` to every POST that has none (default true). */
  autoIdempotencyKey?: boolean;
  /** Appended to the User-Agent: `vinoc-omni-node/<version> <suffix>`. */
  userAgentSuffix?: string;
  /** Optional debug hook. Credentials and bodies are never included. */
  logger?: Logger;
  /** Company id exposed as `client.companyId` (default `VINOC_COMPANY_ID`). */
  companyId?: string;
  /** Custom fetch (default: the global one). */
  fetch?: typeof fetch;
  /** Test hooks: sleep, jitter source in [0,1) and clock in ms. */
  sleep?: SleepFn;
  random?: () => number;
  now?: () => number;
}

export interface RawRequestOptions {
  query?: Record<string, unknown>;
  body?: unknown;
  headers?: Record<string, string>;
  signal?: AbortSignal;
  /** Whole-request timeout for this call in ms. */
  timeout?: number;
}

type ApiCtor<T extends BaseAPI> = new (configuration: Configuration) => T;

function env(name: string): string | undefined {
  const v = typeof process !== 'undefined' ? process.env?.[name] : undefined;
  return v === undefined || v === '' ? undefined : v;
}

const INSPECT = Symbol.for('nodejs.util.inspect.custom');

/** Entry point. Every generated `*Api` is reachable through `client.api(XxxApi)`; the common tags also have getters. */
export class VinocClient {
  readonly baseUrl: string;
  readonly companyId: string | undefined;
  readonly userAgent: string;

  readonly #config: Configuration;
  readonly #cache = new Map<unknown, BaseAPI>();
  readonly #send: ReturnType<typeof createTransport>;
  readonly #now: () => number;
  readonly #sleep: SleepFn;

  constructor(options: VinocClientOptions = {}) {
    let authorization: string;
    const envSid = env('VINOC_KEY_SID');
    const envSecret = env('VINOC_KEY_SECRET');
    if (options.apiKey && options.bearerToken) {
      throw new VinocError('pass either apiKey or bearerToken, not both');
    } else if (options.apiKey) {
      authorization = 'Basic ' + Buffer.from(`${options.apiKey.sid}:${options.apiKey.secret}`, 'utf8').toString('base64');
    } else if (options.bearerToken) {
      authorization = `Bearer ${options.bearerToken}`;
    } else if (envSid && envSecret) {
      authorization = 'Basic ' + Buffer.from(`${envSid}:${envSecret}`, 'utf8').toString('base64');
    } else {
      throw new VinocError('missing credentials: pass apiKey {sid, secret} or bearerToken, or set VINOC_KEY_SID and VINOC_KEY_SECRET');
    }
    this.baseUrl = (options.baseUrl ?? env('VINOC_BASE_URL') ?? DEFAULT_BASE_URL).replace(/\/+$/, '');
    this.companyId = options.companyId ?? env('VINOC_COMPANY_ID');
    this.userAgent = options.userAgentSuffix ? `${USER_AGENT} ${options.userAgentSuffix}` : USER_AGENT;
    this.#now = options.now ?? Date.now;
    this.#sleep = options.sleep ?? defaultSleep;
    this.#send = createTransport({
      authorization,
      userAgent: this.userAgent,
      timeoutMs: options.timeout ?? 30_000,
      maxRetries: options.maxRetries ?? 3,
      maxRetryDelayMs: options.maxRetryDelay ?? 30_000,
      autoIdempotencyKey: options.autoIdempotencyKey ?? true,
      fetch: options.fetch ?? ((input, init) => fetch(input, init)),
      sleep: this.#sleep,
      random: options.random ?? Math.random,
      now: this.#now,
      logger: options.logger,
    });
    this.#config = new Configuration({
      basePath: this.baseUrl,
      fetchApi: this.#send as unknown as typeof fetch,
      // The generated runtime wraps anything thrown by fetchApi in its own FetchError; rethrow our typed errors untouched.
      middleware: [
        {
          onError: async ({ error }) => {
            if (error instanceof VinocError) throw error;
            return undefined;
          },
        },
      ],
    });
  }

  /** Any generated API class (also the ones added by a future regeneration): `client.api(MessagesApi)`. */
  api<T extends BaseAPI>(ctor: ApiCtor<T>): T {
    let a = this.#cache.get(ctor) as T | undefined;
    if (!a) {
      a = new ctor(this.#config);
      this.#cache.set(ctor, a);
    }
    return a;
  }

  /** Generic request through the same transport (auth, retries, idempotency, UA, error mapping). Returns decoded JSON. */
  async raw<T = any>(method: string, path: string, options: RawRequestOptions = {}): Promise<T> {
    const q = Object.fromEntries(Object.entries(options.query ?? {}).filter(([, v]) => v !== undefined && v !== null));
    const qs = Object.keys(q).length ? '?' + querystring(q as HTTPQuery) : '';
    const url = this.baseUrl + (path.startsWith('/') ? path : '/' + path) + qs;
    const headers: Record<string, string> = { ...options.headers };
    let body: string | undefined;
    if (options.body !== undefined) {
      body = JSON.stringify(options.body);
      if (!Object.keys(headers).some((h) => h.toLowerCase() === 'content-type')) headers['Content-Type'] = 'application/json';
    }
    const res = await this.#send(
      url,
      { method: method.toUpperCase(), headers, body, signal: options.signal },
      { timeoutMs: options.timeout },
    );
    const text = await res.text();
    return (text ? JSON.parse(text) : undefined) as T;
  }

  /** Long-poll for the next inbound SMS of a number (OTP flow). See {@link waitForMessage}. */
  waitForMessage(ac: string, pn: string, options: WaitForMessageOptions = {}): Promise<InboundMessage> {
    return waitForMessage(this, ac, pn, options, this.#now);
  }

  /** Long-poll for a verification code. See {@link waitForCode}. */
  waitForCode(ac: string, pn: string, options: WaitForCodeOptions = {}): Promise<string> {
    return waitForCode(this, ac, pn, options, this.#now);
  }

  get analytics() { return this.api(AnalyticsApi); }
  get authorizedIps() { return this.api(AuthorizedIPsApi); }
  get billing() { return this.api(BillingApi); }
  get campaigns() { return this.api(CampaignsApi); }
  get companies() { return this.api(CompaniesApi); }
  get contacts() { return this.api(ContactsApi); }
  get conversations() { return this.api(ConversationsApi); }
  get lookups() { return this.api(LookupsApi); }
  get messages() { return this.api(MessagesApi); }
  get meta() { return this.api(MetaApi); }
  get numbers() { return this.api(NumbersApi); }
  get optOuts() { return this.api(OptOutsApi); }
  get pricing() { return this.api(PricingApi); }
  get rcs() { return this.api(RCSApi); }
  get reports() { return this.api(ReportsApi); }
  get sip() { return this.api(SIPApi); }
  get smpp() { return this.api(SMPPApi); }
  get senderPools() { return this.api(SenderPoolsApi); }
  get telegram() { return this.api(TelegramApi); }
  get testMode() { return this.api(TestModeApi); }
  get calls() { return this.api(CallsApi); }
  get flows() { return this.api(FlowsApi); }
  get oauth() { return this.api(OAuthApi); }
  /** Omni Clave: verification (OTP) and its settings, templates and stats. */
  get clave() { return this.api(OmniClaveApi); }
  /** Alias of `clave` (the tag was called Verify before 1.1). */
  get verify() { return this.api(OmniClaveApi); }
  /** Omni Velo: number masking (services, numbers, sessions, interactions). */
  get masking() { return this.api(OmniVeloApi); }
  get shortLinks() { return this.api(ShortLinksApi); }
  get webhooks() { return this.api(WebhooksApi); }
  get whatsapp() { return this.api(WhatsAppApi); }

  toString(): string {
    return `VinocClient(baseUrl=${this.baseUrl}, auth=***, sdk=${SDK_VERSION})`;
  }
  toJSON(): Record<string, unknown> {
    return { baseUrl: this.baseUrl, companyId: this.companyId, auth: '***' };
  }
  [INSPECT](): string {
    return this.toString();
  }
}
