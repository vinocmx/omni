package mx.vinoc.omni;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertThrows;

import java.time.Duration;
import mx.vinoc.omni.TestServer.Resp;
import mx.vinoc.omni.errors.VinocTimeoutException;
import org.junit.jupiter.api.Test;

class NumbersWaitTest {
  private static final String TIMED_OUT = "{\"timed_out\":true,\"data\":null}";

  private static String msg(String id, String body) {
    return "{\"timed_out\":false,\"data\":{\"id\":\"" + id + "\",\"body\":\"" + body + "\",\"from\":\"+5215511111111\"}}";
  }

  @Test
  void loopsOnTimedOutThenReturnsMessageAndEncodesPath() throws Exception {
    try (TestServer s = new TestServer(); VinocClient c = Fixtures.builder(s, new Fixtures.RecordingSleeper()).build()) {
      s.enqueue(Resp.json(200, TIMED_OUT), Resp.json(200, TIMED_OUT), Resp.json(200, msg("MO1", "Tu codigo es 481516")));
      String code = c.numbersWait().waitForCode("AC1", "+5215533333333", NumbersWait.Options.create().since("MO0"));
      assertEquals("481516", code);
      assertEquals(3, s.requests().size());
      TestServer.Req r = s.requests().get(0);
      assertEquals("/api/v1/companies/AC1/numbers/%2B5215533333333/messages:wait", r.path);
      assertEquals("MO0", r.query("since"));
      assertEquals("25", r.query("timeout"));
    }
  }

  @Test
  void matchFilterContinuesFromRejectedMessageId() throws Exception {
    try (TestServer s = new TestServer(); VinocClient c = Fixtures.builder(s, new Fixtures.RecordingSleeper()).build()) {
      s.enqueue(Resp.json(200, msg("MO1", "promo")), Resp.json(200, msg("MO2", "promo again")), Resp.json(200, msg("MO3", "Code 7777")));
      com.google.gson.JsonObject m =
          c.numbersWait().waitForMessage("AC1", "PN1", NumbersWait.Options.create().matchRegex("Code \\d+"));
      assertEquals("MO3", m.get("id").getAsString());
      assertEquals(null, s.requests().get(0).query("since"));
      assertEquals("MO1", s.requests().get(1).query("since"));
      assertEquals("MO2", s.requests().get(2).query("since"));
    }
  }

  @Test
  void otpCandidatesWinOverBodyRegex() throws Exception {
    try (TestServer s = new TestServer(); VinocClient c = Fixtures.builder(s, new Fixtures.RecordingSleeper()).build()) {
      s.enqueue(Resp.json(200, "{\"timed_out\":false,\"data\":{\"id\":\"MO1\",\"body\":\"ref 99999 code 123456\",\"otp_candidates\":[\"123456\"]}}"));
      assertEquals("123456", c.numbersWait().waitForCode("AC1", "PN1", null));
    }
  }

  @Test
  void overallTimeoutRaisesAndPollLengthShrinksToRemaining() throws Exception {
    try (TestServer s = new TestServer(); VinocClient c = Fixtures.builder(s, new Fixtures.RecordingSleeper()).build()) {
      s.enqueue(Resp.json(200, TIMED_OUT), Resp.json(200, TIMED_OUT), Resp.json(200, TIMED_OUT), Resp.json(200, TIMED_OUT));
      // Fake clock: every request served so far "took" 25 s.
      NumbersWait w = new NumbersWait(c.raw(), () -> s.requests().size() * 25_000L);
      assertThrows(
          VinocTimeoutException.class,
          () -> w.waitForMessage("AC1", "PN1", NumbersWait.Options.create().timeout(Duration.ofSeconds(60))));
      assertEquals(3, s.requests().size());
      assertEquals("25", s.requests().get(0).query("timeout"));
      assertEquals("25", s.requests().get(1).query("timeout"));
      assertEquals("10", s.requests().get(2).query("timeout"), "last poll asks only for the remaining 10 s");
    }
  }

  @Test
  void httpTimeoutExceedsPollTimeout() throws Exception {
    // A response that takes longer than the default 30 s client timeout is not needed: assert the request is allowed 35 s by
    // answering after 1.2 s with a client whose normal timeout is 300 ms.
    try (TestServer s = new TestServer();
        VinocClient c = Fixtures.builder(s, new Fixtures.RecordingSleeper()).timeout(Duration.ofMillis(300)).maxRetries(0).build()) {
      s.enqueue(Resp.json(200, msg("MO1", "Code 1234")).delay(1200));
      assertEquals("1234", c.numbersWait().waitForCode("AC1", "PN1", null));
    }
  }

  @Test
  void cancelledAbortsTheWait() throws Exception {
    try (TestServer s = new TestServer(); VinocClient c = Fixtures.builder(s, new Fixtures.RecordingSleeper()).build()) {
      assertThrows(
          mx.vinoc.omni.errors.VinocException.class,
          () -> c.numbersWait().waitForMessage("AC1", "PN1", NumbersWait.Options.create().cancelled(() -> true)));
      assertEquals(0, s.requests().size());
    }
  }
}
