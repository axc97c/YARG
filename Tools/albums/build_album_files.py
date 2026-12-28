"""Build one album metadata JSON file per album for YARG's Album Mode.

Sources (in D:\\Projects\\RockHero\\Data\\albums\\_analysis): candidates_current.json (latest library scan),
candidates.json (earlier scan, supplies the ids), verdicts_merged.json (model-knowledge
verdicts) and mb_results.json (MusicBrainz lookups, may be partial). Curated albums come
from the folders under Z:\\Games\\RockHero\\Songs\\5 Albums.

Previously generated files ("Generated": true) in the output folder are replaced; hand-made
files are left alone. Safe to re-run as MusicBrainz results arrive or the library grows.

Usage: py -3 build_album_files.py
"""
import collections
import json
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from scan_albums import clean, norm, read_sng_metadata  # noqa: E402
from musicbrainz_lookup import norm_title  # noqa: E402

OUTPUT_DIR = r"D:\Projects\RockHero\Data\albums"
ANALYSIS_DIR = os.path.join(OUTPUT_DIR, "_analysis")
CURATED_DIR = r"Z:\Games\RockHero\Songs\5 Albums"
REPORT_PATH = os.path.join(ANALYSIS_DIR, "album_build_report.md")

EXTRA_RE = re.compile(r"full (album|ep|suite)|\(fa\)|medley", re.IGNORECASE)
FOLDER_RE = re.compile(r"^(?P<artist>.+?) - (?P<album>.+?)(?: \((?P<year>\d{4})\))?$")
TRACK_FILE_RE = re.compile(r"^(\d+)\s*-")
INVALID_FILENAME_RE = re.compile(r'[<>:"/\\|?*\x00-\x1f]')
MIN_RATIO = 0.8  # curated folders: MusicBrainz total is trusted only if it matched this share of tracks
MIN_REAL_TRACKS = 5
MIN_COMPLETENESS = 0.8  # the game's own limit (AlbumContainer.MINIMUM_COMPLETENESS)
BONUS_ALLOWANCE = 3  # owned tracks beyond a total that still count as bonus tracks, not a wrong edition


def load(name):
    with open(os.path.join(ANALYSIS_DIR, name), encoding="utf-8") as f:
        return json.load(f)


def key(artist, album):
    return artist.casefold(), album.casefold()


def is_extra(title):
    return bool(EXTRA_RE.search(title))


def mb_usable(mb):
    """An MB entry is only usable if the lookup succeeded and actually matched songs."""
    return bool(mb) and "error" not in mb and mb.get("total_tracks") and mb.get("matched", 0) > 0


# A bracket naming a part, reprise, prelude or number marks a separate track, not a variant chart
DISTINCT_BRACKET_RE = re.compile(r"[(\[][^)\]]*\b(part|pt|act|chapter|reprise|prelude|\d+)\b[^)\]]*[)\]]", re.IGNORECASE)


def variant_key(title):
    """Key shared by re-charts of one track ("Devils Island", "... (cover)", "... (RB3 version)")."""
    if DISTINCT_BRACKET_RE.search(title):
        return title.casefold()
    return norm_title(title) or title.casefold()  # punctuation-only titles have an empty key


def folder_safe_name(folder_text, tag_text):
    """The tag's spelling when the folder name only lost characters Windows forbids (Operation: Mindcrime)."""
    key = lambda t: re.sub(r"[^a-z0-9]", "", (t or "").casefold())
    if tag_text and INVALID_FILENAME_RE.search(tag_text) and key(tag_text) == key(folder_text):
        return tag_text
    return folder_text


def pick_total(options, owned):
    """Smallest candidate total that fits the owned real tracks, allowing a few owned bonus tracks.

    Lookups can return remasters or deluxe editions; the smallest fitting total is the standard
    edition. None when every candidate is far below what is owned (a wrong edition).
    """
    fits = [t for t in options if t and t >= owned - BONUS_ALLOWANCE]
    return min(fits) if fits else None


