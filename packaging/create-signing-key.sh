#!/usr/bin/env bash
# Run once, by the repository owner. Creates the key releases are signed with:
# the private half becomes the UPDATE_SIGNING_KEY secret, the public half is written here to be committed.
# Needs openssl and a signed-in gh.
set -euo pipefail

here=$(cd "$(dirname "$0")" && pwd)
public="$here/update-key.pub.pem"
if [[ -e $public ]]; then
  echo "$public already exists. Replacing the key would strand installed copies, so nothing was done." >&2
  exit 1
fi

backup="$HOME/wallpaper-switcher-signing-key.pem"
if [[ -e $backup ]]; then
  echo "$backup already exists. Move it away first." >&2
  exit 1
fi

umask 077
openssl ecparam -name prime256v1 -genkey -noout -out "$backup"
(cd "$here/.." && gh secret set UPDATE_SIGNING_KEY --env release < "$backup")
openssl ec -in "$backup" -pubout -out "$public"
chmod 644 "$public"

echo
echo "Secret set. Public key written to packaging/update-key.pub.pem."
echo "Move $backup to a password manager and delete the file."
echo "If it is lost, installed copies can't verify later releases."
