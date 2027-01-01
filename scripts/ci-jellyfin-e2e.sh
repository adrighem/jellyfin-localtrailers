#!/usr/bin/env bash
set -euo pipefail

if [ "$#" -lt 1 ] || [ ! -f "$1" ]; then
  echo "Usage: $0 <path-to-Jellyfin.Plugin.LocalTrailers.dll>" >&2
  exit 1
fi

PLUGIN_DLL="$1"
REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
# Version written to meta.json; must equal the assembly version stamped at
# build time (ci.yml stamps the build from build.yaml's version), or the
# dashboard-style image URL below 404s because Jellyfin matches it against
# the manifest version (issue #1).
PLUGIN_VERSION="$(sed -n 's/^version:[[:space:]]*"\{0,1\}\([0-9][0-9.]*\)"\{0,1\}[[:space:]]*$/\1/p' "$REPO_ROOT/build.yaml" | head -1)"
if [ -z "$PLUGIN_VERSION" ]; then
  echo "ERROR: Could not read version from build.yaml." >&2
  exit 1
fi
PLUGIN_GUID="e7823ea9-08bc-42ef-9eb4-558469c66827"
PLUGIN_GUID_NODASH="e7823ea908bc42ef9eb4558469c66827"
CONTAINER_NAME="jf-e2e"
BASE_URL="http://127.0.0.1:8096"
WORK_DIR="$(mktemp -d)"
CONFIG_DIR="$WORK_DIR/config"
CACHE_DIR="$WORK_DIR/cache"
MEDIA_DIR="$WORK_DIR/media"

cleanup() {
  local exit_code=$?
  if [ "$exit_code" -ne 0 ]; then
    echo "--- E2E failed (exit $exit_code); dumping container logs ---" >&2
    docker logs "$CONTAINER_NAME" >&2 || true
  fi
  docker rm -f "$CONTAINER_NAME" >/dev/null 2>&1 || true
  rm -rf "$WORK_DIR" >/dev/null 2>&1 || true
  exit "$exit_code"
}
trap cleanup EXIT

# NOTE: Jellyfin's MovieResolver ignores video files whose name matches \bsample\b
# (IsIgnoredRegex in MovieResolver.cs). A name like "Sample Movie (2024).mkv" therefore
# never folder-virtualizes into a Movie item; the file resolves standalone with
# IsInMixedFolder=true, which disables SearchesContainingFolderForExtras and hence
# extras (trailer) indexing. Fixture names must avoid the word "sample".
mkdir -p \
  "$CONFIG_DIR/plugins/LocalTrailers" \
  "$CACHE_DIR" \
  "$MEDIA_DIR/movies/Showcase Movie (2024)/trailers" \
  "$MEDIA_DIR/movies/Showcase Movie 2 (2025)/trailers" \
  "$MEDIA_DIR/tv/Showcase Series (2024)/Season 1/trailers" \
  "$MEDIA_DIR/tv/Showcase Series (2024)/Season 2/trailers"

generate_mkv() {
  local out="$1"
  ffmpeg -v error -y \
    -f lavfi -i "color=c=black:s=320x240:d=1" \
    -f lavfi -i "anullsrc=r=48000:cl=stereo" \
    -t 1 -c:v libx264 -preset ultrafast -c:a aac -shortest "$out"
}

echo "Generating synthetic MKV fixtures..."
generate_mkv "$MEDIA_DIR/movies/Showcase Movie (2024)/Showcase Movie (2024).mkv"
generate_mkv "$MEDIA_DIR/movies/Showcase Movie (2024)/trailers/Trailer.mkv"
generate_mkv "$MEDIA_DIR/movies/Showcase Movie 2 (2025)/Showcase Movie 2 (2025).mkv"
generate_mkv "$MEDIA_DIR/movies/Showcase Movie 2 (2025)/trailers/Trailer.mkv"
generate_mkv "$MEDIA_DIR/tv/Showcase Series (2024)/Season 1/Showcase Series S01E01.mkv"
generate_mkv "$MEDIA_DIR/tv/Showcase Series (2024)/Season 1/trailers/Trailer.mkv"
generate_mkv "$MEDIA_DIR/tv/Showcase Series (2024)/Season 2/Showcase Series S02E01.mkv"
generate_mkv "$MEDIA_DIR/tv/Showcase Series (2024)/Season 2/trailers/Trailer.mkv"

