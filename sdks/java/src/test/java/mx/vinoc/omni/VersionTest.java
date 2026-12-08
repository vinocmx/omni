package mx.vinoc.omni;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertFalse;
import static org.junit.jupiter.api.Assertions.assertTrue;

import java.util.HashSet;
import java.util.Set;
import org.junit.jupiter.api.Test;

class VersionTest {
  @Test
  void versionEqualsSdksVersionFile() throws Exception {
    assertEquals(Fixtures.readVersionFile(), Version.VERSION);
    assertEquals("vinoc-omni-java/" + Fixtures.readVersionFile(), Version.USER_AGENT);
  }

  @Test
  void generatedConfigurationVersionTracksTheSpec() throws Exception {
    String sdk = Fixtures.readVersionFile();
    String majorMinor = sdk.substring(0, sdk.lastIndexOf('.'));
    assertTrue(mx.vinoc.omni.generated.Configuration.VERSION.startsWith(majorMinor));
  }

  @Test
  void idempotencyKeys() {
    Set<String> seen = new HashSet<>();
    for (int i = 0; i < 100; i++) {
      String k = Idempotency.newKey();
      assertTrue(Idempotency.isValid(k));
      assertTrue(k.matches("[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}"));
      seen.add(k);
    }
    assertEquals(100, seen.size());
    assertFalse(Idempotency.isValid("short"));
    assertFalse(Idempotency.isValid("has space in it"));
    assertFalse(Idempotency.isValid(null));
    assertTrue(Idempotency.isValid("ok-key_1.2:3"));
  }
}
