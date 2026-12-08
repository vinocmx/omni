<?php

declare(strict_types=1);

namespace Vinoc\Omni;

use GuzzleHttp\Client;
use GuzzleHttp\ClientInterface;
use Vinoc\Omni\Errors\VinocError;
use Vinoc\Omni\Generated\Configuration;
use Vinoc\Omni\Pagination\Paginator;
use Vinoc\Omni\Retry\RetryPolicy;
use Vinoc\Omni\Retry\Transport;

/**
 * Entry point of the SDK. Every generated `*Api` class (one per spec tag) is reachable without hand-written code:
 *
 *     $client = new VinocClient(['apiKey' => ['sid' => 'SK...', 'secret' => '...']]);
 *     $client->messages->messagesSend($ac, $key, $body);          // MessagesApi
 *     $client->api(NumbersApi::class)->numbersList($ac);          // by class
 *     $client->api('senderPools');                                // by tag name
 *
 * Options: apiKey {sid, secret} | bearerToken (exactly one; else VINOC_KEY_SID + VINOC_KEY_SECRET), baseUrl
 * (VINOC_BASE_URL), timeout (30), connectTimeout (10), maxRetries (3), maxRetryDelay (30), autoIdempotencyKey (true),
 * appName / userAgentSuffix, logger (callable(string $message, array $context)), sleeper, jitter, handler (Guzzle
 * base handler), companyId (VINOC_COMPANY_ID).
 */
final class VinocClient
{
    public const DEFAULT_BASE_URL = 'https://omni.vinoc.mx/api/v1';

    public readonly string $baseUrl;
    public readonly ?string $companyId;
    public readonly string $userAgent;

    private readonly Auth $auth;
    private readonly Configuration $config;
    private readonly ClientInterface $http;
    private readonly float $timeout;
    /** @var array<string,object> */
    private array $apis = [];
    /** @var array<string,class-string>|null */
    private static ?array $apiMap = null;

    /** @param array<string,mixed> $options */
    public function __construct(array $options = [])
    {
        $apiKey = $options['apiKey'] ?? null;
        $bearer = $options['bearerToken'] ?? null;
        if ($apiKey !== null && $bearer !== null) {
            throw new \InvalidArgumentException('Pass either apiKey or bearerToken, not both.');
        }
        if ($apiKey === null && $bearer === null) {
            $sid = self::env('VINOC_KEY_SID');
            $secret = self::env('VINOC_KEY_SECRET');
            if ($sid !== null && $secret !== null) {
                $apiKey = ['sid' => $sid, 'secret' => $secret];
            }
        }
        if ($apiKey !== null) {
            if (!is_array($apiKey) || !is_string($apiKey['sid'] ?? null) || !is_string($apiKey['secret'] ?? null)
                || $apiKey['sid'] === '' || $apiKey['secret'] === '') {
                throw new \InvalidArgumentException('apiKey must be an array with non-empty sid and secret.');
            }
            $this->auth = Auth::basic($apiKey['sid'], $apiKey['secret']);
        } elseif (is_string($bearer) && $bearer !== '') {
            $this->auth = Auth::bearer($bearer);
        } else {
            throw new \InvalidArgumentException(
                'No credentials: pass apiKey {sid, secret} or bearerToken, or set VINOC_KEY_SID and VINOC_KEY_SECRET.'
            );
        }

        $base = (string) ($options['baseUrl'] ?? self::env('VINOC_BASE_URL') ?? self::DEFAULT_BASE_URL);
        $this->baseUrl = rtrim($base, '/');
        $this->companyId = $options['companyId'] ?? self::env('VINOC_COMPANY_ID');
        $this->timeout = (float) ($options['timeout'] ?? 30);
        $suffix = trim(($options['appName'] ?? '') . ' ' . ($options['userAgentSuffix'] ?? ''));
        $this->userAgent = Version::userAgent($suffix);

        $policy = new RetryPolicy(
            (int) ($options['maxRetries'] ?? 3),
            (float) ($options['maxRetryDelay'] ?? 30),
            $options['sleeper'] ?? null,
            $options['jitter'] ?? null,
        );
        $logger = $options['logger'] ?? null;
        if (is_object($logger) && !is_callable($logger) && method_exists($logger, 'debug')) {
            $psr = $logger;
            $logger = static function (string $message, array $context) use ($psr): void {
                $psr->debug($message, $context);
            };
        }
        $transport = new Transport(
            $this->auth,
            $this->userAgent,
            $policy,
            (bool) ($options['autoIdempotencyKey'] ?? true),
            $logger,
        );
        $this->http = new Client([
            'handler' => $transport->stack($options['handler'] ?? null),
            'timeout' => $this->timeout,
            'connect_timeout' => (float) ($options['connectTimeout'] ?? 10),
            'http_errors' => false,
        ]);

        $this->config = (new Configuration())->setHost($this->baseUrl);
    }