def build_curated(ids, verdicts, mb_results):
    """One album per curated folder, except folders too incomplete for the game to list.

    Those are left to build_library, which can add the missing tracks from the rest of the library.
    """
    albums, fallbacks, tags = [], [], set()
    for sub in sorted(os.listdir(CURATED_DIR)):
        path = os.path.join(CURATED_DIR, sub)
        if not os.path.isdir(path):
            continue
        m = FOLDER_RE.match(sub)
        artist, album, year = m.group("artist"), m.group("album"), m.group("year") or ""

        tracks, folder_tags, raw_tags = [], collections.Counter(), collections.Counter()
        for name in sorted(os.listdir(path)):
            if not name.lower().endswith(".sng"):
                continue
            meta = read_sng_metadata(os.path.join(path, name)) or {}
            num = TRACK_FILE_RE.match(name)
            title = clean(meta.get("name"))
            tracks.append({
                "Number": int(num.group(1)) if num else len(tracks) + 1,
                "Title": title,
                "Artist": clean(meta.get("artist")),
                "Extra": is_extra(title),
            })
            folder_tags[(norm(meta.get("artist")), norm(meta.get("album")))] += 1
            raw_tags[(clean(meta.get("artist")), clean(meta.get("album")))] += 1

        if raw_tags:
            tag_artist, tag_album = raw_tags.most_common(1)[0][0]
            artist, album = folder_safe_name(artist, tag_artist), folder_safe_name(album, tag_album)

        real = sum(1 for t in tracks if not t["Extra"])
        total, source, confidence = None, "curated", "-"
        tag = folder_tags.most_common(1)[0][0] if folder_tags else None
        album_id = ids.get(tag)
        verdict = verdicts.get(str(album_id)) if album_id is not None else None
        mb = mb_results.get(str(album_id)) if album_id is not None else None
        lookup_ok = mb_usable(mb) and mb["matched"] >= MIN_RATIO * real
        options = [mb["total_tracks"]] if lookup_ok else []
        if verdict and (not lookup_ok or verdict.get("confidence") == "high"):
            options.append(verdict.get("total_tracks"))
        total = pick_total(options, real)
        if total:
            source = "curated+mb" if lookup_ok and total == mb["total_tracks"] else "curated+knowledge"
        if verdict:
            confidence = verdict.get("confidence", "-")
        if not verdict and not mb_usable(mb):
            fallbacks.append(sub)
        # Folder numbering can have gaps, so the highest real track number is also a lower bound.
        floor = max([real] + [t["Number"] for t in tracks if not t["Extra"]])
        if not total or total < floor:
            total = floor
        if real < total * MIN_COMPLETENESS:
            print(f"incomplete folder, using the whole library instead: {sub} ({real}/{total})")
            continue
        if tag:
            tags.add(tag)

        # Extras go after the album proper, as in library albums, so their numbers never
        # collide with a missing album position when the folder numbering has gaps.
        tracks.sort(key=lambda t: t["Number"])
        extras = [t for t in tracks if t["Extra"]]
        tracks = [t for t in tracks if not t["Extra"]] + extras
        for i, t in enumerate(extras, 1):
            t["Number"] = total + i
        albums.append({
            "doc": {"Artist": artist, "Album": album, "Year": year, "TotalTracks": total,
                    "Folder": f"5 Albums/{sub}", "Generated": True, "Tracks": tracks},
            "real": real, "source": source, "confidence": confidence,
        })
    return albums, fallbacks, tags


def build_library(candidates, ids, verdicts, mb_results, curated_tags, stats):
    albums = []
    for cand in candidates:
        if key(cand["artist"], cand["album"]) in curated_tags:
            stats["covered by a curated folder"] += 1
            continue
        album_id = ids.get(key(cand["artist"], cand["album"]))
        verdict = verdicts.get(str(album_id)) if album_id is not None else None
        if not verdict:
            stats["no verdict (new since the first scan)"] += 1
            continue
        if not verdict.get("is_album"):
            stats["not an album"] += 1
            continue

        mb = mb_results.get(str(album_id))
        lookup = mb if mb_usable(mb) else None
        # The lookup's tracklist wins; songs its titles didn't match keep the model's position
        position_sources = ([lookup.get("positions") or {}] if lookup else []) + [verdict.get("positions") or {}]
        position_sources = [{t.casefold(): p for t, p in ps.items()} for ps in position_sources]
        excluded = {t.casefold() for t in verdict.get("not_on_album") or []}

        # Packs often re-chart a track under a variant title ("Devils Island", "... (cover)"): keep one
        # per track, preferring the title a tracklist knows
        songs = sorted(cand["songs"], key=lambda s: not any(s["title"].casefold() in ps for ps in position_sources))
        real, extras, used, unplaced, seen = [], [], set(), [], set()
        for song in songs:
            title = song["title"]
            if is_extra(title):
                extras.append(title)
                continue
            pos = next((ps[title.casefold()] for ps in position_sources if title.casefold() in ps), None)
            # Autocharted albums have no re-charts: "In The Flesh?" and "In The Flesh" are two tracks if they have two places
            own_track = lookup and lookup.get("source") == "3 AutoChart" and pos is not None and pos not in used
            if title.casefold() in excluded or (variant_key(title) in seen and not own_track):
                continue
            seen.add(variant_key(title))
            if pos is None:
                # Not in any tracklist: fall back to the chart's own album_track (16000 means unset)
                pos = next((n for n in song.get("tracks") or [] if 0 < n < 100), None)
            if pos is None or pos in used:
                unplaced.append(title)
                continue
            used.add(pos)
            real.append({"Number": pos, "Title": title, "Artist": cand["artist"], "Extra": False})
        # Songs with no usable number go after the numbered ones, in title order
        last = max([t["Number"] for t in real], default=0)
        real += [{"Number": last + i, "Title": t, "Artist": cand["artist"], "Extra": False}
                 for i, t in enumerate(sorted(unplaced, key=str.casefold), 1)]

        if len(real) < MIN_REAL_TRACKS:
            stats["rejected: fewer than 5 real tracks"] += 1
            continue
        options = [lookup["total_tracks"]] if lookup else []
        if not lookup or verdict.get("confidence") == "high":
            options.append(verdict.get("total_tracks"))
        total = pick_total(options, len(real))
        source = lookup.get("source", "mb") if lookup and total == lookup["total_tracks"] else "knowledge"
        if total is None:
            stats["written with unknown total"] += 1
        tracks = sorted(real, key=lambda t: t["Number"])
        tracks += [{"Number": max(total or 0, tracks[-1]["Number"]) + i, "Title": t, "Artist": cand["artist"], "Extra": True}
                   for i, t in enumerate(extras, 1)]
        year = re.match(r"\d{4}", cand.get("year") or "")
        albums.append({
            "doc": {"Artist": cand["artist"], "Album": cand["album"], "Year": year.group(0) if year else "",
                    "TotalTracks": total, "Folder": None, "Generated": True, "Tracks": tracks},
            "real": len(real), "source": source, "confidence": verdict.get("confidence", "-"),
        })
    return albums


