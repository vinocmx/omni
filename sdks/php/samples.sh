#!/bin/sh
# Runs inside composer:2 with cwd=/build/php (sdks/scripts/sdks.sh samples php).
set -eu
composer install --no-interaction --no-progress --prefer-dist --quiet
php examples/flows.php
