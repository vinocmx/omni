import { createServer, type IncomingMessage, type ServerResponse, type Server } from 'node:http';
import type { AddressInfo } from 'node:net';
import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { VinocClient, type VinocClientOptions } from '../src/index.js';

export interface Recorded {
  method: string;
  url: string;
  path: string;
  query: URLSearchParams;
  headers: IncomingMessage['headers'];
  body: string;
}
export interface Reply {
  status?: number;
  headers?: Record<string, string>;
  json?: unknown;
  raw?: string;
  /** never answer (for timeouts) */
  hang?: boolean;
  /** destroy the socket */
  drop?: boolean;
}
export type Handler = (req: Recorded, n: number) => Reply;

export interface Mock {
  baseUrl: string;
  requests: Recorded[];
  close(): Promise<void>;
  setHandler(h: Handler): void;
}

export async function startMock(handler: Handler): Promise<Mock> {
  const requests: Recorded[] = [];
  let current = handler;
  const server: Server = createServer((req: IncomingMessage, res: ServerResponse) => {
    const chunks: Buffer[] = [];
    req.on('data', (c: Buffer) => chunks.push(c));
    req.on('end', () => {
      const u = new URL(req.url ?? '/', 'http://x');
      const rec: Recorded = {
        method: req.method ?? '',
        url: req.url ?? '',
        path: u.pathname,
        query: u.searchParams,
        headers: req.headers,
        body: Buffer.concat(chunks).toString('utf8'),
      };
      requests.push(rec);
      const r = current(rec, requests.length - 1);
      if (r.hang) return;
      if (r.drop) return void req.socket.destroy();
      const body = r.raw !== undefined ? r.raw : r.json !== undefined ? JSON.stringify(r.json) : '';
      res.writeHead(r.status ?? 200, { ...(r.json !== undefined ? { 'content-type': 'application/json' } : {}), ...r.headers });
      res.end(body);
    });
  });
  await new Promise<void>((ok) => server.listen(0, '127.0.0.1', ok));
  const port = (server.address() as AddressInfo).port;
  return {
    baseUrl: `http://127.0.0.1:${port}/api/v1`,
    requests,
    setHandler: (h) => {
      current = h;
    },
    close: () =>
      new Promise<void>((ok) => {
        server.closeAllConnections();
        server.close(() => ok());
      }),
  };
}

export const FAKE_SID = 'SK_test_sid_123';
export const FAKE_SECRET = 'sekret_fake_value_456';

export interface TestClient {
  client: VinocClient;
  delays: number[];
}

/** Client with instant sleeps (recorded) and a fixed jitter source of 0.5. */
export function testClient(mock: { baseUrl: string }, extra: VinocClientOptions = {}): TestClient {
  const delays: number[] = [];
  const client = new VinocClient({
    apiKey: { sid: FAKE_SID, secret: FAKE_SECRET },
    baseUrl: mock.baseUrl,
    sleep: async (ms) => {
      delays.push(ms);
    },
    random: () => 0.5,
    ...extra,
  });
  return { client, delays };
}

export function conformance<T>(file: string): T {
  return JSON.parse(readFileSync(resolve(process.cwd(), '..', 'conformance', file), 'utf8')) as T;
}

export function versionFile(): string {
  return readFileSync(resolve(process.cwd(), '..', 'VERSION'), 'utf8').trim();
}
