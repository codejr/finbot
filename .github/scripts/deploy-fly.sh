#!/usr/bin/env bash
set -euo pipefail

# A slower build or a rerun must not replace a newer release.
head_sha=$(git ls-remote --exit-code origin "$GITHUB_REF" | cut -f1)
if [[ "$head_sha" != "$GITHUB_SHA" ]]; then
  echo "::notice::Skipping a superseded commit. The branch has moved on."
  exit 0
fi

: "${FLY_APP_NAME:?Set the FLY_APP_NAME variable in the GitHub Prod environment}"
: "${FLY_API_TOKEN:?Set the FLY_API_TOKEN secret in the GitHub Prod environment}"

# Only the bot needs the Discord token. Check its name on Fly before provisioning.
secret_names=$(flyctl secrets list --app "$FLY_APP_NAME" --json | jq -r '.[].name')
if ! grep -Fxq discord__token <<< "$secret_names"; then
  echo "::error::Stage discord__token in Fly secrets before deploying. See docs/fly.md."
  exit 1
fi

count=$(flyctl machine list --app "$FLY_APP_NAME" --json | jq -r 'length')
options=(--ha=false)
case "$count" in
  0) ;; # First deploy creates the Machine and volume defined in fly.toml.
  1) options+=(--update-only) ;;
  *) echo "::error::Expected at most one Finbot Machine. Check fly status before retrying."
     exit 1 ;;
esac

image="registry.fly.io/$FLY_APP_NAME:git-$GITHUB_SHA-$GITHUB_RUN_ID-$GITHUB_RUN_ATTEMPT"
docker tag "finbot:$GITHUB_SHA" "$image"
flyctl auth docker
docker push "$image"
flyctl deploy --app "$FLY_APP_NAME" --image "$image" "${options[@]}"
