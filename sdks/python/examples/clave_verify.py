"""Omni Clave: send a verification code and check it. Usage: python clave_verify.py +5215512345678 [code]."""

import sys

from vinoc_omni import BadRequestError, VerificationCheckBody, VerificationCreate, VinocClient

client = VinocClient()  # VINOC_KEY_SID / VINOC_KEY_SECRET / VINOC_COMPANY_ID from the environment
ac = client.company_id

# The Idempotency-Key is added automatically and reused on every retry, so a retried call never sends two codes.
verification = client.clave.verifications_create(ac=ac, verification_create=VerificationCreate(to=sys.argv[1], code_length=6))
print("sent", verification.id, "expires", verification.expires_at)

if len(sys.argv) > 2:
    try:
        result = client.clave.verification_check(
            ac=ac, id=verification.id, verification_check_body=VerificationCheckBody(code=sys.argv[2])
        )
        print("approved" if result.valid else f"wrong code, {result.attempts_left} attempts left")
    except BadRequestError as e:
        print(e.code, e.message)