cp "$PLUGIN_DLL" "$CONFIG_DIR/plugins/LocalTrailers/Jellyfin.Plugin.LocalTrailers.dll"
# Same layout as the release zip: dll + meta.json + logo.png (manual install).
python3 "$REPO_ROOT/scripts/generate-manifest.py" \
  --build-yaml "$REPO_ROOT/build.yaml" \
  --version "$PLUGIN_VERSION" \
  --meta-output "$CONFIG_DIR/plugins/LocalTrailers/meta.json"
cp "$REPO_ROOT/assets/logo.png" "$CONFIG_DIR/plugins/LocalTrailers/logo.png"
chmod -R 777 "$WORK_DIR"

echo "Starting Jellyfin container (${JELLYFIN_IMAGE:-jellyfin/jellyfin:12})..."
docker run -d \
  --name "$CONTAINER_NAME" \
  -u "$(id -u):$(id -g)" \
  -p 127.0.0.1:8096:8096 \
  -v "$CONFIG_DIR:/config" \
  -v "$CACHE_DIR:/cache" \
  -v "$MEDIA_DIR:/media" \
  "${JELLYFIN_IMAGE:-jellyfin/jellyfin:12}" >/dev/null

echo "Waiting for Jellyfin health endpoint..."
healthy=false
for _ in $(seq 1 90); do
  if status="$(curl -fsS "$BASE_URL/health" 2>/dev/null || true)" && [ "$status" = "Healthy" ]; then
    healthy=true
    break
  fi
  sleep 1
done

if [ "$healthy" != "true" ]; then
  echo "ERROR: Jellyfin did not become Healthy within 90 seconds." >&2
  exit 1
fi

info_json="$(curl -fsS "$BASE_URL/System/Info/Public")"
jf_version="$(echo "$info_json" | jq -r '.Version // "unknown"')"
echo "Jellyfin version: $jf_version"

echo "Completing startup wizard..."
curl -fsS -X POST "$BASE_URL/Startup/Configuration" \
  -H "Content-Type: application/json" \
  -d '{"UICulture":"en-US","MetadataCountryCode":"US","PreferredMetadataLanguage":"en"}' >/dev/null

curl -fsS "$BASE_URL/Startup/FirstUser" >/dev/null || true

curl -fsS -X POST "$BASE_URL/Startup/User" \
  -H "Content-Type: application/json" \
  -d '{"Name":"admin","Password":"CiTestPassword123!"}' >/dev/null

curl -fsS -X POST "$BASE_URL/Startup/Complete" >/dev/null

echo "Authenticating admin user..."
auth_json="$(curl -fsS -X POST "$BASE_URL/Users/AuthenticateByName" \
  -H "Content-Type: application/json" \
  -H 'Authorization: MediaBrowser Client="CI", Device="Runner", DeviceId="ci-e2e", Version="1.0.0"' \
  -d '{"Username":"admin","Pw":"CiTestPassword123!"}')"

TOKEN="$(echo "$auth_json" | jq -r '.AccessToken')"
USER_ID="$(echo "$auth_json" | jq -r '.User.Id')"

if [ -z "$TOKEN" ] || [ "$TOKEN" = "null" ] || [ -z "$USER_ID" ] || [ "$USER_ID" = "null" ]; then
  echo "ERROR: Failed to parse AccessToken or User.Id from authentication response." >&2
  exit 1
fi

AUTH_ARGS=(-H "Authorization: MediaBrowser Token=\"$TOKEN\"")

