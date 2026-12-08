<?php

declare(strict_types=1);

namespace Vinoc\Omni\Errors;

/** 402 insufficient_balance. `topUp()` = details.top_up. */
class InsufficientBalanceError extends ApiError
{
    /** @return array<string,mixed>|null */
    public function topUp(): ?array
    {
        return is_array($this->details) && is_array($this->details['top_up'] ?? null) ? $this->details['top_up'] : null;
    }
}
