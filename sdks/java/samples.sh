#!/bin/sh
# Runs inside maven:3.9-eclipse-temurin-21 with cwd=/build/java (sdks/scripts/sdks.sh samples java). The examples are a test source root.
set -eu
cd "$(dirname "$0")"
mvn -B -ntp -q -DskipTests test-compile dependency:build-classpath -Dmdep.includeScope=test -Dmdep.outputFile=/tmp/cp.txt
java -cp "target/classes:target/test-classes:$(cat /tmp/cp.txt)" Flows