echo "Assertion 1: Checking /Plugins for active Local Trailers plugin..."
plugins_json="$(curl -fsS "${AUTH_ARGS[@]}" "$BASE_URL/Plugins")"
plugin_status="$(echo "$plugins_json" | jq -r --arg guid "$PLUGIN_GUID_NODASH" '
  map(select((.Id // "" | ascii_downcase | gsub("-"; "")) == $guid)) | .[0].Status // empty
')"
if [ "$plugin_status" != "Active" ]; then
  echo "ERROR: Expected plugin $PLUGIN_GUID status 'Active', got '${plugin_status:-missing}'." >&2
  echo "$plugins_json" >&2
  exit 1
fi

echo "Assertion 1b: Checking plugin logo (meta.json imagePath)..."
plugin_has_image="$(echo "$plugins_json" | jq -r --arg guid "$PLUGIN_GUID_NODASH" '
  map(select((.Id // "" | ascii_downcase | gsub("-"; "")) == $guid)) | .[0].HasImage // false
')"
if [ "$plugin_has_image" != "true" ]; then
  echo "ERROR: Expected plugin HasImage=true, got '$plugin_has_image'." >&2
  echo "$plugins_json" >&2
  exit 1
fi
# The dashboard builds the image URL from the version /Plugins reports (the
# assembly version), not the meta.json version; a mismatch 404s the plugin
# card image (issue #1), so assert they match and use the API-reported one.
plugin_api_version="$(echo "$plugins_json" | jq -r --arg guid "$PLUGIN_GUID_NODASH" '
  map(select((.Id // "" | ascii_downcase | gsub("-"; "")) == $guid)) | .[0].Version // empty
')"
if [ "$plugin_api_version" != "$PLUGIN_VERSION" ]; then
  echo "ERROR: /Plugins reports assembly version '$plugin_api_version' but meta.json has '$PLUGIN_VERSION'; the dashboard image URL would 404 (issue #1)." >&2
  exit 1
fi
image_type="$(curl -fsS -o "$WORK_DIR/plugin-image" -w "%{content_type}" \
  "$BASE_URL/Plugins/$PLUGIN_GUID/$plugin_api_version/Image")"
if [ "$image_type" != "image/png" ] || ! cmp -s "$WORK_DIR/plugin-image" "$REPO_ROOT/assets/logo.png"; then
  echo "ERROR: Plugin image endpoint did not return assets/logo.png (content type '$image_type')." >&2
  exit 1
fi

echo "Assertion 2: Checking plugin Configuration GET/POST/GET roundtrip..."
cfg_status="$(curl -sS -o "$WORK_DIR/cfg.json" -w "%{http_code}" "${AUTH_ARGS[@]}" "$BASE_URL/Plugins/$PLUGIN_GUID/Configuration")"
if [ "$cfg_status" != "200" ]; then
  echo "ERROR: GET plugin configuration returned HTTP $cfg_status" >&2
  exit 1
fi

updated_cfg="$(jq '.PreferredLanguages = ["nl","en"] | .MaxConcurrency = 2 | .DebugMode = true | .AutoRefreshLibrary = true | .MaxTrailersPerItem = 1 | .TranscodeProfile = "HevcEac3" | .HardwareAcceleration = "None"' "$WORK_DIR/cfg.json")"
post_cfg_status="$(curl -sS -o /dev/null -w "%{http_code}" -X POST \
  "${AUTH_ARGS[@]}" \
  -H "Content-Type: application/json" \
  -d "$updated_cfg" \
  "$BASE_URL/Plugins/$PLUGIN_GUID/Configuration")"
if [ "$post_cfg_status" != "204" ] && [ "$post_cfg_status" != "200" ]; then
  echo "ERROR: POST plugin configuration returned HTTP $post_cfg_status" >&2
  exit 1
fi

reget_cfg="$(curl -fsS "${AUTH_ARGS[@]}" "$BASE_URL/Plugins/$PLUGIN_GUID/Configuration")"
echo "$reget_cfg" | jq -e '
  .PreferredLanguages == ["nl", "en"] and
  .MaxConcurrency == 2 and
  .DebugMode == true
' >/dev/null || {
  echo "ERROR: Plugin configuration roundtrip assertion failed." >&2
  echo "$reget_cfg" >&2
  exit 1
}

echo "Assertion 3: Checking embedded configuration page..."
page_status="$(curl -sS -o "$WORK_DIR/configPage.html" -w "%{http_code}" "${AUTH_ARGS[@]}" "$BASE_URL/web/ConfigurationPage?name=Local%20Trailers")"
if [ "$page_status" != "200" ]; then
  echo "ERROR: GET /web/ConfigurationPage returned HTTP $page_status" >&2
  exit 1
fi
if ! grep -q "LocalTrailersConfigPage" "$WORK_DIR/configPage.html"; then
  echo "ERROR: Configuration page does not contain LocalTrailersConfigPage." >&2
  exit 1
fi

echo "Assertion 4: Checking /LocalTrailers/Errors auth and response..."
unauth_status="$(curl -sS -o /dev/null -w "%{http_code}" "$BASE_URL/LocalTrailers/Errors")"
if [ "$unauth_status" != "401" ] && [ "$unauth_status" != "403" ]; then
  echo "ERROR: Unauthenticated GET /LocalTrailers/Errors returned HTTP $unauth_status (expected 401 or 403)." >&2
  exit 1
fi

errors_status="$(curl -sS -o "$WORK_DIR/errors.json" -w "%{http_code}" "${AUTH_ARGS[@]}" "$BASE_URL/LocalTrailers/Errors")"
if [ "$errors_status" != "200" ]; then
  echo "ERROR: Authenticated GET /LocalTrailers/Errors returned HTTP $errors_status" >&2
  exit 1
fi
jq -e '. == []' "$WORK_DIR/errors.json" >/dev/null || {
  echo "ERROR: Expected /LocalTrailers/Errors to return [], got:" >&2
  cat "$WORK_DIR/errors.json" >&2
  exit 1
}

echo "Assertion 5: Checking /ScheduledTasks for LocalTrailersDownloadMissing..."
tasks_json="$(curl -fsS "${AUTH_ARGS[@]}" "$BASE_URL/ScheduledTasks")"
echo "$tasks_json" | jq -e 'any(.[]; .Key == "LocalTrailersDownloadMissing")' >/dev/null || {
  echo "ERROR: ScheduledTask LocalTrailersDownloadMissing not found." >&2
  exit 1
}

echo "Assertion 5b: Checking new-item trigger hosted service started (issue #12 wiring)..."
if ! docker exec "$CONTAINER_NAME" grep -rq "new-item trigger subscribed to library item events" /config/log/ 2>/dev/null; then
  echo "ERROR: Container logs do not contain the new-item trigger startup line; the hosted service did not start." >&2
  exit 1
fi

echo "Assertion 6: Adding virtual libraries and verifying local trailer indexing..."
curl -fsS -X POST "$BASE_URL/Library/VirtualFolders?name=Movies&collectionType=movies&paths=%2Fmedia%2Fmovies&refreshLibrary=false" \
  "${AUTH_ARGS[@]}" \
  -H "Content-Type: application/json" \
  -d '{}' >/dev/null

curl -fsS -X POST "$BASE_URL/Library/VirtualFolders?name=Shows&collectionType=tvshows&paths=%2Fmedia%2Ftv&refreshLibrary=false" \
  "${AUTH_ARGS[@]}" \
  -H "Content-Type: application/json" \
  -d '{}' >/dev/null

curl -fsS -X POST "${AUTH_ARGS[@]}" "$BASE_URL/Library/Refresh" >/dev/null

MOVIE_ID=""
movie_trailer_count=0
for _ in $(seq 1 60); do
  items_json="$(curl -fsS "${AUTH_ARGS[@]}" "$BASE_URL/Users/$USER_ID/Items?Recursive=true&IncludeItemTypes=Movie")"
  MOVIE_ID="$(echo "$items_json" | jq -r '.Items[] | select(.Name == "Showcase Movie (2024)" or .Name == "Showcase Movie") | .Id' | head -n 1)"
  if [ -n "$MOVIE_ID" ]; then
    movie_trailers_json="$(curl -fsS "${AUTH_ARGS[@]}" "$BASE_URL/Users/$USER_ID/Items/$MOVIE_ID/LocalTrailers")"
    movie_trailer_count="$(echo "$movie_trailers_json" | jq 'length')"
    if [ "$movie_trailer_count" -ge 1 ]; then
      break
    fi
  fi
  sleep 1
done

if [ -z "$MOVIE_ID" ]; then
  echo "ERROR: Showcase Movie (2024) did not appear in library within 60 seconds." >&2
  exit 1
fi

if [ "$movie_trailer_count" -lt 1 ]; then
  echo "No local trailers after first scan; retrying with a second library refresh..." >&2
  curl -fsS -X POST "${AUTH_ARGS[@]}" "$BASE_URL/Library/Refresh" >/dev/null || true
  sleep 10
  for _ in $(seq 1 30); do
    movie_trailers_json="$(curl -fsS "${AUTH_ARGS[@]}" "$BASE_URL/Users/$USER_ID/Items/$MOVIE_ID/LocalTrailers")"
    movie_trailer_count="$(echo "$movie_trailers_json" | jq 'length')"
    if [ "$movie_trailer_count" -ge 1 ]; then
      break
    fi
    sleep 1
  done
fi

echo "Movie local trailers count: $movie_trailer_count"
if [ "$movie_trailer_count" -lt 1 ]; then
  echo "ERROR: Expected at least 1 local trailer for Showcase Movie (2024), got $movie_trailer_count." >&2
  echo "--- Movie DTO ---" >&2
  curl -fsS "${AUTH_ARGS[@]}" "$BASE_URL/Users/$USER_ID/Items/$MOVIE_ID" >&2 || true
  echo >&2
  echo "--- Full library item dump ---" >&2
  curl -fsS "${AUTH_ARGS[@]}" "$BASE_URL/Users/$USER_ID/Items?Recursive=true&Limit=100" >&2 || true
  echo >&2
  echo "--- Container media tree ---" >&2
  docker exec "$CONTAINER_NAME" ls -laR /media >&2 || true
  echo >&2
  echo "--- Jellyfin library database dump ---" >&2
  docker cp "$CONTAINER_NAME:/config/data" "$WORK_DIR/jfdata" >/dev/null 2>&1 || true
  library_db="$(find "$WORK_DIR/jfdata" -name 'library.db' -type f -print -quit 2>/dev/null || true)"
  if [ -n "$library_db" ]; then
    python3 - "$library_db" >&2 <<'PYEOF' || true
import sqlite3, sys
db = sqlite3.connect(sys.argv[1])
cur = db.cursor()
tables = [r[0] for r in cur.execute("SELECT name FROM sqlite_master WHERE type='table' ORDER BY name")]
print("tables:", ", ".join(tables))
for t in tables:
    cols = [c[1] for c in cur.execute("PRAGMA table_info('%s')" % t)]
    if "Name" in cols and ("ExtraType" in cols or "OwnerId" in cols):
        print("== table %s ==" % t)
        for row in cur.execute("SELECT * FROM '%s'" % t):
            print(dict(zip(cols, row)))
PYEOF
  else
    echo "library.db not found under /config/data" >&2
  fi
  exit 1
fi

# Hard-assert local trailer indexing for the remaining fixture items (second movie
# and both seasons), so a regression in per-item trailer attribution fails the job
# instead of being logged as informational.
assert_local_trailers() {
  local item_type="$1" jq_filter="$2" label="$3"
  local item_id="" count=""
  for _ in $(seq 1 30); do
    item_id="$(curl -fsS "${AUTH_ARGS[@]}" "$BASE_URL/Users/$USER_ID/Items?Recursive=true&IncludeItemTypes=$item_type" \
      | jq -r ".Items[] | select($jq_filter) | .Id" | head -n 1)"
    if [ -n "$item_id" ]; then
      count="$(curl -fsS "${AUTH_ARGS[@]}" "$BASE_URL/Users/$USER_ID/Items/$item_id/LocalTrailers" | jq 'length')"
      if [ -n "$count" ] && [ "$count" -ge 1 ]; then
        break
      fi
    fi
    sleep 1
  done
  if [ -z "$item_id" ]; then
    echo "ERROR: $label did not appear in the library within 30 seconds." >&2
    exit 1
  fi
  if [ -z "$count" ] || [ "$count" -lt 1 ]; then
    echo "No local trailers for $label after first scan; retrying with a second library refresh..." >&2
    curl -fsS -X POST "${AUTH_ARGS[@]}" "$BASE_URL/Library/Refresh" >/dev/null || true
    sleep 10
    for _ in $(seq 1 30); do
      count="$(curl -fsS "${AUTH_ARGS[@]}" "$BASE_URL/Users/$USER_ID/Items/$item_id/LocalTrailers" | jq 'length')"
      if [ "$count" -ge 1 ]; then
        break
      fi
      sleep 1
    done
  fi
  if [ -z "$count" ] || [ "$count" -lt 1 ]; then
    echo "ERROR: Expected at least 1 local trailer for $label, got '${count:-none}'." >&2
    echo "--- Library item dump ---" >&2
    curl -fsS "${AUTH_ARGS[@]}" "$BASE_URL/Users/$USER_ID/Items?Recursive=true&Limit=100" >&2 || true
    exit 1
  fi
  echo "$label local trailers count: $count"
}

assert_local_trailers Movie '.Name == "Showcase Movie 2 (2025)"' "Showcase Movie 2 (2025)"
assert_local_trailers Season '.IndexNumber == 1' "Season 1"
assert_local_trailers Season '.IndexNumber == 2' "Season 2"

echo "All Jellyfin E2E assertions passed!"
