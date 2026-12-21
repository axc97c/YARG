"""Look up official tracklists on Deezer (then iTunes) for candidate albums.

A faster stand-in for musicbrainz_lookup.py. For each requested candidate album, searches Deezer
albums by artist + album (iTunes when Deezer has none), fetches the tracklists of up to eight
matching editions with distinct track counts, and picks the one you own most of: the highest
owned-tracks minus missing-tracks, ties going to the shorter edition. So a 9-track original you own
fully beats a 13-track remaster where you have one extra bonus track, and a standard edition beats
a deluxe one. Results use the same shape as musicbrainz_lookup.py and go
into the same results file; entries that errored or matched nothing are retried on the next run.

Usage: py -3 tracklist_lookup.py <candidates.json> <ids.json> <results.json>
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
ITUNES = "https://itunes.apple.com/"
HEADERS = {"User-Agent": "YARGAlbumScan/0.1 (local library tool)"}
MAX_EDITIONS = 8


def itunes(path, params):
    """GET an iTunes Search API endpoint, spaced for its ~20 requests / minute limit."""
    url = ITUNES + path + "?" + urllib.parse.urlencode(params)
    for attempt in range(5):
        time.sleep(3.1)
        try:
            with urllib.request.urlopen(urllib.request.Request(url, headers=HEADERS), timeout=15) as r:
                return json.load(r)
        except urllib.error.HTTPError as e:
            if e.code in (403, 429, 503):
                time.sleep(30 * (attempt + 1))
                continue
            raise
    raise RuntimeError("iTunes kept refusing: " + url)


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


def editions(album):
    """Yield (source, id, title, fetch tracklist) for distinct-length editions: Deezer, else iTunes."""
    seen_counts = set()
    for a in search(album):
        if a["nb_tracks"] not in seen_counts and len(seen_counts) < MAX_EDITIONS:
            seen_counts.add(a["nb_tracks"])
            yield "deezer", a["id"], a["title"], lambda a=a: [
                t["title"] for t in get(f"album/{a['id']}/tracks", {"limit": 500}).get("data", [])]
    if seen_counts:
        return
    artist = norm_title(album["artist"])
    found = itunes("search", {"term": f'{album["artist"]} {album["album"]}', "entity": "album", "limit": 25})
    for a in found.get("results", []):
        if norm_title(a.get("artistName", "")) == artist and a.get("trackCount") not in seen_counts \
                and len(seen_counts) < MAX_EDITIONS // 2:
            seen_counts.add(a.get("trackCount"))
            yield "itunes", a["collectionId"], a["collectionName"], lambda a=a: [
                t["trackName"] for t in sorted(
                    (t for t in itunes("lookup", {"id": a["collectionId"], "entity": "song"}).get("results", [])
                     if t.get("wrapperType") == "track"),
                    key=lambda t: (t.get("discNumber", 1), t.get("trackNumber", 0)))]


def score(edition):
    """Owned tracks minus missing tracks, then shorter: favours the edition the library covers best."""
    return 2 * edition["matched"] - edition["total_tracks"], -edition["total_tracks"]


def lookup(album):
    owned = {norm_title(s["title"]): s["title"] for s in album["songs"]}
    best = None
    for source, release_id, release_title, fetch in editions(album):
        tracks = fetch()
        positions = {}
        for i, title in enumerate(tracks, 1):
            positions.setdefault(owned.get(norm_title(title)), i)
        positions.pop(None, None)
        candidate = {"source": source, "release_id": release_id, "release_title": release_title, "date": "",
                     "total_tracks": len(tracks), "matched": len(positions), "positions": positions,
                     "tracklist": tracks}
        if best is None or score(candidate) > score(best):
            best = candidate
    return best or {"source": "deezer+itunes", "matched": 0, "note": "no album found"}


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
            results[str(album_id)] = {"source": "deezer+itunes", "error": str(e)}
        r = results[str(album_id)]
        print(f"[{n}/{len(ids)}] {album['artist']} - {album['album']}: "
              f"{r.get('matched')}/{album['song_count']} owned matched, total {r.get('total_tracks')}", flush=True)
        with open(out_path, "w", encoding="utf-8") as f:
            json.dump(results, f, ensure_ascii=False, indent=1)


if __name__ == "__main__":
    main()
