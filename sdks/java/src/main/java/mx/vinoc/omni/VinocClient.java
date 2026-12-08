package mx.vinoc.omni;

import java.nio.charset.StandardCharsets;
import java.time.Clock;
import java.time.Duration;
import java.util.Base64;
import java.util.Map;
import java.util.Random;
import java.util.concurrent.ConcurrentHashMap;
import java.util.concurrent.TimeUnit;
import java.util.function.Consumer;
import mx.vinoc.omni.generated.ApiClient;
import mx.vinoc.omni.generated.api.CallsApi;
import mx.vinoc.omni.generated.api.FlowsApi;
import mx.vinoc.omni.generated.api.LookupsApi;
import mx.vinoc.omni.generated.api.MessagesApi;
import mx.vinoc.omni.generated.api.NumbersApi;
import mx.vinoc.omni.generated.api.OmniClaveApi;
import mx.vinoc.omni.generated.api.OmniVeloApi;
import mx.vinoc.omni.generated.api.ShortLinksApi;
import okhttp3.OkHttpClient;

/**
 * Entry point of the SDK. Every generated {@code *Api} class is reachable through {@link #api(Class)} with no hand-written
 * code per operation, so a regenerated spec needs no edits here.
 *
 * <pre>{@code
 * VinocClient client = VinocClient.builder().apiKey("SK123", "secret").build();
 * client.messages().messagesSend(ac, new SendMessageBody().to("+5215512345678").body("Hola"), null);
 * }</pre>
 *
 * Failures are unchecked {@link mx.vinoc.omni.errors.VinocException}s. The client is thread-safe; share one instance.
 */
public final class VinocClient implements AutoCloseable {
  /** Default base URL (the spec's {@code servers[0].url}). */
  public static final String DEFAULT_BASE_URL = "https://omni.vinoc.mx/api/v1";

  private final String baseUrl;
  private final String companyId;
  private final String authKind;
  private final int maxRetries;
  private final Duration timeout;
  private final OkHttpClient http;
  private final ApiClient apiClient;
  private final RawClient raw;
  private final Map<Class<?>, Object> apis = new ConcurrentHashMap<>();

  private VinocClient(Builder b, Map<String, String> env) {
    String sid = b.sid;
    String secret = b.secret;
    String bearer = b.bearer;
    if (bearer != null && (sid != null || secret != null)) {
      throw new IllegalArgumentException("pass either apiKey(sid, secret) or bearerToken(token), not both");
    }
    if (bearer == null && sid == null) {
      sid = env.get("VINOC_KEY_SID");
      secret = env.get("VINOC_KEY_SECRET");
    }
    String authorization;
    if (bearer != null) {
      authorization = "Bearer " + bearer;
      authKind = "bearer";
    } else if (sid != null && secret != null && !sid.isEmpty()) {
      authorization =
          "Basic " + Base64.getEncoder().encodeToString((sid + ":" + secret).getBytes(StandardCharsets.UTF_8));
      authKind = "basic";
    } else {
      throw new IllegalStateException(
          "no credentials: call apiKey(sid, secret) or bearerToken(token), or set VINOC_KEY_SID and VINOC_KEY_SECRET");
    }
    String url = b.baseUrl != null ? b.baseUrl : env.getOrDefault("VINOC_BASE_URL", DEFAULT_BASE_URL);
    while (url.endsWith("/")) {
      url = url.substring(0, url.length() - 1);
    }
    this.baseUrl = url;
    this.companyId = b.companyId != null ? b.companyId : env.get("VINOC_COMPANY_ID");
    this.maxRetries = b.maxRetries;
    this.timeout = b.timeout;

    String ua = Version.USER_AGENT + (b.userAgentSuffix == null || b.userAgentSuffix.isEmpty() ? "" : " " + b.userAgentSuffix);
    RetryInterceptor retry =
        new RetryInterceptor(
            authorization,
            ua,
            b.maxRetries,
            b.maxRetryDelay.toMillis(),
            b.autoIdempotencyKey,
            b.sleeper,
            b.random,
            b.clock,
            b.logger);
    OkHttpClient.Builder hb = (b.httpClient != null ? b.httpClient.newBuilder() : new OkHttpClient.Builder());
    // Timeouts apply to each attempt; callTimeout stays unset so retries (and Retry-After waits) are not cut short.
    hb.connectTimeout(b.connectTimeout.toMillis(), TimeUnit.MILLISECONDS)
        .readTimeout(b.timeout.toMillis(), TimeUnit.MILLISECONDS)
        .writeTimeout(b.timeout.toMillis(), TimeUnit.MILLISECONDS)
        .callTimeout(0, TimeUnit.MILLISECONDS)
        .followRedirects(true)
        .addInterceptor(retry);
    this.http = hb.build();
    this.apiClient = new ApiClient(http);
    this.apiClient.setBasePath(this.baseUrl);
    this.apiClient.setUserAgent(ua);
    this.raw = new RawClient(http, this.baseUrl);
  }

