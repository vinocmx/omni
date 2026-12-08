package mx.vinoc.omni;

import com.google.gson.JsonArray;
import com.google.gson.JsonElement;
import com.google.gson.JsonObject;
import java.lang.reflect.Method;
import java.util.ArrayList;
import java.util.Collections;
import java.util.HashSet;
import java.util.Iterator;
import java.util.List;
import java.util.Map;
import java.util.NoSuchElementException;
import java.util.Set;
import java.util.Spliterator;
import java.util.Spliterators;
import java.util.function.Function;
import java.util.stream.Stream;
import java.util.stream.StreamSupport;
import mx.vinoc.omni.errors.VinocException;

/**
 * Lazy pagination over any {@code {data, next_cursor}} list endpoint ({@code ?limit=&cursor=}).
 *
 * <pre>{@code
 * Paginator<Object> all = Paginator.paginate(c -> numbers.numbersList(ac, null, null, null, null, 100, c), Object.class);
 * for (Object n : all) { ... }
 * all.stream().limit(10).forEach(...);
 * }</pre>
 *
 * Stops when {@code next_cursor} is null/empty or repeats (never loops), supports {@link #maxItems(long)} and page-level
 * iteration with {@link #pages()}. Each call to {@link #iterator()}, {@link #stream()} or {@link #pages()} starts over.
 */
public final class Paginator<T> implements Iterable<T> {
  /** One page request: {@code fetch(cursor)} with a null cursor for the first page. May throw checked exceptions. */
  @FunctionalInterface
  public interface PageCall<P> {
    P fetch(String cursor) throws Exception;
  }

  private final PageCall<?> call;
  private final Function<Object, List<T>> items;
  private final Function<Object, String> next;
  private final String startCursor;
  private final long maxItems;

  private Paginator(
      PageCall<?> call,
      Function<Object, List<T>> items,
      Function<Object, String> next,
      String startCursor,
      long maxItems) {
    this.call = call;
    this.items = items;
    this.next = next;
    this.startCursor = startCursor;
    this.maxItems = maxItems;
  }

  /**
   * Paginates pages exposing {@code getData()} and {@code getNextCursor()} (every generated page model), a Gson
   * {@code JsonObject} or a {@code Map} with {@code data} and {@code next_cursor}. {@code itemType} only types the result.
   */
  public static <P, T> Paginator<T> paginate(PageCall<P> call, Class<T> itemType) {
    return new Paginator<>(call, Paginator::extractItems, Paginator::extractNext, null, Long.MAX_VALUE);
  }

  /** Paginates with explicit accessors for the page type. */
  public static <P, T> Paginator<T> paginate(
      PageCall<P> call, Function<P, List<T>> items, Function<P, String> nextCursor) {
    @SuppressWarnings("unchecked")
    Function<Object, List<T>> i = (Function<Object, List<T>>) (Function<?, ?>) items;
    @SuppressWarnings("unchecked")
    Function<Object, String> n = (Function<Object, String>) (Function<?, ?>) nextCursor;
    return new Paginator<>(call, i, n, null, Long.MAX_VALUE);
  }

  /** Yields at most {@code n} items. */
  public Paginator<T> maxItems(long n) {
    return new Paginator<>(call, items, next, startCursor, n);
  }

  /** Starts from an already known cursor instead of the first page. */
  public Paginator<T> startingAfter(String cursor) {
    return new Paginator<>(call, items, next, cursor, maxItems);
  }

  @Override
  public Iterator<T> iterator() {
    final Iterator<List<T>> pages = pages().iterator();
    return new Iterator<T>() {
      private Iterator<T> current = Collections.emptyIterator();

      @Override
      public boolean hasNext() {
        while (!current.hasNext() && pages.hasNext()) {
          current = pages.next().iterator();
        }
        return current.hasNext();
      }

      @Override
      public T next() {
        if (!hasNext()) {
          throw new NoSuchElementException();
        }
        return current.next();
      }
    };
  }

  /** Lazy stream of items. */
  public Stream<T> stream() {
    return StreamSupport.stream(
        Spliterators.spliteratorUnknownSize(iterator(), Spliterator.ORDERED | Spliterator.NONNULL), false);
  }

  /** Page-level iteration: each element is the {@code data} list of one page. */
  public Iterable<List<T>> pages() {
    return () -> new PageIterator();
  }

  /** Drains everything (respecting {@link #maxItems}) into a list. */
  public List<T> toList() {
    List<T> out = new ArrayList<>();
    for (T t : this) {
      out.add(t);
    }
    return out;
  }

  private final class PageIterator implements Iterator<List<T>> {
    private String cursor = startCursor;
    private boolean done;
    private long remaining = maxItems;
    private final Set<String> seen = new HashSet<>();

    PageIterator() {
      if (startCursor != null) {
        seen.add(startCursor);
      }
      done = remaining <= 0;
    }

    @Override
    public boolean hasNext() {
      return !done;
    }

    @Override
    public List<T> next() {
      if (done) {
        throw new NoSuchElementException();
      }
      Object page;
      try {
        page = call.fetch(cursor);
      } catch (RuntimeException e) {
        throw e;
      } catch (Exception e) {
        throw new VinocException("page request failed: " + e.getMessage(), e);
      }
      List<T> data = items.apply(page);
      if (data == null) {
        data = Collections.emptyList();
      }
      if (data.size() >= remaining) {
        data = data.subList(0, (int) remaining);
        done = true;
      }
      remaining -= data.size();
      String n = next.apply(page);
      if (n == null || n.isEmpty() || !seen.add(n)) {
        done = true;
      } else {
        cursor = n;
      }
      return data;
    }
  }

  // ---- page shape extraction -------------------------------------------------------------------------------------

  @SuppressWarnings("unchecked")
  private static <T> List<T> extractItems(Object page) {
    if (page instanceof JsonObject) {
      JsonObject o = (JsonObject) page;
      List<T> out = new ArrayList<>();
      if (o.has("data") && o.get("data").isJsonArray()) {
        JsonArray a = o.getAsJsonArray("data");
        for (JsonElement e : a) {
          out.add((T) e);
        }
      }
      return out;
    }
    if (page instanceof Map) {
      Object d = ((Map<?, ?>) page).get("data");
      return d instanceof List ? (List<T>) d : null;
    }
    Object d = invoke(page, "getData");
    return d instanceof List ? (List<T>) d : null;
  }

  private static String extractNext(Object page) {
    if (page instanceof JsonObject) {
      JsonObject o = (JsonObject) page;
      return o.has("next_cursor") && o.get("next_cursor").isJsonPrimitive() ? o.get("next_cursor").getAsString() : null;
    }
    if (page instanceof Map) {
      Object c = ((Map<?, ?>) page).get("next_cursor");
      return c == null ? null : c.toString();
    }
    Object c = invoke(page, "getNextCursor");
    return c == null ? null : c.toString();
  }

  private static Object invoke(Object page, String getter) {
    if (page == null) {
      return null;
    }
    try {
      Method m = page.getClass().getMethod(getter);
      return m.invoke(page);
    } catch (ReflectiveOperationException e) {
      throw new VinocException(
          "page type " + page.getClass().getName() + " has no " + getter + "(): not a {data, next_cursor} page", e);
    }
  }
}
