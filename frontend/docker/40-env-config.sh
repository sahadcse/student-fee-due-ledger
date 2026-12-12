#!/bin/sh
set -eu

API_URL="${VITE_API_BASE_URL:-http://localhost:8080}"
ESCAPED_URL=$(printf '%s' "$API_URL" | sed 's/\\/\\\\/g; s/"/\\"/g')

cat <<EOF > /usr/share/nginx/html/env-config.js
window.__LEDGER_CONFIG__ = {
  VITE_API_BASE_URL: "${ESCAPED_URL}"
};
EOF