  public static Builder builder() {
    return new Builder();
  }

  /** The generated API class for any tag, e.g. {@code client.api(CampaignsApi.class)}. Cached per client. */
  public <T> T api(Class<T> apiClass) {
    Object cached = apis.computeIfAbsent(apiClass, c -> create(apiClass));
    return apiClass.cast(cached);
  }

  /**
   * The generated API class by tag name, e.g. {@code client.api("Messages")} for {@code MessagesApi} (lookup is
   * reflective, so it keeps working after a regeneration adds or renames tags).
   */
  public Object api(String tag) {
    String name = tag.endsWith("Api") ? tag : tag + "Api";
    try {
      return api(Class.forName("mx.vinoc.omni.generated.api." + name));
    } catch (ClassNotFoundException e) {
      throw new IllegalArgumentException("no generated API for tag '" + tag + "'", e);
    }
  }

  private <T> T create(Class<T> apiClass) {
    try {
      return apiClass.getConstructor(ApiClient.class).newInstance(apiClient);
    } catch (ReflectiveOperationException e) {
      throw new IllegalArgumentException(apiClass.getName() + " is not a generated API class", e);
    }
  }

  public MessagesApi messages() {
    return api(MessagesApi.class);
  }

  public NumbersApi numbers() {
    return api(NumbersApi.class);
  }

  public LookupsApi lookups() {
    return api(LookupsApi.class);
  }

  public CallsApi calls() {
    return api(CallsApi.class);
  }

  public FlowsApi flows() {
    return api(FlowsApi.class);
  }

  /** Omni Clave: verification (OTP), its settings, templates and stats. */
  public OmniClaveApi clave() {
    return api(OmniClaveApi.class);
  }

  /** Omni Velo: number masking (services, numbers, sessions, interactions). */
  public OmniVeloApi masking() {
    return api(OmniVeloApi.class);
  }

  public ShortLinksApi shortLinks() {
    return api(ShortLinksApi.class);
  }

  /** Long-poll helpers for the OTP flow. */
  public NumbersWait numbersWait() {
    return new NumbersWait(raw);
  }

  /** Generic request through the same transport; the escape hatch for endpoints newer than the SDK. */
  public RawClient raw() {
    return raw;
  }

  /** The configured generated {@link ApiClient} (already wired to the SDK transport). */
  public ApiClient apiClient() {
    return apiClient;
  }

  public OkHttpClient httpClient() {
    return http;
  }

  public String baseUrl() {
    return baseUrl;
  }

  /** {@code VINOC_COMPANY_ID} or the builder value; generated methods still take the company path parameter explicitly. */
  public String companyId() {
    return companyId;
  }

  /** Releases the connection pool and the dispatcher threads. */
  @Override
  public void close() {
    http.dispatcher().executorService().shutdown();
    http.connectionPool().evictAll();
  }

