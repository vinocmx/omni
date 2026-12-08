<?php

declare(strict_types=1);

namespace Vinoc\Omni\Retry;

use GuzzleHttp\Exception\TransferException;
use GuzzleHttp\HandlerStack;
use GuzzleHttp\Promise\Create;
use Psr\Http\Message\RequestInterface;
use Psr\Http\Message\ResponseInterface;
use Vinoc\Omni\Auth;
use Vinoc\Omni\Errors\ErrorMapper;
use Vinoc\Omni\Errors\VinocConnectionError;
use Vinoc\Omni\Errors\VinocTimeoutError;
use Vinoc\Omni\Idempotency;

/**
 * Guzzle middleware that every call (generated API classes and raw()) goes through: Authorization, User-Agent,
 * automatic Idempotency-Key, retry with Retry-After/backoff and mapping of HTTP errors to typed exceptions.
 * Retries are synchronous (the middleware waits on each attempt), so async variants also resolve after the retries.
 */
final class Transport
{
    private const REDACTED_HEADERS = ['authorization', 'proxy-authorization', 'cookie', 'set-cookie'];

    /** @var callable(string, array<string,mixed>): void|null */
    private $logger;

    /**
     * @param callable(string, array<string,mixed>): void|null $logger
     */
    public function __construct(
        private readonly Auth $auth,
        private readonly string $userAgent,
        private readonly RetryPolicy $policy,
        private readonly bool $autoIdempotencyKey = true,
        ?callable $logger = null,
    ) {
        $this->logger = $logger;
    }

    /** A handler stack (redirects + body preparation, no http_errors) with this middleware outermost. */
    public function stack(?callable $baseHandler = null): HandlerStack
    {
        $stack = HandlerStack::create($baseHandler);
        $stack->remove('http_errors');
        $stack->push($this, 'vinoc');
        return $stack;
    }

    public function __invoke(callable $next): callable
    {
        return function (RequestInterface $request, array $options) use ($next) {
            $request = $request->withHeader('Authorization', $this->auth->header())
                ->withHeader('User-Agent', $this->userAgent);
            if (
                $this->autoIdempotencyKey && strtoupper($request->getMethod()) === 'POST'
                && !$request->hasHeader(Idempotency::HEADER)
            ) {
                $request = $request->withHeader(Idempotency::HEADER, Idempotency::newKey());
            }
            $repeatable = RetryPolicy::isRepeatable($request->getMethod(), $request->hasHeader(Idempotency::HEADER));

            $attempt = 0;
            while (true) {
                $started = microtime(true);
                try {
                    if ($attempt > 0 && $request->getBody()->isSeekable()) {
                        $request->getBody()->rewind();
                    }
                    /** @var ResponseInterface $response */
                    $response = $next($request, $options)->wait();
                } catch (TransferException $e) {
                    $this->log($request, null, $attempt, $started, $e->getMessage());
                    if ($repeatable && $attempt < $this->policy->maxRetries) {
                        $this->policy->sleep($this->policy->delay($attempt));
                        $attempt++;
                        continue;
                    }
                    return Create::rejectionFor($this->networkError($e));
                }

                $status = $response->getStatusCode();
                $this->log($request, $response, $attempt, $started, null);
                if ($status < 400) {
                    return Create::promiseFor($response);
                }
                if ($attempt < $this->policy->maxRetries && $this->policy->shouldRetryStatus($status, $repeatable)) {
                    $this->policy->sleep($this->policy->delay($attempt, $response->getHeaderLine('Retry-After')));
                    $attempt++;
                    continue;
                }
                return Create::rejectionFor(ErrorMapper::fromResponse($response));
            }
        };
    }

    private function networkError(TransferException $e): \Throwable
    {
        $ctx = method_exists($e, 'getHandlerContext') ? $e->getHandlerContext() : [];
        $timedOut = (($ctx['errno'] ?? null) === 28) || stripos($e->getMessage(), 'timed out') !== false
            || stripos($e->getMessage(), 'timeout') !== false;
        return $timedOut
            ? new VinocTimeoutError('Request timed out: ' . self::scrub($e->getMessage()), 0, $e)
            : new VinocConnectionError('Connection failed: ' . self::scrub($e->getMessage()), 0, $e);
    }

    private static function scrub(string $m): string
    {
        return preg_replace('~(?i)(authorization|bearer|basic)\s+\S+~', '$1 ***', $m) ?? $m;
    }

    private function log(RequestInterface $request, ?ResponseInterface $response, int $attempt, float $started, ?string $error): void
    {
        if ($this->logger === null) {
            return;
        }
        $headers = [];
        foreach ($request->getHeaders() as $name => $values) {
            $headers[$name] = in_array(strtolower((string) $name), self::REDACTED_HEADERS, true) ? '***' : implode(', ', $values);
        }
        $uri = $request->getUri();
        ($this->logger)('vinoc-omni request', [
            'method' => $request->getMethod(),
            'url' => (string) $uri->withUserInfo(''),
            'attempt' => $attempt + 1,
            'status' => $response?->getStatusCode(),
            'request_id' => $response?->getHeaderLine('X-Request-Id') ?: null,
            'duration_ms' => (int) round((microtime(true) - $started) * 1000),
            'error' => $error !== null ? self::scrub($error) : null,
            'headers' => $headers,
        ]);
    }
}
