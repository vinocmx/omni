#!/bin/sh
# Runs INSIDE python:3.13-slim-bookworm with cwd=/build/python (sdks/scripts/sdks.sh test python).
set -eu
python -m venv /tmp/venv
. /tmp/venv/bin/activate
pip install --quiet --disable-pip-version-check -e ".[test]"
python -m pytest -q
for f in examples/*.py; do
  python -m py_compile "$f"
done
python -c "import vinoc_omni, pathlib; v = pathlib.Path('../VERSION').read_text().strip(); assert vinoc_omni.__version__ == v, (vinoc_omni.__version__, v)"
echo "python sdk: ok"
