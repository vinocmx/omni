//! Walks every number of the company, 100 per request, following `next_cursor` lazily.
//!
//!     cargo run --example paginate

use vinoc_omni::apis::numbers_api::{numbers_list, NumbersListParams};
use vinoc_omni::{paginate, Client, Error, Page};

#[tokio::main]
async fn main() -> Result<(), Error> {
    let client = Client::from_env()?;
    let ac = client
        .company_id()
        .ok_or_else(|| Error::Config("VINOC_COMPANY_ID is not set".into()))?
        .to_string();
    // `paginate` works for every list endpoint: fetch ONE page for a cursor and say where the next one starts.
    let mut numbers = paginate(|cursor| {
        let (client, ac) = (&client, ac.clone());
        async move {
            let page = numbers_list(
                client.config(),
                NumbersListParams {
                    ac,
                    routed_to: None,
                    group: None,
                    q: None,
                    routing: None,
                    limit: Some(100),
                    cursor,
                },
            )
            .await?;
            Ok(Page::new(page.data, page.next_cursor.flatten()))
        }
    });
    while let Some(number) = numbers.next_item().await? {
        println!("{number}");
    }
    Ok(())
}
