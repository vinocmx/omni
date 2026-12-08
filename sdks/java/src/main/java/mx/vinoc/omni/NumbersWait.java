package mx.vinoc.omni;

import com.google.gson.JsonArray;
import com.google.gson.JsonElement;
import com.google.gson.JsonObject;
import java.net.URLEncoder;
import java.nio.charset.StandardCharsets;
import java.time.Duration;
import java.util.function.BooleanSupplier;
import java.util.function.LongSupplier;
import java.util.function.Predicate;
import java.util.regex.Matcher;
import java.util.regex.Pattern;
import mx.vinoc.omni.errors.VinocException;
import mx.vinoc.omni.errors.VinocTimeoutException;

/**
 * Long-poll helper over {@code GET /companies/{ac}/numbers/{pn}/messages:wait} (the OTP flow), written on top of
 * {@link RawClient} so it works before and after the endpoint shows up in the generated code.
 *
 * <p>Each request asks for {@code min(pollTimeout, remaining)} seconds; on {@code timed_out} it polls again until the overall
 * {@code timeout} elapses and then throws {@link VinocTimeoutException} (this SDK throws instead of returning null).
 * When {@code match} rejects a message the helper continues from that message's id so nothing is skipped or seen twice.
 */
public final class NumbersWait {
  /** Default overall wait. */
  public static final Duration DEFAULT_TIMEOUT = Duration.ofSeconds(120);
  /** Default single long-poll request length (the API allows 1 to 30 s). */
  public static final Duration DEFAULT_POLL_TIMEOUT = Duration.ofSeconds(25);
  /** Default OTP pattern for {@link #waitForCode}. */
  public static final Pattern DEFAULT_CODE_PATTERN = Pattern.compile("\\d{4,8}");

  private final RawClient raw;
  private final LongSupplier nowMillis;

  NumbersWait(RawClient raw) {
    this(raw, System::currentTimeMillis);
  }

  NumbersWait(RawClient raw, LongSupplier nowMillis) {
    this.raw = raw;
    this.nowMillis = nowMillis;
  }

  /** Options for {@link #waitForMessage}. */
  public static final class Options {
    private String since;
    private Duration timeout = DEFAULT_TIMEOUT;
    private Duration pollTimeout = DEFAULT_POLL_TIMEOUT;
    private Predicate<JsonObject> match;
    private BooleanSupplier cancelled;

    public static Options create() {
      return new Options();
    }

    /** Start after this inbound message id or RFC 3339 instant. */
    public Options since(String since) {
      this.since = since;
      return this;
    }

    public Options timeout(Duration timeout) {
      this.timeout = timeout;
      return this;
    }

    public Options pollTimeout(Duration pollTimeout) {
      this.pollTimeout = pollTimeout;
      return this;
    }

    /** Accept only messages for which the predicate is true. */
    public Options match(Predicate<JsonObject> match) {
      this.match = match;
      return this;
    }

    /** Accept only messages whose {@code body} contains a match of the regex. */
    public Options matchRegex(String regex) {
      Pattern p = Pattern.compile(regex);
      this.match = m -> bodyOf(m) != null && p.matcher(bodyOf(m)).find();
      return this;
    }

    /** Polled between requests; return true to abort with a {@link VinocException}. */
    public Options cancelled(BooleanSupplier cancelled) {
      this.cancelled = cancelled;
      return this;
    }
  }

  /** Waits for the next inbound message on number {@code pn} of company {@code ac}; returns the decoded message. */
  public JsonObject waitForMessage(String ac, String pn, Options options) {
    Options o = options == null ? Options.create() : options;
    long deadline = nowMillis.getAsLong() + o.timeout.toMillis();
    String since = o.since;
    String path = "/companies/" + enc(ac) + "/numbers/" + enc(pn) + "/messages:wait";
    while (true) {
      if (Thread.currentThread().isInterrupted() || (o.cancelled != null && o.cancelled.getAsBoolean())) {
        throw new VinocException("wait cancelled");
      }
      long remainingMs = deadline - nowMillis.getAsLong();
      if (remainingMs <= 0) {
        throw new VinocTimeoutException("no matching message within " + o.timeout.getSeconds() + " s");
      }
      long remainingSec = (remainingMs + 999) / 1000;
      long ask = Math.max(1, Math.min(30, Math.min(o.pollTimeout.getSeconds(), remainingSec)));
      RawRequest req =
          RawRequest.create()
              .query("timeout", ask)
              .query("since", since)
              .timeout(Duration.ofSeconds(ask).plusSeconds(10));
      JsonElement resp = raw.request("GET", path, req);
      if (!resp.isJsonObject()) {
        throw new VinocException("unexpected long-poll answer: not a JSON object");
      }
      JsonObject obj = resp.getAsJsonObject();
      boolean timedOut = obj.has("timed_out") && obj.get("timed_out").isJsonPrimitive() && obj.get("timed_out").getAsBoolean();
      JsonElement data = obj.get("data");
      if (timedOut || data == null || !data.isJsonObject()) {
        continue;
      }
      JsonObject msg = data.getAsJsonObject();
      if (o.match == null || o.match.test(msg)) {
        return msg;
      }
      String id = idOf(msg);
      if (id != null) {
        since = id;
      }
    }
  }

  /**
   * Waits for a message and returns the OTP: the first {@code otp_candidates} entry, else the first match of
   * {@code pattern} (default {@code \d{4,8}}) in {@code body}. Messages without a code are skipped.
   */
  public String waitForCode(String ac, String pn, Options options, Pattern pattern) {
    Pattern p = pattern == null ? DEFAULT_CODE_PATTERN : pattern;
    Options o = options == null ? Options.create() : options;
    final Predicate<JsonObject> user = o.match;
    final Predicate<JsonObject> hasCode = m -> extractCode(m, p) != null;
    o.match = user == null ? hasCode : m -> user.test(m) && hasCode.test(m);
    return extractCode(waitForMessage(ac, pn, o), p);
  }

  public String waitForCode(String ac, String pn, Options options) {
    return waitForCode(ac, pn, options, null);
  }

  static String extractCode(JsonObject msg, Pattern p) {
    JsonElement c = msg.get("otp_candidates");
    if (c != null && c.isJsonArray()) {
      JsonArray a = c.getAsJsonArray();
      if (a.size() > 0 && a.get(0).isJsonPrimitive()) {
        return a.get(0).getAsString();
      }
    }
    String body = bodyOf(msg);
    if (body != null) {
      Matcher m = p.matcher(body);
      if (m.find()) {
        return m.group();
      }
    }
    return null;
  }

  private static String bodyOf(JsonObject m) {
    JsonElement b = m.get("body");
    return b != null && b.isJsonPrimitive() ? b.getAsString() : null;
  }

  private static String idOf(JsonObject m) {
    for (String k : new String[] {"id", "message_id"}) {
      JsonElement e = m.get(k);
      if (e != null && e.isJsonPrimitive()) {
        return e.getAsString();
      }
    }
    return null;
  }

  private static String enc(String s) {
    return URLEncoder.encode(s, StandardCharsets.UTF_8).replace("+", "%20");
  }
}
