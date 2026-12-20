#!/usr/bin/env python3
"""Publish a Yggdrasil release zip to Hexium (https://valheim.hexium.gg).

Usage: publish_hexium.py <package.zip> [--dry-run]

Env:
  HEXIUM_TOKEN       team API token (hexium.gg: team settings -> API tokens). Required unless --dry-run.
  HEXIUM_AUTHOR      team namespace to publish under (default: lailoken).
  HEXIUM_CATEGORIES  comma-separated category names as shown on the site
                     (default: World Generation,Visuals,Building,Valheim 1.0,Open Source).
  HEXIUM_INSTALL     install location: client, server, both, client_opt_server (default: both,
                     since every player needs Yggdrasil).
  HEXIUM_SITE        default https://hexium.gg

Flow (Hexium's Thunderstore-compatible API, https://hexium.gg/api/openapi.json):
  1. POST /api/experimental/usermedia/initiate-upload/   -> upload uuid + presigned part URLs
  2. PUT each part to its presigned URL (no auth)          -> ETag per part
  3. POST /api/experimental/usermedia/<uuid>/finish-upload/ with the parts' ETags
  4. POST /api/experimental/submission/submit/            -> publishes the version (may start hidden
                                                             while Hexium scans it)
  5. POST /api/mod/<author>/<name>/set-metadata            -> categories + install location, which the
                                                             submit call does not apply
On a failed part upload the upload is aborted.
"""
import json
import os
import sys
import urllib.error
import urllib.request
import zipfile

SITE = os.environ.get("HEXIUM_SITE", "https://hexium.gg").rstrip("/")
API = SITE + "/api/experimental"
AUTHOR = os.environ.get("HEXIUM_AUTHOR", "lailoken")
CATEGORIES = [c.strip() for c in os.environ.get(
    "HEXIUM_CATEGORIES", "World Generation,Visuals,Building,Valheim 1.0,Open Source").split(",") if c.strip()]
INSTALL = os.environ.get("HEXIUM_INSTALL", "both")


def fail(msg):
    sys.exit(f"Hexium: {msg}")


def request(method, url, body=None, token=None, data=None, headers=None):
    hdrs = dict(headers or {})
    if token:
        hdrs["Authorization"] = f"Bearer {token}"
    if body is not None:
        data = json.dumps(body).encode()
        hdrs["Content-Type"] = "application/json"
    req = urllib.request.Request(url, data=data, method=method, headers=hdrs)
    try:
        with urllib.request.urlopen(req, timeout=120) as resp:
            raw = resp.read()
            return resp.headers, (json.loads(raw) if raw and resp.headers.get_content_type() == "application/json" else None)
    except urllib.error.HTTPError as e:
        fail(f"{method} {url} -> HTTP {e.code}: {e.read().decode(errors='replace')[:500]}")


def check_package(path):
    try:
        with zipfile.ZipFile(path) as z:
            names = set(z.namelist())
            missing = {"manifest.json", "README.md", "icon.png"} - names
            if missing:
                fail(f"{path} is missing {', '.join(sorted(missing))} at its root")
            manifest = json.loads(z.read("manifest.json").decode("utf-8-sig"))
    except zipfile.BadZipFile:
        fail(f"{path} is not a zip file")
    for key in ("name", "version_number", "description", "website_url", "dependencies"):
        if key not in manifest:
            fail(f"manifest.json has no '{key}'")
    return manifest


def main():
    args = [a for a in sys.argv[1:] if a != "--dry-run"]
    dry_run = "--dry-run" in sys.argv[1:]
    if len(args) != 1:
        sys.exit(__doc__)
    zip_path = args[0]
    manifest = check_package(zip_path)
    name, version = manifest["name"], manifest["version_number"]
    size = os.path.getsize(zip_path)
    print(f"Package {AUTHOR}-{name} {version} ({size} bytes), install={INSTALL}, categories={CATEGORIES}")
    if INSTALL not in ("client", "server", "both", "client_opt_server"):
        fail(f"invalid HEXIUM_INSTALL '{INSTALL}'")
    if dry_run:
        print("Dry run: package checks passed, nothing uploaded.")
        return

    token = os.environ.get("HEXIUM_TOKEN")
    if not token:
        fail("HEXIUM_TOKEN is not set")

    _, init = request("POST", f"{API}/usermedia/initiate-upload/",
                      {"filename": os.path.basename(zip_path), "file_size_bytes": size}, token)
    try:
        uuid = init["user_media"]["uuid"]
        parts_spec = init["upload_urls"]
    except (TypeError, KeyError):
        fail(f"unexpected initiate-upload response: {init}")

    parts = []
    try:
        with open(zip_path, "rb") as f:
            for part in parts_spec:
                f.seek(part["offset"])
                chunk = f.read(part["length"])
                headers, _ = request("PUT", part["url"], data=chunk,
                                     headers={"Content-Type": "application/octet-stream"})
                etag = headers.get("ETag")
                if not etag:
                    raise RuntimeError(f"part {part['part_number']} returned no ETag")
                parts.append({"ETag": etag, "PartNumber": part["part_number"]})
                print(f"  uploaded part {part['part_number']} ({len(chunk)} bytes)")
    except BaseException as e:
        request("POST", f"{API}/usermedia/{uuid}/abort-upload/", {"uuid": uuid}, token)
        fail(f"upload failed and was aborted: {e}")
    request("POST", f"{API}/usermedia/{uuid}/finish-upload/", {"parts": parts}, token)

    _, submitted = request("POST", f"{API}/submission/submit/", {
        "author_name": AUTHOR,
        "communities": ["valheim"],
        "community_categories": {"valheim": CATEGORIES},
        "categories": [],
        "has_nsfw_content": False,
        "upload_uuid": uuid,
    }, token)
    hidden = bool((submitted or {}).get("hidden"))
    print(f"Submitted {AUTHOR}-{name} {version}" + (" (hidden while Hexium scans it)" if hidden else ""))

    _, meta = request("POST", f"{SITE}/api/mod/{AUTHOR}/{name}/set-metadata",
                      {"install_location": INSTALL, "categories": CATEGORIES}, token)
    print(f"Metadata set: {json.dumps({k: (meta or {}).get(k) for k in ('install_location', 'categories')})}")
    print(f"https://valheim.hexium.gg/mods/{AUTHOR}/{name}")


if __name__ == "__main__":
    main()
