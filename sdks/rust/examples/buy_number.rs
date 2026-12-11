//! Searches available numbers and buys the first one.
//!
//!     cargo run --example buy_number -- MX

use vinoc_omni::apis::numbers_api::{
    numbers_available, numbers_purchase, NumbersAvailableParams, NumbersPurchaseParams,
};
use vinoc_omni::models::PurchaseBody;
use vinoc_omni::{Client, Error};

#[tokio::main]
async fn main() -> Result<(), Error> {
    let country = std::env::args().nth(1).unwrap_or_else(|| "MX".into());
    let client = Client::from_env()?;
    let ac = client
        .company_id()
        .ok_or_else(|| Error::Config("VINOC_COMPANY_ID is not set".into()))?
        .to_string();
    let avail = numbers_available(
        client.config(),
        NumbersAvailableParams {
            ac: ac.clone(),
            country: Some(country),
            r#type: None,
            capability: None,
            contains: None,
            area: None,
            limit: Some(5),
            cursor: None,
            max_wait_ms: None,
        },
    )
    .await?;
    let Some(first) = avail.data.first() else {
        return Err(Error::Decode("no numbers available".into()));
    };
    println!("buying {}", first.e164);
    // The same Idempotency-Key is sent on every retry, so a purchase is never charged twice.
    let bought = numbers_purchase(
        client.config(),
        NumbersPurchaseParams {
            ac,
            purchase_body: PurchaseBody::new(first.e164.clone()),
            idempotency_key: None,
        },
    )
    .await?;
    println!("bought: {bought}");
    Ok(())
}
