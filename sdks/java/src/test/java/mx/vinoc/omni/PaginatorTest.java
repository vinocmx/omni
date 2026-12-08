package mx.vinoc.omni;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertNull;
import static org.junit.jupiter.api.Assertions.assertThrows;

import com.google.gson.JsonElement;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import java.util.List;
import java.util.stream.Collectors;
import mx.vinoc.omni.TestServer.Resp;
import mx.vinoc.omni.errors.NotFoundException;
import mx.vinoc.omni.generated.model.ObjectPage;
import org.junit.jupiter.api.Test;

class PaginatorTest {
  private static String page(String items, String next) {
    return "{\"data\":[" + items + "],\"next_cursor\":" + (next == null ? "null" : "\"" + next + "\"") + "}";
  }

  @Test
  void generatedListAcrossThreePages() throws Exception {
    try (TestServer s = new TestServer(); VinocClient c = Fixtures.builder(s, new Fixtures.RecordingSleeper()).build()) {
      s.enqueue(
          Resp.json(200, page("{\"id\":\"PN1\"},{\"id\":\"PN2\"}", "c2")),
          Resp.json(200, page("{\"id\":\"PN3\"}", "c3")),
          Resp.json(200, page("{\"id\":\"PN4\"}", null)));
      Paginator<Object> p = Paginator.paginate((String cur) -> c.numbers().numbersList(Fixtures.AC, null, null, null, null, 2, cur), Object.class);
      assertEquals(4, p.toList().size());
      List<TestServer.Req> reqs = s.requests();
      assertEquals(3, reqs.size());
      assertNull(reqs.get(0).query("cursor"));
      assertEquals("c2", reqs.get(1).query("cursor"));
      assertEquals("c3", reqs.get(2).query("cursor"));
      assertEquals("2", reqs.get(2).query("limit"));
    }
  }

  @Test
  void lazyStreamStopsFetching() throws Exception {
    try (TestServer s = new TestServer(); VinocClient c = Fixtures.builder(s, new Fixtures.RecordingSleeper()).build()) {
      s.enqueue(
          Resp.json(200, page("1,2", "b")), Resp.json(200, page("3,4", "c")), Resp.json(200, page("5", null)));
      Paginator<JsonElement> p = c.raw().paginate("/things", Collections.singletonMap("limit", 2));
      List<Integer> first3 = p.stream().limit(3).map(JsonElement::getAsInt).collect(Collectors.toList());
      assertEquals(Arrays.asList(1, 2, 3), first3);
      assertEquals(2, s.requests().size(), "third page never requested");
      assertEquals("2", s.requests().get(0).query("limit"));
    }
  }

  @Test
  void maxItemsAndPageLevelIteration() {
    List<String> cursors = new ArrayList<>();
    Paginator<Integer> p =
        Paginator.paginate(
            (String cur) -> {
              cursors.add(cur);
              int n = cur == null ? 0 : Integer.parseInt(cur);
              return new int[] {n * 2 + 1, n * 2 + 2, n + 1};
            },
            a -> Arrays.asList(a[0], a[1]),
            a -> a[2] >= 5 ? null : String.valueOf(a[2]));
    assertEquals(Arrays.asList(1, 2, 3), p.maxItems(3).toList());
    List<List<Integer>> pages = new ArrayList<>();
    p.pages().forEach(pages::add);
    assertEquals(5, pages.size());
    assertEquals(Arrays.asList(1, 2), pages.get(0));
  }

  @Test
  void repeatedCursorNeverLoops() {
    int[] calls = {0};
    Paginator<Integer> p =
        Paginator.paginate((String cur) -> ++calls[0], i -> Collections.singletonList(i), i -> "same");
    assertEquals(Arrays.asList(1, 2), p.toList());
  }

  @Test
  void emptyCursorStopsAndEmptyPageWithCursorContinues() {
    Paginator<Integer> p =
        Paginator.paginate(
            (String cur) -> cur == null ? "a" : cur.equals("next-a") ? "b" : "c",
            x -> x.equals("a") ? Collections.<Integer>emptyList() : Collections.singletonList(7),
            x -> x.equals("c") ? "" : "next-" + x);
    assertEquals(Arrays.asList(7, 7), p.toList());
  }

  @Test
  void reflectiveAccessOnGeneratedPageType() {
    ObjectPage pg = new ObjectPage();
    pg.setData(Arrays.<Object>asList("x", "y"));
    assertEquals(Arrays.<Object>asList("x", "y"), Paginator.paginate((String cur) -> pg, Object.class).toList());
  }

  @Test
  void apiErrorsPropagateFromPageFetch() throws Exception {
    try (TestServer s = new TestServer(); VinocClient c = Fixtures.builder(s, new Fixtures.RecordingSleeper()).build()) {
      s.enqueue(Resp.json(404, "{\"error\":{\"code\":\"not_found\",\"message\":\"x\"}}"));
      assertThrows(NotFoundException.class, () -> c.raw().paginate("/gone", null).toList());
    }
  }
}
