<?php

declare(strict_types=1);

namespace Vinoc\Omni\Retry;

use Vinoc\Omni\Errors\ErrorMapper;

/** When to retry and how long to wait. Sleeper and jitter are injectable so tests run instantly. */
final class RetryPolicy
{
    private const RETRY_STATUSES = [429, 500, 502, 503, 504];
    private const SAFE_METHODS = ['GET', 'HEAD', 'PUT', 'DELETE', 'OPTIONS'];

    /** @var callable(float): void */
    private $sleeper;
    /** @var callable(float): float */
    private $jitter;

    /**
     * @param callable(float): void|null $sleeper receives seconds
     * @param callable(float): float|null $jitter receives the upper bound, returns a value in [0, bound]
     */
    public function __construct(
        public readonly int $maxRetries = 3,
        public readonly float $maxRetryDelay = 30.0,
        ?callable $sleeper = null,
        ?callable $jitter = null,
        public readonly float $baseDelay = 0.5,
    ) {
        $this->sleeper = $sleeper ?? static function (float $s): void {
            if ($s > 0) {
                usleep((int) round($s * 1_000_000));
            }
        };
        $this->jitter = $jitter ?? static fn (float $bound): float => mt_rand() / mt_getrandmax() * $bound;
    }

    public function sleep(float $seconds): void
    {
        ($this->sleeper)($seconds);
    }

    /** Is a request with this method/idempotency key safe to repeat after a 5xx or network error? */
    public static function isRepeatable(string $method, bool $hasIdempotencyKey): bool
    {
        return $hasIdempotencyKey || in_array(strtoupper($method), self::SAFE_METHODS, true);
    }

    public function shouldRetryStatus(int $status, bool $repeatable): bool
    {
        if (!in_array($status, self::RETRY_STATUSES, true)) {
            return false;
        }
        return $status === 429 || $repeatable;
    }

    /** Delay before retry number $attempt+1 (attempt starts at 0). */
    public function delay(int $attempt, string $retryAfterHeader = ''): float
    {
        $ra = ErrorMapper::parseRetryAfter($retryAfterHeader);
        if ($ra !== null) {
            return min((float) $ra, $this->maxRetryDelay);
        }
        $bound = min($this->maxRetryDelay, $this->baseDelay * (2 ** $attempt));
        return max(0.0, min($bound, ($this->jitter)($bound)));
    }
}
