"""Look up official tracklists on MusicBrainz for candidate albums.

For each requested candidate album, searches MusicBrainz releases by artist + album,
fetches the tracklists of the best-scoring results, and picks the release you own
most of (owned minus missing tracks, ties going to the release with fewer tracks, i.e.
the standard edition). Requests are spaced at least 1.1 s apart to respect
MusicBrainz's 1 request/second limit. Results are cached so the script can resume.

Usage: py -3 musicbrainz_lookup.py <candidates.json> <ids.json> <out.json>
  ids.json: JSON array of candidate ids to look up.
"""
import json
import os
import re
import sys
import time
import unicodedata
import urllib.parse
import urllib.request

API = "https://musicbrainz.org/ws/2/"
HEADERS = {"User-Agent": "YARGAlbumScan/0.1 (local library tool)", "Accept": "application/json"}
_last_request = 0.0


def get(path, params):
    """GET a MusicBrainz JSON endpoint, rate-limited, retrying on 503."""
    global _last_request
    url = API + path + "?" + urllib.parse.urlencode({**params, "fmt": "json"})
    for attempt in range(5):
        wait = 1.1 - (time.time() - _last_request)
        if wait > 0:
            time.sleep(wait)
        _last_request = time.time()
        try:
            with urllib.request.urlopen(urllib.request.Request(url, headers=HEADERS), timeout=15) as r:
                return json.load(r)
        except urllib.error.HTTPError as e:
            if e.code in (503, 429):
                time.sleep(5 * (attempt + 1))
                continue
            raise
        except (urllib.error.URLError, TimeoutError, ConnectionError):
            # MusicBrainz connections here intermittently time out; back off and retry.
            time.sleep(5 * (attempt + 1))
            continue
    raise RuntimeError("MusicBrainz kept refusing: " + url)


def norm_title(text):
    """Loose title key: no accents, punctuation, bracketed suffixes or 'feat.' credits."""
    text = unicodedata.normalize("NFKD", text).encode("ascii", "ignore").decode().casefold()
    text = re.sub(r"\s*[\(\[].*?[\)\]]", "", text)
    text = re.sub(r"\b(feat|ft)\..*$", "", text)
    text = text.replace("&", "and")
    return re.sub(r"[^a-z0-9]", "", text)


def lucene(text):
    return re.sub(r'([+\-!(){}\[\]^"~*?:\\/]|&&|\|\|)', r"\\\1", text)


def lookup(album):
    owned = {norm_title(s["title"]): s["title"] for s in album["songs"]}
    query = f'release:"{lucene(album["album"])}" AND artist:"{lucene(album["artist"])}"'
    releases = get("release/", {"query": query, "limit": 15}).get("releases", [])
    releases = [r for r in releases if r.get("score", 0) >= 80]
    # Fetch tracklists only for a few distinct track counts to limit requests.
    seen_counts, picked = set(), []
    for r in releases:
        count = r.get("track-count")
        if count in seen_counts:
            continue
        seen_counts.add(count)
        picked.append(r)
        if len(picked) == 4:
            break

    best = None
    for r in picked:
        full = get("release/" + r["id"], {"inc": "recordings"})
        tracks = [t["title"] for m in full.get("media", []) for t in m.get("tracks", [])]
        keys = [norm_title(t) for t in tracks]
        positions = {owned[k]: i + 1 for i, k in enumerate(keys) if k in owned}
        candidate = {"release_id": r["id"], "release_title": r.get("title"), "date": r.get("date", ""),
                     "total_tracks": len(tracks), "matched": len(positions), "positions": positions,
                     "tracklist": tracks}
        # Same rule as tracklist_lookup.score: the release you own most of (owned minus missing), then shorter
        if best is None or (2 * candidate["matched"] - candidate["total_tracks"], -candidate["total_tracks"]) > \
                (2 * best["matched"] - best["total_tracks"], -best["total_tracks"]):
            best = candidate
    return best or {"matched": 0, "note": "no release found"}


def main():
    candidates = {a["id"]: a for a in json.load(open(sys.argv[1], encoding="utf-8"))["albums"]}
    ids = json.load(open(sys.argv[2], encoding="utf-8"))
    out_path = sys.argv[3]
    results = json.load(open(out_path, encoding="utf-8")) if os.path.exists(out_path) else {}
    results = {k: v for k, v in results.items() if "error" not in v}  # retry earlier failures
    for n, album_id in enumerate(ids, 1):
        if str(album_id) in results:
            continue
        album = candidates[album_id]
        try:
            results[str(album_id)] = lookup(album)
        except Exception as e:  # keep going; one bad album shouldn't stop the run
            results[str(album_id)] = {"error": str(e)}
        r = results[str(album_id)]
        print(f"[{n}/{len(ids)}] {album['artist']} - {album['album']}: "
              f"{r.get('matched')}/{album['song_count']} owned matched, total {r.get('total_tracks')}", flush=True)
        with open(out_path, "w", encoding="utf-8") as f:
            json.dump(results, f, ensure_ascii=False, indent=1)


if __name__ == "__main__":
    main()
