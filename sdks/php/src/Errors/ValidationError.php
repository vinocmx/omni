<?php

declare(strict_types=1);

namespace Vinoc\Omni\Errors;

/** 422 validation_error. `fields()` = details.fields. */
class ValidationError extends ApiError
{
    /** @return array<string,mixed> */
    public function fields(): array
    {
        return is_array($this->details) && is_array($this->details['fields'] ?? null) ? $this->details['fields'] : [];
    }
}