    private static function env(string $name): ?string
    {
        $v = getenv($name);
        return is_string($v) && $v !== '' ? $v : null;
    }

    /** A generated API object by spec tag ('messages', 'senderPools', ...) or class name. */
    public function api(string $nameOrClass): object
    {
        $class = self::resolveApi($nameOrClass);
        return $this->apis[$class] ??= new $class($this->http, $this->config);
    }

    public function __get(string $name): object
    {
        if (self::resolveApi($name, false) === null) {
            throw new \OutOfBoundsException('Unknown API "' . $name . '". Available: ' . implode(', ', self::apiNames()));
        }
        return $this->api($name);
    }

    public function __isset(string $name): bool
    {
        return self::resolveApi($name, false) !== null;
    }

    /** @return list<string> the generated API class names (short, e.g. "MessagesApi"). */
    public static function apiNames(): array
    {
        return array_map(static fn (string $c): string => substr($c, strrpos($c, '\\') + 1), array_values(self::apiMap()));
    }

    /** Friendly tag names (normalised) for the renamed or awkward ones: Verify became Omni Clave in 1.1. */
    private const ALIASES = ['clave' => 'omniclave', 'verify' => 'omniclave', 'masking' => 'omnivelo'];

    /** @return array<string,class-string> */
    private static function apiMap(): array
    {
        if (self::$apiMap === null) {
            $map = [];
            foreach (glob(__DIR__ . '/Generated/Api/*Api.php') ?: [] as $file) {
                $short = basename($file, '.php');
                $map[self::norm(substr($short, 0, -3))] = 'Vinoc\\Omni\\Generated\\Api\\' . $short;
            }
            self::$apiMap = $map;
        }
        return self::$apiMap;
    }

    private static function norm(string $s): string
    {
        return strtolower((string) preg_replace('/[^A-Za-z0-9]/', '', $s));
    }

    /** @return ($strict is true ? class-string : class-string|null) */
    private static function resolveApi(string $nameOrClass, bool $strict = true): ?string
    {
        $short = ltrim(strrchr('\\' . $nameOrClass, '\\') ?: $nameOrClass, '\\');
        $key = self::norm(str_ends_with($short, 'Api') && strlen($short) > 3 ? substr($short, 0, -3) : $short);
        $key = self::ALIASES[$key] ?? $key;
        $class = self::apiMap()[$key] ?? null;
        if ($class === null && $strict) {
            throw new \InvalidArgumentException('Unknown API "' . $nameOrClass . '". Available: ' . implode(', ', self::apiNames()));
        }
        return $class;
    }

    /** One list-endpoint helper bound to this client: items of every page, lazily. @see Paginator::paginate() */
    public function paginate(callable $call, array $options = []): \Generator
    {
        return Paginator::paginate($call, $options);
    }

    /** @see Idempotency::newKey() */
    public function newIdempotencyKey(): string
    {
        return Idempotency::newKey();
    }

