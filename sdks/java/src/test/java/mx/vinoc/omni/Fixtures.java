package mx.vinoc.omni;

import com.google.gson.JsonElement;
import com.google.gson.JsonParser;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.Paths;
import java.util.ArrayList;
import java.util.List;
import java.util.Random;

/** Shared test plumbing: conformance files, a client with instant sleeps. Fake credentials only. */
final class Fixtures {
  static final String SID = "SKTESTFAKE0001";
  static final String SECRET = "fake-secret-not-real-9f8e7d";
  static final String AC = "AC3F9D1B6E0A4C2";

  private Fixtures() {}

  /** cwd is /build/java inside the container (the whole sdks/ tree is copied); also works from sdks/java. */
  static JsonElement conformance(String file) throws IOException {
    Path p = Paths.get("../conformance", file);
    return JsonParser.parseString(new String(Files.readAllBytes(p), StandardCharsets.UTF_8));
  }

  static String readVersionFile() throws IOException {
    return new String(Files.readAllBytes(Paths.get("../VERSION")), StandardCharsets.UTF_8).trim();
  }

  /** Records requested sleeps instead of sleeping. */
  static final class RecordingSleeper implements Sleeper {
    final List<Long> sleeps = new ArrayList<>();

    @Override
    public void sleep(long millis) {
      sleeps.add(millis);
    }
  }

  /** Jitter source returning a constant fraction. */
  static final class FixedRandom extends Random {
    private static final long serialVersionUID = 1L;
    private final double v;

    FixedRandom(double v) {
      this.v = v;
    }

    @Override
    public double nextDouble() {
      return v;
    }
  }

  static VinocClient.Builder builder(TestServer s, RecordingSleeper sl) {
    return VinocClient.builder()
        .apiKey(SID, SECRET)
        .baseUrl(s.baseUrl())
        .sleeper(sl)
        .random(new FixedRandom(0.5));
  }
}
