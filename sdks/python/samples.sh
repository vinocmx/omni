#!/bin/sh
# Runs INSIDE python:3.13-slim-bookworm with cwd=/build/python (sdks/scripts/sdks.sh samples python).
set -eu
python -m venv /tmp/venv
. /tmp/venv/bin/activate
pip install --quiet --disable-pip-version-check -e .
python examples/flows.py
