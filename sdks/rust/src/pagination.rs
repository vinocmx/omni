//! Cursor pagination: every list endpoint answers `{data, next_cursor}` and takes `?limit=&cursor=`.
//!
//! [`paginate`] works for EVERY list call, present and future: give it a function that fetches one page for a cursor.
//!
//! ```no_run
//! # async fn demo(client: vinoc_omni::Client) -> vinoc_omni::Result<()> {
//! use vinoc_omni::{apis::numbers_api, paginate, Page};
//! let ac = client.company_id().unwrap().to_string();
//! let mut numbers = paginate(|cursor| {
//!     let (client, ac) = (&client, ac.clone());
//!     async move {
//!         let page = numbers_api::numbers_list(
//!             client.config(),
//!             numbers_api::NumbersListParams { ac, routed_to: None, group: None, q: None, routing: None, limit: Some(100), cursor },
//!         )
//!         .await?;
//!         Ok(Page::new(page.data, page.next_cursor.flatten()))
//!     }
//! });
//! while let Some(number) = numbers.next_item().await? {
//!     println!("{number}");
//! }
//! # Ok(()) }
//! ```

use std::collections::{HashSet, VecDeque};
use std::future::Future;
use std::marker::PhantomData;

use futures_core::Stream;

use crate::error::Result;

/// One page of a list answer.
#[derive(Debug, Clone)]
pub struct Page<T> {
    /// The items (`data`).
    pub items: Vec<T>,
    /// `next_cursor`; `None` or empty on the last page.
    pub next_cursor: Option<String>,
}

impl<T> Page<T> {
    /// A page from `data` and `next_cursor`.
    pub fn new(items: Vec<T>, next_cursor: Option<String>) -> Page<T> {
        Page { items, next_cursor }
    }
}

/// A lazy walk over the pages of a list endpoint. Stops at the last page, never loops on a repeated cursor, and can be
/// capped with [`Paginator::max_items`].
pub struct Paginator<T, F, Fut> {
    fetch: F,
    cursor: Option<String>,
    seen: HashSet<String>,
    done: bool,
    buffer: VecDeque<T>,
    max_items: Option<usize>,
    count: usize,
    _fut: PhantomData<fn() -> Fut>,
}

/// Starts a [`Paginator`]: `fetch(cursor)` performs ONE page request (`None` for the first page).
pub fn paginate<T, F, Fut>(fetch: F) -> Paginator<T, F, Fut>
where
    F: FnMut(Option<String>) -> Fut,
    Fut: Future<Output = Result<Page<T>>>,
{
    Paginator {
        fetch,
        cursor: None,
        seen: HashSet::new(),
        done: false,
        buffer: VecDeque::new(),
        max_items: None,
        count: 0,
        _fut: PhantomData,
    }
}

impl<T, F, Fut> Paginator<T, F, Fut>
where
    F: FnMut(Option<String>) -> Fut,
    Fut: Future<Output = Result<Page<T>>>,
{
    /// Stops after `n` items.
    pub fn max_items(mut self, n: usize) -> Self {
        self.max_items = Some(n);
        self
    }

    /// The next page (`None` after the last one). An error ends the walk: the next call returns `None`.
    pub async fn next_page(&mut self) -> Result<Option<Vec<T>>> {
        if self.done {
            return Ok(None);
        }
        if self.max_items.is_some_and(|m| self.count >= m) {
            self.done = true;
            return Ok(None);
        }
        let page = match (self.fetch)(self.cursor.take()).await {
            Ok(p) => p,
            Err(e) => {
                self.done = true;
                return Err(e);
            }
        };
        let mut items = page.items;
        if let Some(m) = self.max_items {
            if self.count + items.len() >= m {
                items.truncate(m - self.count);
                self.done = true;
            }
        }
        self.count += items.len();
        match page.next_cursor.filter(|c| !c.is_empty()) {
            Some(next) if !self.done => {
                // A cursor the server already returned would loop forever.
                if self.seen.insert(next.clone()) {
                    self.cursor = Some(next);
                } else {
                    self.done = true;
                }
            }
            _ => self.done = true,
        }
        Ok(Some(items))
    }

    /// The next item, fetching the next page when needed (`None` at the end).
    pub async fn next_item(&mut self) -> Result<Option<T>> {
        loop {
            if let Some(item) = self.buffer.pop_front() {
                return Ok(Some(item));
            }
            match self.next_page().await? {
                Some(items) => self.buffer.extend(items),
                None => return Ok(None),
            }
        }
    }

    /// Every remaining item (use [`Paginator::max_items`] on large lists).
    pub async fn collect_all(mut self) -> Result<Vec<T>> {
        let mut all: Vec<T> = self.buffer.drain(..).collect();
        while let Some(items) = self.next_page().await? {
            all.extend(items);
        }
        Ok(all)
    }

    /// The items as a [`Stream`] (`futures_util::StreamExt` gives `next()`, `try_collect`, ...).
    pub fn into_stream(self) -> impl Stream<Item = Result<T>> {
        futures_util::stream::unfold(self, |mut p| async move {
            match p.next_item().await {
                Ok(Some(item)) => Some((Ok(item), p)),
                Ok(None) => None,
                Err(e) => Some((Err(e), p)),
            }
        })
    }

    /// The pages as a [`Stream`].
    pub fn into_page_stream(self) -> impl Stream<Item = Result<Vec<T>>> {
        futures_util::stream::unfold(self, |mut p| async move {
            match p.next_page().await {
                Ok(Some(items)) => Some((Ok(items), p)),
                Ok(None) => None,
                Err(e) => Some((Err(e), p)),
            }
        })
    }
}
