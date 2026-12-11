//! Sends an SMS.
//!
//!     cargo run --example send_sms -- +5215512345678 "Hello from Vinoc Omni"

use vinoc_omni::apis::messages_api::{messages_send, MessagesSendParams};
use vinoc_omni::models::SendMessageBody;
use vinoc_omni::{Client, Error, ErrorKind};

#[tokio::main]
async fn main() -> Result<(), Error> {
    let mut args = std::env::args().skip(1);
    let (Some(to), Some(text)) = (args.next(), args.next()) else {
        eprintln!("usage: send_sms <to E.164> <text>");
        std::process::exit(2);
    };
    let client = Client::from_env()?;
    let ac = client
        .company_id()
        .ok_or_else(|| Error::Config("VINOC_COMPANY_ID is not set".into()))?
        .to_string();
    // An Idempotency-Key is added for you and is identical on every retry, so a retry never bills twice.
    let sent = messages_send(
        client.config(),
        MessagesSendParams {
            ac,
            send_message_body: SendMessageBody::new(text, to),
            idempotency_key: None,
        },
    )
    .await;
    match sent.map_err(Error::from) {
        Ok(()) => println!("accepted"),
        Err(e) if e.kind() == Some(ErrorKind::InsufficientBalance) => {
            println!("top up first: {:?}", e.as_api().and_then(|a| a.top_up()));
        }
        Err(e) => return Err(e),
    }
    Ok(())
}
