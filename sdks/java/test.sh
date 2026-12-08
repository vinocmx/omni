#!/bin/sh
# Runs inside maven:3.9-eclipse-temurin-21 with cwd /build/java (the whole sdks/ tree is copied to /build).
# Hand-written layer: unit tests against an in-process JDK HTTP server, plus the examples/ sources compiled as a test root.
set -eu
cd "$(dirname "$0")"

# The package manifest, the Version constant and sdks/VERSION must agree.
want=$(tr -d ' \n' < ../VERSION)
pom=$(sed -n 's|^  <version>\(.*\)</version>$|\1|p' pom.xml | head -n 1)
const=$(sed -n 's|.*VERSION = "\(.*\)";|\1|p' src/main/java/mx/vinoc/omni/Version.java | head -n 1)
if [ "$pom" != "$want" ] || [ "$const" != "$want" ]; then
  echo "java: version mismatch: sdks/VERSION=$want pom.xml=$pom Version.java=$const" >&2
  exit 1
fi

if mvn -B -ntp -Dstyle.color=never verify > /tmp/mvn.log 2>&1; then
  status=0
else
  status=$?
  tail -n 120 /tmp/mvn.log >&2
fi

tests=0; failed=0; skipped=0
for f in target/surefire-reports/*.txt; do
  [ -f "$f" ] || continue
  line=$(sed -n 's/^Tests run: \([0-9]*\), Failures: \([0-9]*\), Errors: \([0-9]*\), Skipped: \([0-9]*\).*/\1 \2 \3 \4/p' "$f" | head -n 1)
  set -- $line
  tests=$((tests + ${1:-0})); failed=$((failed + ${2:-0} + ${3:-0})); skipped=$((skipped + ${4:-0}))
done
if [ "$status" -eq 0 ]; then
  echo "java SDK: $tests tests passed ($skipped skipped), examples compiled, version $want"
else
  echo "java SDK: FAILED ($tests tests, $failed failed/errored)" >&2
fi
exit "$status"
