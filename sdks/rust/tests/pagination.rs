mod common;

use common::{client, Mock, Reply, AC};
use futures_util::StreamExt;
use serde_json::json;
use vinoc_omni::apis::numbers_api;
use vinoc_omni::{paginate, Error, ErrorKind, Page};

fn mock_pages(
    pages: Vec<(Vec<&'static str>, Option<&'static str>)>,
) -> impl Fn(&common::Recorded, usize) -> Reply {
    move |r, _| {
        let idx = match r.query("cursor").as_deref() {
            None => 0,
            Some(c) => c.trim_start_matches('c').parse::<usize>().unwrap(),
        };
        let (items, next) = &pages[idx];
        Reply::json(200, json!({"data": items, "next_cursor": next}))
    }
}

async fn fetch_page(
    c: &vinoc_omni::Client,
    cursor: Option<String>,
) -> vinoc_omni::Result<Page<serde_json::Value>> {
    let p = numbers_api::numbers_list(
        c.config(),
        numbers_api::NumbersListParams {
            ac: AC.into(),
            routed_to: None,
            group: None,
            q: None,
            routing: None,
            limit: Some(2),
            cursor,
        },
    )
    .await?;
    Ok(Page::new(p.data, p.next_cursor.flatten()))
}

#[tokio::test]
async fn three_pages_are_followed_lazily() {
    let mock = Mock::start(mock_pages(vec![
        (vec!["a", "b"], Some("c1")),
        (vec!["c", "d"], Some("c2")),
        (vec!["e"], None),
    ]))
    .await;
    let c = client(&mock).build().unwrap();
    let mut it = paginate(|cursor| fetch_page(&c, cursor));
    let first = it.next_item().await.unwrap().unwrap();
    assert_eq!(first, json!("a"));
    assert_eq!(mock.count(), 1, "lazy: only the first page was fetched");
    let mut rest = vec![first];
    while let Some(i) = it.next_item().await.unwrap() {
        rest.push(i);
    }
    assert_eq!(
        rest,
        vec![json!("a"), json!("b"), json!("c"), json!("d"), json!("e")]
    );
    assert_eq!(mock.count(), 3);
    assert!(it.next_item().await.unwrap().is_none());
    assert_eq!(mock.count(), 3, "nothing more after the last page");
}

#[tokio::test]
async fn stream_collect_pages_and_max_items() {
    let mock = Mock::start(mock_pages(vec![
        (vec!["a", "b"], Some("c1")),
        (vec!["c", "d"], Some("c2")),
        (vec!["e"], None),
    ]))
    .await;
    let c = client(&mock).build().unwrap();
    let all: Vec<_> = paginate(|cur| fetch_page(&c, cur))
        .into_stream()
        .collect::<Vec<_>>()
        .await
        .into_iter()
        .collect::<Result<_, _>>()
        .unwrap();
    assert_eq!(all.len(), 5);
    let pages: Vec<_> = paginate(|cur| fetch_page(&c, cur))
        .into_page_stream()
        .map(|p| p.unwrap().len())
        .collect()
        .await;
    assert_eq!(pages, vec![2, 2, 1]);
    let before = mock.count();
    let three = paginate(|cur| fetch_page(&c, cur))
        .max_items(3)
        .collect_all()
        .await
        .unwrap();
    assert_eq!(three, vec![json!("a"), json!("b"), json!("c")]);
    assert_eq!(
        mock.count() - before,
        2,
        "the third page is never requested"
    );
}

#[tokio::test]
async fn a_repeated_cursor_never_loops() {
    let mock =
        Mock::start(|_, _| Reply::json(200, json!({"data": ["x"], "next_cursor": "same"}))).await;
    let c = client(&mock).build().unwrap();
    let all = paginate(|cur| fetch_page(&c, cur))
        .collect_all()
        .await
        .unwrap();
    assert_eq!(
        all.len(),
        2,
        "first page, then the page of cursor `same`, then stop"
    );
    assert_eq!(mock.count(), 2);
}

#[tokio::test]
async fn an_error_ends_the_walk_once() {
    let mock = Mock::start(|r, _| {
        if r.query("cursor").is_none() {
            Reply::json(200, json!({"data": ["a"], "next_cursor": "c1"}))
        } else {
            Reply::json(
                404,
                json!({"error": {"code": "not_found", "message": "gone"}}),
            )
        }
    })
    .await;
    let c = client(&mock).build().unwrap();
    let mut it = paginate(|cur| fetch_page(&c, cur));
    assert_eq!(it.next_item().await.unwrap(), Some(json!("a")));
    let e: Error = it.next_item().await.unwrap_err();
    assert_eq!(e.kind(), Some(ErrorKind::NotFound));
    assert!(it.next_item().await.unwrap().is_none());
}