    /**
     * Generic request through the same transport (auth, retries, idempotency, user-agent, error mapping).
     * Options: query (array), body (array|string), headers (array), timeout (seconds), idempotencyKey.
     * Returns the decoded JSON (assoc arrays) or null for an empty body.
     *
     * @param array{query?: array<string,mixed>, body?: mixed, headers?: array<string,string>, timeout?: int|float, idempotencyKey?: string} $options
     */
    public function raw(string $method, string $path, array $options = []): mixed
    {
        return $this->rawResponse($method, $path, $options)['body'];
    }

    /**
     * Like raw() but returns ['status' => int, 'headers' => array<string,string> (lower-case names, e.g.
     * 'idempotent-replayed'), 'body' => decoded JSON].
     *
     * @param array<string,mixed> $options
     * @return array{status: int, headers: array<string,string>, body: mixed}
     */
    public function rawResponse(string $method, string $path, array $options = []): array
    {
        $url = $this->baseUrl . '/' . ltrim($path, '/');
        $query = [];
        foreach (($options['query'] ?? []) as $k => $v) {
            if ($v !== null) {
                $query[$k] = is_bool($v) ? ($v ? 'true' : 'false') : $v;
            }
        }
        if ($query !== []) {
            $url .= (str_contains($url, '?') ? '&' : '?') . http_build_query($query, '', '&', PHP_QUERY_RFC3986);
        }
        $headers = ['Accept' => 'application/json'] + ($options['headers'] ?? []);
        if (isset($options['idempotencyKey'])) {
            $headers[Idempotency::HEADER] = $options['idempotencyKey'];
        }
        $req = ['headers' => $headers];
        if (array_key_exists('body', $options) && $options['body'] !== null) {
            if (is_string($options['body'])) {
                $req['body'] = $options['body'];
            } else {
                $req['body'] = json_encode($options['body'], JSON_THROW_ON_ERROR | JSON_UNESCAPED_SLASHES);
                $req['headers'] += ['Content-Type' => 'application/json'];
            }
        }
        if (isset($options['timeout'])) {
            $req['timeout'] = (float) $options['timeout'];
        }
        $response = $this->http->request(strtoupper($method), $url, $req);
        $raw = (string) $response->getBody();
        $decoded = null;
        if (trim($raw) !== '') {
            $decoded = json_decode($raw, true);
            if ($decoded === null && json_last_error() !== JSON_ERROR_NONE) {
                throw new VinocError('Response is not valid JSON (HTTP ' . $response->getStatusCode() . ').');
            }
        }
        $h = [];
        foreach ($response->getHeaders() as $name => $values) {
            $h[strtolower((string) $name)] = implode(', ', $values);
        }
        return ['status' => $response->getStatusCode(), 'headers' => $h, 'body' => $decoded];
    }

    /**
     * Long poll for the next inbound message of a number (see NumbersWait).
     *
     * @param array<string,mixed> $options since, timeout, pollTimeout, match (callable|regex), clock
     * @return array<string,mixed>
     */
    public function waitForMessage(string $ac, string $pn, array $options = []): array
    {
        return NumbersWait::waitForMessage($this, $ac, $pn, $options);
    }

    /** @param array<string,mixed> $options since, timeout, pollTimeout, pattern, clock */
    public function waitForCode(string $ac, string $pn, array $options = []): string
    {
        return NumbersWait::waitForCode($this, $ac, $pn, $options);
    }

    public function __toString(): string
    {
        return sprintf('VinocClient(baseUrl=%s, auth=%s)', $this->baseUrl, $this->auth);
    }

    /** @return array<string,mixed> */
    public function __debugInfo(): array
    {
        return ['baseUrl' => $this->baseUrl, 'companyId' => $this->companyId, 'userAgent' => $this->userAgent, 'auth' => (string) $this->auth];
    }

    public function __serialize(): array
    {
        throw new \LogicException('VinocClient cannot be serialized.');
    }
}
