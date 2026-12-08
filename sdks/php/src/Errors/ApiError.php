<?php

declare(strict_types=1);

namespace Vinoc\Omni\Errors;

/** An HTTP answer with status >= 400. Never carries request headers. */
class ApiError extends VinocError
{
    /**
     * @param array<string,string> $headers response headers (lower-case names)
     */
    public function __construct(
        public readonly int $status,
        public readonly string $errorCode,
        string $message,
        public readonly mixed $details = null,
        public readonly ?string $requestId = null,
        public readonly int|float|null $retryAfter = null,
        public readonly array $headers = [],
    ) {
        parent::__construct($message, $status);
    }

    public function __toString(): string
    {
        return sprintf(
            '%s: [%d %s] %s%s',
            static::class,
            $this->status,
            $this->errorCode,
            $this->getMessage(),
            $this->requestId !== null ? ' (request_id=' . $this->requestId . ')' : ''
        );
    }
}