  @Override
  public String toString() {
    return "VinocClient{baseUrl=" + baseUrl + ", auth=" + authKind + "(***), maxRetries=" + maxRetries + ", timeout=" + timeout + "}";
  }

  /** Builder for {@link VinocClient}. */
  public static final class Builder {
    private String sid;
    private String secret;
    private String bearer;
    private String baseUrl;
    private String companyId;
    private String userAgentSuffix;
    private Duration timeout = Duration.ofSeconds(30);
    private Duration connectTimeout = Duration.ofSeconds(10);
    private int maxRetries = 3;
    private Duration maxRetryDelay = Duration.ofSeconds(30);
    private boolean autoIdempotencyKey = true;
    private Consumer<String> logger;
    private OkHttpClient httpClient;
    private Sleeper sleeper = Sleeper.SYSTEM;
    private Random random = new Random();
    private Clock clock = Clock.systemUTC();
    private Map<String, String> environment;

    private Builder() {}

    /** HTTP Basic credentials: key id ({@code SK...}) and secret. */
    public Builder apiKey(String sid, String secret) {
      this.sid = sid;
      this.secret = secret;
      return this;
    }

    /** {@code Authorization: Bearer <token>}. */
    public Builder bearerToken(String token) {
      this.bearer = token;
      return this;
    }

    public Builder baseUrl(String baseUrl) {
      this.baseUrl = baseUrl;
      return this;
    }

    public Builder companyId(String companyId) {
      this.companyId = companyId;
      return this;
    }

    /** Per attempt read/write timeout (default 30 s). */
    public Builder timeout(Duration timeout) {
      this.timeout = timeout;
      return this;
    }

    public Builder connectTimeout(Duration connectTimeout) {
      this.connectTimeout = connectTimeout;
      return this;
    }

    /** Retries after the first attempt (default 3; 0 disables). */
    public Builder maxRetries(int maxRetries) {
      this.maxRetries = maxRetries;
      return this;
    }

    public Builder maxRetryDelay(Duration maxRetryDelay) {
      this.maxRetryDelay = maxRetryDelay;
      return this;
    }

    /** Adds an Idempotency-Key to every POST that has none (default true). */
    public Builder autoIdempotencyKey(boolean enabled) {
      this.autoIdempotencyKey = enabled;
      return this;
    }

    /** Appended to the User-Agent: {@code vinoc-omni-java/1.3.0 MyApp/1.2}. */
    public Builder userAgentSuffix(String suffix) {
      this.userAgentSuffix = suffix;
      return this;
    }

    /** Debug hook receiving one line per attempt (method, path, outcome). Never receives credentials, headers or bodies. */
    public Builder logger(Consumer<String> logger) {
      this.logger = logger;
      return this;
    }

    /** Base OkHttp client to derive from (proxy, TLS, extra interceptors); the SDK adds its own on top. */
    public Builder httpClient(OkHttpClient httpClient) {
      this.httpClient = httpClient;
      return this;
    }

    /** Injectable sleep (tests). */
    public Builder sleeper(Sleeper sleeper) {
      this.sleeper = sleeper;
      return this;
    }

    /** Injectable jitter source (tests). */
    public Builder random(Random random) {
      this.random = random;
      return this;
    }

    /** Injectable clock for {@code Retry-After} HTTP dates (tests). */
    public Builder clock(Clock clock) {
      this.clock = clock;
      return this;
    }

    /** Replaces {@code System.getenv()} for the {@code VINOC_*} fallbacks (tests). */
    public Builder environment(Map<String, String> environment) {
      this.environment = environment;
      return this;
    }

    public VinocClient build() {
      return new VinocClient(this, environment != null ? environment : System.getenv());
    }

    @Override
    public String toString() {
      return "VinocClient.Builder{credentials=***}";
    }
  }
}
