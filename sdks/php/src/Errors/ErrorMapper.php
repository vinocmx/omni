<?php

declare(strict_types=1);

namespace Vinoc\Omni\Errors;

use Psr\Http\Message\ResponseInterface;

/** Maps an HTTP error response to the typed hierarchy (conformance/errors.json). */
final class ErrorMapper
{
    private const IDEMPOTENCY_CODES = [
        'idempotency_key_required',
        'invalid_idempotency_key',
        'idempotency_key_reuse',
        'idempotency_in_progress',
    ];

    public static function fromResponse(ResponseInterface $response): ApiError
    {
        $status = $response->getStatusCode();
        $raw = (string) $response->getBody();
        $headers = [];
        foreach ($response->getHeaders() as $name => $values) {
            $headers[strtolower((string) $name)] = implode(', ', $values);
        }
        $requestId = $response->getHeaderLine('X-Request-Id') ?: null;
        $retryAfter = self::parseRetryAfter($response->getHeaderLine('Retry-After'));

        $code = 'http_' . $status;
        $details = null;
        $message = null;
        $decoded = json_decode($raw, true);
        if (is_array($decoded) && is_array($decoded['error'] ?? null) && is_string($decoded['error']['code'] ?? null)) {
            $code = $decoded['error']['code'];
            $message = is_string($decoded['error']['message'] ?? null) ? $decoded['error']['message'] : $code;
            $details = $decoded['error']['details'] ?? null;
        }
        if ($message === null) {
            $trimmed = trim($raw);
            $message = $trimmed !== '' ? self::truncate($trimmed) : ($response->getReasonPhrase() ?: 'HTTP ' . $status);
        }

        $class = match (true) {
            in_array($code, self::IDEMPOTENCY_CODES, true) => IdempotencyError::class,
            $code === 'insufficient_balance' => InsufficientBalanceError::class,
            $status === 422 && $code === 'validation_error' => ValidationError::class,
            $status === 400 => BadRequestError::class,
            $status === 401 => AuthenticationError::class,
            $status === 403 => PermissionError::class,
            $status === 404 => NotFoundError::class,
            $status === 409 => ConflictError::class,
            $status === 429 => RateLimitError::class,
            $status >= 500 => ServerError::class,
            default => ApiError::class,
        };

        return new $class($status, $code, $message, $details, $requestId, $retryAfter, $headers);
    }

    /** Seconds from a Retry-After value (delta-seconds or HTTP-date); null when absent/unparseable. */
    public static function parseRetryAfter(string $value, ?int $now = null): int|float|null
    {
        $value = trim($value);
        if ($value === '') {
            return null;
        }
        if (is_numeric($value)) {
            $n = $value + 0;
            return $n < 0 ? 0 : $n;
        }
        $ts = strtotime($value);
        if ($ts === false) {
            return null;
        }
        return max(0, $ts - ($now ?? time()));
    }

    private static function truncate(string $s): string
    {
        if (function_exists('mb_substr')) {
            return mb_substr($s, 0, 200);
        }
        return substr($s, 0, 200);
    }
}
