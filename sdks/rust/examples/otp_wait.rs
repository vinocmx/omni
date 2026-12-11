//! Waits for the next inbound SMS on a number you own and prints the one-time code in it.
//!
//!     cargo run --example otp_wait -- PN4Q7M2XJ8VB

use std::time::Duration;

use vinoc_omni::{Client, Error, WaitOptions};

#[tokio::main]
async fn main() -> Result<(), Error> {
    let Some(pn) = std::env::args().nth(1) else {
        eprintln!("usage: otp_wait <number id>");
        std::process::exit(2);
    };
    let client = Client::from_env()?;
    let ac = client
        .company_id()
        .ok_or_else(|| Error::Config("VINOC_COMPANY_ID is not set".into()))?
        .to_string();
    match client
        .wait_for_code(
            &ac,
            &pn,
            WaitOptions {
                timeout: Duration::from_secs(90),
                ..Default::default()
            },
        )
        .await
    {
        Ok(code) => println!("code: {code}"),
        Err(e) if e.is_timeout() => println!("nothing arrived in time"),
        Err(e) => return Err(e),
    }
    Ok(())
}
