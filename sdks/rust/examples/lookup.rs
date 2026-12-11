//! Looks a phone number up.
//!
//!     cargo run --example lookup -- +5215512345678

use vinoc_omni::apis::lookups_api::{lookups_get, LookupsGetParams};
use vinoc_omni::{Client, Error};

#[tokio::main]
async fn main() -> Result<(), Error> {
    let Some(number) = std::env::args().nth(1) else {
        eprintln!("usage: lookup <number E.164>");
        std::process::exit(2);
    };
    let client = Client::from_env()?;
    let res = lookups_get(
        client.config(),
        LookupsGetParams {
            number,
            product: None,
            idempotency_key: None,
        },
    )
    .await?;
    println!("country={} id={}", res.country, res.lookup_id);
    Ok(())
}
