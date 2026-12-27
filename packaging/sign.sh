#!/usr/bin/env bash
# Signs a release's checksum list: sign.sh <file>, with the private key in UPDATE_SIGNING_KEY.
# Fails unless the signature matches the public key the app is built with.
set -euo pipefail

file=$1
public="$(cd "$(dirname "$0")" && pwd)/update-key.pub.pem"
if [[ -z ${UPDATE_SIGNING_KEY:-} ]]; then
  echo "The UPDATE_SIGNING_KEY secret is missing. Run packaging/create-signing-key.sh." >&2
  exit 1
fi
if [[ ! -f $public ]]; then
  echo "packaging/update-key.pub.pem is missing from this commit." >&2
  exit 1
fi

key=$(mktemp)
trap 'rm -f "$key"' EXIT
printf '%s\n' "$UPDATE_SIGNING_KEY" > "$key"
openssl dgst -sha256 -sign "$key" -out "$file.sig" "$file"
openssl dgst -sha256 -verify "$public" -signature "$file.sig" "$file"
