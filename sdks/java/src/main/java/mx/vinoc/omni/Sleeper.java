package mx.vinoc.omni;

/** Injectable sleep function (tests replace it so retries run instantly). */
@FunctionalInterface
public interface Sleeper {
  void sleep(long millis) throws InterruptedException;

  /** {@link Thread#sleep(long)}. */
  Sleeper SYSTEM = Thread::sleep;
}
