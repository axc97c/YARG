"""Look up official tracklists on Deezer for candidate albums (faster stand-in for MusicBrainz).

For each requested candidate album, searches Deezer albums by artist + album, fetches the
tracklists of up to four matching results with distinct track counts, and picks the one whose
tracks cover the most owned songs (ties go to the one with fewer tracks, i.e. the standard
edition rather than a deluxe one). Results use the same shape as musicbrainz_lookup.py and go
into the same results file; entries that errored or matched nothing are retried on the next run.

Usage: py -3 deezer_lookup.py <candidates.json> <ids.json> <results.json>
  ids.json: JSON array of candidate ids to look up.
"""
import json
import os
import sys
import time
import urllib.parse
import urllib.request

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from musicbrainz_lookup import norm_title  # noqa: E402

API = "https://api.deezer.com/"
HEADERS = {"User-Agent": "YARGAlbumScan/0.1 (local library tool)"}


def get(path, params=None):
    """GET a Deezer JSON endpoint, kept under its 50 requests / 5 s quota."""
    url = API + path + ("?" + urllib.parse.urlencode(params) if params else "")
    for attempt in range(5):
        time.sleep(0.15)
        with urllib.request.urlopen(urllib.request.Request(url, headers=HEADERS), timeout=15) as r:
            data = json.load(r)
        if "error" not in data:
            return data
        if data["error"].get("code") == 4:  # quota exceeded
            time.sleep(5 * (attempt + 1))
            continue
        raise RuntimeError(f"Deezer error {data['error']}: {url}")
    raise RuntimeError("Deezer kept refusing: " + url)


def search(album):
    artist = norm_title(album["artist"])
    results = []
    # Field search first; it fails on some punctuation, so fall back to a plain query.
    for q in (f'artist:"{album["artist"]}" album:"{album["album"]}"', f'{album["artist"]} {album["album"]}'):
        results = [a for a in get("search/album", {"q": q, "limit": 25}).get("data", [])
                   if norm_title(a["artist"]["name"]) == artist]
        if results:
            break
    return results


def lookup(album):
    owned = {norm_title(s["title"]): s["title"] for s in album["songs"]}
    seen_counts, picked = set(), []
    for a in search(album):
        if a["nb_tracks"] in seen_counts:
            continue
        seen_counts.add(a["nb_tracks"])
        picked.append(a)
        if len(picked) == 4:
            break

    best = None
    for a in picked:
        tracks = [t["title"] for t in get(f"album/{a['id']}/tracks", {"limit": 500}).get("data", [])]
        positions = {}
        for i, title in enumerate(tracks, 1):
            positions.setdefault(owned.get(norm_title(title)), i)
        positions.pop(None, None)
        candidate = {"source": "deezer", "release_id": a["id"], "release_title": a["title"], "date": "",
                     "total_tracks": len(tracks), "matched": len(positions), "positions": positions,
                     "tracklist": tracks}
        if best is None or (candidate["matched"], -candidate["total_tracks"]) > (best["matched"], -best["total_tracks"]):
            best = candidate
    return best or {"source": "deezer", "matched": 0, "note": "no album found"}


def main():
    candidates = {a["id"]: a for a in json.load(open(sys.argv[1], encoding="utf-8"))["albums"]}
    ids = json.load(open(sys.argv[2], encoding="utf-8"))
    out_path = sys.argv[3]
    results = json.load(open(out_path, encoding="utf-8")) if os.path.exists(out_path) else {}
    results = {k: v for k, v in results.items() if "error" not in v and v.get("matched")}
    for n, album_id in enumerate(ids, 1):
        if str(album_id) in results:
            continue
        album = candidates[album_id]
        try:
            results[str(album_id)] = lookup(album)
        except Exception as e:  # keep going; one bad album shouldn't stop the run
            results[str(album_id)] = {"source": "deezer", "error": str(e)}
        r = results[str(album_id)]
        print(f"[{n}/{len(ids)}] {album['artist']} - {album['album']}: "
              f"{r.get('matched')}/{album['song_count']} owned matched, total {r.get('total_tracks')}", flush=True)
        with open(out_path, "w", encoding="utf-8") as f:
            json.dump(results, f, ensure_ascii=False, indent=1)


if __name__ == "__main__":
    main()