def clear_generated():
    os.makedirs(OUTPUT_DIR, exist_ok=True)
    for name in os.listdir(OUTPUT_DIR):
        if not name.lower().endswith(".json"):
            continue
        path = os.path.join(OUTPUT_DIR, name)
        try:
            with open(path, encoding="utf-8-sig") as f:
                generated = json.load(f).get("Generated") is True
        except (ValueError, OSError, AttributeError):
            generated = False  # unreadable or not an object: treat as hand-made
        if generated:
            os.remove(path)


def file_name(artist, album, taken):
    stem = INVALID_FILENAME_RE.sub("", f"{artist} - {album}").strip().rstrip(". ")[:115].rstrip(". ")
    # Hand-made files that survived clear_generated() also count as taken.
    name, n = stem + ".json", 2
    while name.casefold() in taken:
        name, n = f"{stem} ({n}).json", n + 1
    taken.add(name.casefold())
    return name


def write_report(curated, library, fallbacks, stats):
    lines = [
        "# Album build report", "",
        f"- Curated albums: {len(curated)}",
        f"- Library albums written: {len(library)}",
    ]
    lines += [f"- Library albums {label}: {count}" for label, count in sorted(stats.items())]
    lines += ["", "## Written albums", "",
              "| Artist | Album | Real/Total | Source | Confidence | Flag |",
              "|---|---|---|---|---|---|"]
    for a in sorted(curated + library, key=lambda a: (a["doc"]["Artist"].casefold(), a["doc"]["Album"].casefold())):
        d = a["doc"]
        flag = "unknown total" if d["TotalTracks"] is None else ("incomplete" if a["real"] < d["TotalTracks"] else "")
        cells = [d["Artist"], d["Album"], f"{a['real']}/{d['TotalTracks'] or '??'}", a["source"], a["confidence"], flag]
        lines.append("| " + " | ".join(c.replace("|", "/") for c in cells) + " |")
    lines += ["", "## Curated folders with fallback TotalTracks (no verdict/MB match)", ""]
    lines += [f"- {f}" for f in fallbacks] or ["- none"]
    with open(REPORT_PATH, "w", encoding="utf-8") as f:
        f.write("\n".join(lines) + "\n")


def main():
    candidates = load("candidates_current.json")["albums"]
    ids = {key(a["artist"], a["album"]): a["id"] for a in load("candidates.json")["albums"]}
    verdicts = load("verdicts_merged.json")
    mb_path = os.path.join(ANALYSIS_DIR, "mb_results.json")
    mb_results = load("mb_results.json") if os.path.exists(mb_path) else {}

    curated, fallbacks, curated_tags = build_curated(ids, verdicts, mb_results)
    stats = collections.Counter({"written with unknown total": 0, "not an album": 0})
    library = build_library(candidates, ids, verdicts, mb_results, curated_tags, stats)

    clear_generated()
    taken = {n.casefold() for n in os.listdir(OUTPUT_DIR)}
    for a in curated + library:
        d = a["doc"]
        with open(os.path.join(OUTPUT_DIR, file_name(d["Artist"], d["Album"], taken)), "w", encoding="utf-8") as f:
            json.dump(d, f, ensure_ascii=False, indent=2)

    write_report(curated, library, fallbacks, stats)
    print(f"curated={len(curated)} library={len(library)} {dict(stats)}")
    print(f"output: {OUTPUT_DIR}")
    print(f"report: {REPORT_PATH}")


if __name__ == "__main__":
    main()
