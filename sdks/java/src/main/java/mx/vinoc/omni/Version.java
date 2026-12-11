package mx.vinoc.omni;

/** SDK version; kept equal to {@code sdks/VERSION} (a unit test asserts it). */
public final class Version {
  /** SemVer of this SDK. */
  public static final String VERSION = "1.4.0";
  /** The User-Agent product token: {@code vinoc-omni-java/<version>}. */
  public static final String USER_AGENT = "vinoc-omni-java/" + VERSION;

  private Version() {}
}
