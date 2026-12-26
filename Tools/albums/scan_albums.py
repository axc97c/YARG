"""Scan a YARG song library (.sng files and autocharted folders) and group songs into candidate albums.

Reads only the unencrypted SNG metadata header of each file, or the song.ini in "3 AutoChart". Songs are grouped by
normalised artist + album, de-duplicated by normalised title (the same song charted
several times counts once), and groups with at least --min-songs distinct songs are
written to a JSON file for analysis.

Usage: py -3 scan_albums.py <songs root> <output.json> [--min-songs 5]
"""
import argparse
import collections
import json
import os
import re
import struct
import sys

TAG_RE = re.compile(r"<[^>]*>")  # Clone Hero colour/markup tags such as <color=#fff>
SPACE_RE = re.compile(r"\s+")
AUTOCHART_FOLDER = "3 AutoChart"
# Autocharts keep the title of their audio, "Would? (2022 Remaster)"; the game matches them without the suffix too
REMASTER_RE = re.compile(r"\s*\([^()]*\bremaster(ed)?\b[^()]*\)\s*$", re.IGNORECASE)


def read_sng_metadata(path):
    """Return the SNG metadata as a lower-cased key dict, or None if not an SNG file."""
    with open(path, "rb") as f:
        if f.read(6) != b"SNGPKG":
            return None
        f.read(4 + 16)  # version + xor mask
        _, count = struct.unpack("<QQ", f.read(16))
        data = {}
        for _ in range(count):
            key = f.read(struct.unpack("<i", f.read(4))[0]).decode("utf-8", "replace")
            value = f.read(struct.unpack("<i", f.read(4))[0]).decode("utf-8", "replace")
            data[key.lower()] = value
        return data


def read_autochart_metadata(path):
    """Return the metadata of an autocharted song's song.ini, without remaster suffixes in its title and album."""
    data = {}
    with open(path, encoding="utf-8-sig") as f:
        for line in f:
            key, separator, value = line.partition("=")
            if separator:
                data[key.strip().lower()] = value.strip()
    for key in ("name", "album"):
        data[key] = REMASTER_RE.sub("", data.get(key, ""))
    return data


def clean(text):
    return SPACE_RE.sub(" ", TAG_RE.sub("", text or "")).strip()


def norm(text):
    return clean(text).casefold()


def to_int(text):
    try:
        return int(str(text).strip())
    except ValueError:
        return None


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("root")
    parser.add_argument("output")
    parser.add_argument("--min-songs", type=int, default=5)
    args = parser.parse_args()

    groups = collections.defaultdict(list)
    scanned = errors = no_album = 0
    for dirpath, _, files in os.walk(args.root):
        for name in files:
            path = os.path.join(dirpath, name)
            autochart = name == "song.ini" and os.path.relpath(path, args.root).split(os.sep)[0] == AUTOCHART_FOLDER
            if not autochart and not name.lower().endswith(".sng"):
                continue
            scanned += 1
            try:
                meta = read_autochart_metadata(path) if autochart else read_sng_metadata(path)
            except Exception:
                meta = None
            if meta is None:
                errors += 1
                continue
            artist, album = clean(meta.get("artist")), clean(meta.get("album"))
            if not artist or not album:
                no_album += 1
                continue
            groups[(norm(artist), norm(album))].append({
                "artist": artist,
                "album": album,
                "title": clean(meta.get("name")),
                "track": to_int(meta.get("album_track", "")),
                "year": clean(meta.get("year")),
                "charter": clean(meta.get("charter") or meta.get("frets")),
                "folder": os.path.relpath(path, args.root).split(os.sep)[0],
                "path": os.path.relpath(path, args.root),
            })
            if scanned % 2000 == 0:
                print(f"scanned {scanned}", file=sys.stderr)

    albums = []
    for (artist_key, album_key), charts in groups.items():
        songs = collections.OrderedDict()
        for chart in charts:
            songs.setdefault(norm(chart["title"]), []).append(chart)
        if len(songs) < args.min_songs:
            continue

        song_list = []
        for versions in songs.values():
            tracks = sorted({v["track"] for v in versions if v["track"] is not None})
            song_list.append({
                "title": versions[0]["title"],
                "tracks": tracks,
                "charts": [{"charter": v["charter"], "folder": v["folder"], "path": v["path"]} for v in versions],
            })
        song_list.sort(key=lambda s: (s["tracks"][0] if s["tracks"] else 10**9, s["title"].casefold()))

        years = collections.Counter(c["year"] for c in charts if c["year"])
        firsts = [s["tracks"][0] for s in song_list if s["tracks"]]
        albums.append({
            "artist": collections.Counter(c["artist"] for c in charts).most_common(1)[0][0],
            "album": collections.Counter(c["album"] for c in charts).most_common(1)[0][0],
            "album_spellings": sorted({c["album"] for c in charts}),
            "year": years.most_common(1)[0][0] if years else "",
            "years_seen": sorted(years),
            "song_count": len(song_list),
            "chart_count": len(charts),
            "max_track": max(firsts) if firsts else None,
            "songs_without_track": sum(1 for s in song_list if not s["tracks"]),
            "folders": dict(collections.Counter(c["folder"] for c in charts)),
            "songs": song_list,
        })

    albums.sort(key=lambda a: (a["artist"].casefold(), a["album"].casefold()))
    os.makedirs(os.path.dirname(os.path.abspath(args.output)), exist_ok=True)
    with open(args.output, "w", encoding="utf-8") as f:
        json.dump({"scanned": scanned, "unreadable": errors, "no_artist_or_album": no_album,
                   "groups_total": len(groups), "candidates": len(albums), "albums": albums},
                  f, ensure_ascii=False, indent=1)
    print(f"scanned={scanned} unreadable={errors} no_album={no_album} groups={len(groups)} candidates={len(albums)}")


if __name__ == "__main__":
    main()
