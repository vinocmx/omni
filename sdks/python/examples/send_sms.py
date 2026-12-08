"""Send an SMS. Reads VINOC_KEY_SID / VINOC_KEY_SECRET / VINOC_COMPANY_ID from the environment."""

from vinoc_omni import ApiError, InsufficientBalanceError, SendMessageBody, VinocClient

client = VinocClient()  # credentials from the environment
ac = client.company_id

try:
    # An Idempotency-Key is added automatically (same key on every retry of this call).
    client.messages.messages_send(
        ac=ac,
        send_message_body=SendMessageBody(to="+5215522222222", body="Hola desde Vinoc Omni"),
    )
    print("queued")
except InsufficientBalanceError as e:
    print("top up needed:", e.top_up)
except ApiError as e:
    print(e.status, e.code, e.request_id)
