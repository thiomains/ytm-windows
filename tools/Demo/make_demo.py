"""Builds the data for the demo mode (YTM_DEMO) from the test fixtures.

    python tools/Demo/make_demo.py <output folder> [--audit]

Every name is replaced with an invented one, German server strings become English, short lists are filled up,
and every image becomes an abstract cover drawn here. The result contains no real songs, artists or covers, so
screenshots taken in demo mode can be published. Then start the app with YTM_DEMO=<output folder>.
"""

import colorsys
import copy
import hashlib
import json
import random
import re
import struct
import sys
import zlib
from pathlib import Path

FIXTURES = Path(__file__).resolve().parents[2] / "tests" / "YtmWindows.Core.Tests" / "Fixtures"

ARTISTS = ["Neon Harbor", "Velvet Static", "The Paper Lanterns", "Mira Solace", "Coastline Radio", "Juniper & Ash",
           "Lumen Drive", "Kite Theory", "Hollow Pines", "Sable Avenue", "Northbound Echo", "Cedar Moon",
           "Ivy Calloway", "The Quiet Arcade", "Golden Fern", "Atlas & The Tide", "Nova Bloom", "Marlow Hayes",
           "Polar Youth", "Saint Juniper", "The Wandering Few", "Orchid Fields", "Lena Brightwater", "Tidal Hymns"]
SONGS = ["Midnight Signals", "Glass Horizons", "Satellite Hearts", "Golden Hour Static", "Paper Planes Home",
         "Afterglow", "Slow Motion City", "Northern Lights", "Echoes in Blue", "Wildflower Avenue", "Runaway Summer",
         "Electric Tides", "Weightless", "Silver Lining Drive", "Ocean Avenue Dreams", "Firefly Season",
         "Lost in Stereo", "Daydream Motel", "Moonlit Arcade", "Polaroid Skies", "Kaleidoscope Heart",
         "Gravity Falls Slowly", "Static Bloom", "Neon Rain", "Hold the Horizon", "Late Train to Nowhere",
         "Velvet Morning", "Copper Sun", "Glow in the Dark", "Waves of August", "Fading Postcards", "City of Echoes",
         "Lighthouse", "Starlit Avenue", "Butterfly Effect", "Small Town Satellites", "Into the Blue Hour",
         "Paper Crowns", "Second Wind", "Wild Hearts Run", "Painted Skylines", "Ember & Ice", "Quiet Thunder",
         "Sunday Static", "Window Seat", "Feather Light", "Rooftop Summer", "Open Roads", "Distant Shores",
         "Heartbeat Radio", "Comet Tail", "After the Rain", "Sugar Coast", "Blue Velvet Sky", "Signal Fire",
         "Honey Moon Drive", "Gold Dust", "Undertow", "Kingdom of Glass", "Last Light", "Parallel Lines"]
ALBUMS = ["Night Drive Sessions", "Northern Glass", "Afterglow (Deluxe)", "Paper Kingdoms", "Blue Hour",
          "Static Bloom", "Small Hours", "Open Water", "Satellite Season", "Wild Country", "Neon Cathedral",
          "Silver Coast", "Echo Chamber", "Golden Age", "Lantern Light", "Low Tide"]
PLAYLISTS = ["Late Night Coding", "Sunday Morning", "Road Trip Classics", "Focus Flow", "Indie Discoveries",
             "Rainy Day Acoustic", "Workout Energy", "Chill Electronic", "Summer Throwbacks", "Deep Focus",
             "Feel-Good Indie", "Dreamy Synthpop"]
GENRES = ["Indie Pop", "Synthwave", "Dream Pop", "Folk", "Electronic", "Alternative", "Acoustic", "Lo-Fi",
          "Soul", "Jazz", "Ambient", "Rock"]
USER = ("Sam Rivera", "@samrivera")

# Server strings in the fixtures were recorded in German.
UI = {
    "Aus deiner Mediathek": "From your library", "EINSCHLIESSLICH DEINER IMPORTIERTEN PLAYLISTS": "INCLUDING YOUR PLAYLISTS",
    "Mehr": "More", "Weniger": "Less", "Alle abspielen": "Play all", "Alle anzeigen": "Show all", "Alle": "All",
    "Coverversionen und Remixe": "Covers and remixes", "Das könnte dir auch gefallen": "You might also like",
    "Das könnte Fans auch gefallen": "Fans might also like", "Empfohlene Playlists": "Recommended playlists",
    "Ähnliche Interpreten": "Similar artists", "Ähnliche Titel": "Similar songs", "Über den Interpreten": "About the artist",
    "Neue Alben und Singles": "New albums and singles", "Neue Musikvideos": "New music videos", "Neu": "New",
    "Neu entdecken": "Discover", "Angesagt": "Trending", "Beliebt": "Popular", "Charts": "Charts",
    "Stimmungen\u00a0& Genres": "Moods & genres", "Top-Songs": "Top songs", "Alben": "Albums", "Album": "Album",
    "Single": "Single", "Singles\u00a0& EPs": "Singles & EPs", "Playlist": "Playlist", "Playlists": "Playlists",
    "Videos": "Videos", "Liveauftritte": "Live performances", "Weitere Auftritte": "More appearances",
    "Raritäten": "Rarities", "MEHR VON": "MORE FROM", "Mix": "Mix", "Zufallsmix": "Shuffle", "Zufallsmix an": "Shuffle on",
    "Abonnieren": "Subscribe", "Abonniert": "Subscribed", "Abo beenden": "Unsubscribe", "Abbrechen": "Cancel",
    "Speichern": "Save", "Wiedergeben": "Play", "Startseite": "Home", "Verlauf": "History", "Musik": "Music",
    "Podcasts": "Podcasts", "Kommentare": "Comments", "Info": "About", "Songtext": "Lyrics",
    "Nächster Titel": "Up next", "Neue Playlist": "New playlist", "Lieblingssongs": "Liked music",
    "Automatische Playlist": "Auto playlist", "Nicht verfügbar": "Unavailable", "Wiedergabe über": "Playing from",
    "Zu hören in": "Heard in", "Einschlafen": "Sleep", "Entspannung": "Relax", "Traurig": "Sad", "Romantik": "Romance",
    "Power": "Energize", "Party": "Party", "Arbeitsweg": "Commute", "Gute Laune": "Feel good",
    "Konzentration": "Focus", "Workout": "Workout", "Chillig": "Chill", "Winter": "Winter", "Unbeschwerter Pop\u00a0& Rock": "Easygoing pop & rock",
    "YouTube Music": "Demo Music", " und ": " and ", " • ": " • ", " & ": " & ", ", ": ", ",
    "Album anzeigen": "Go to album", "Als Nächstes abspielen": "Play next", "An Kurzwahl anpinnen": "Pin to speed dial",
    "Aus Kurzwahl entfernen": "Remove from speed dial", "Aus Mediathek entfernen": "Remove from library",
    "Aus Verlauf entfernen": "Remove from history", "In Mediathek speichern": "Save to library",
    "In die Wiedergabeliste": "Add to queue", "Künstlerseite anzeigen": "Go to artist",
    "Mitwirkende an Song anzeigen": "View song credits", "Mix starten": "Start mix", "Teilen": "Share",
    "Zu Playlist hinzufügen": "Save to playlist", "Das Element wurde aus deinem Verlauf entfernt.": "Removed from history.",
    "Weiter": "Next", "Zurück": "Back", "Kurzwahl": "Speed dial", "Vor Kurzem angehört": "Recently played", "Musik, die ich mag": "Liked music",
    "Heute": "Today", "Gestern": "Yesterday", "Letzte Woche": "Last week",
    "Titel wird als Nächstes wiedergegeben": "Song plays next", "Titel wurde der Wiedergabeliste hinzugefügt": "Song added to queue",
    "Künstler": "Artists", "Community-Playlists": "Community playlists", "Angesagte Playlists": "Featured playlists",
    "Profile": "Profiles", "Titel": "Songs", "Video": "Video", "Noch mal anhören": "Listen again", "Mehr Ergebnisse": "More results",
    "Weitere Informationen zu diesen Ergebnissen": "About these results", "Mediathek": "Library", "Downloads": "Downloads",
    "Uploads": "Uploads", "Folgen": "Episodes", "Abo für ": "Unsubscribe from ", " beenden?": "?",
    "Top-Künstler": "Top artists", "Tägliche Charts": "Daily charts", "Wöchentliche Charts": "Weekly charts",
    "Land auswählen": "Choose country", "Argentinien": "Argentina", "Deutschland": "Germany", "Frankreich": "France",
    "Global": "Global", "Sortieren nach": "Sort by", "A bis Z": "A to Z", "Z bis A": "Z to A",
    "Zuletzt gespeichert": "Recently saved",
}

# Real names that some older fixtures still carry; the demo replaces them like the placeholders.
REAL_NAMES = {
    "Coldplay": "artist", "Clocks": "song", "Fix You": "song", "The Scientist": "song", "Viva La Vida": "song",
    "Viva La Vida (Live)": "song", "Yellow": "song", "A Sky Full of Stars (Live at River Plate)": "song",
    "Coldplay - BEST SONGS - TOP 10": "playlist", "Coldplay - Greatest Hits": "playlist",
}
BIO = ("An invented band for the demo mode of YTM for Windows. Four friends, one van and a lot of synthesizers, "
       "writing songs about night drives, small towns and the sea.")
NUMBER_WORDS = [("Mrd.", "B"), ("Mio.", "M"), ("Tsd.", "K"), ("Titel", "songs"), ("Aufrufe", "views"),
                ("Wiedergaben", "plays"), ("Abonnenten", "subscribers"), ("Zuschauer/Monat", "monthly audience"),
                ("Minuten", "minutes"), ("Minute", "minute"), ("Stunden", "hours"), ("Likes", "likes")]

PLACEHOLDER_ROLES = [
    (re.compile(r"^(Beispiel|Eintrag) \d+$|^Erster Song$"), "song"),
    (re.compile(r"^(Künstler [A-Z]|Kanal [A-Z]|Nutzer \d+)$"), "artist"),
    (re.compile(r"^(Eigene Playlist \d+|Playlist \d+|Roadtrip|Chill)$"), "playlist"),
    (re.compile(r"^(Ein Album|Das Album)$"), "album"),
    (re.compile(r"^Genre \d+$"), "genre"),
    (re.compile(r"^Info \d+$"), "info"),
]

LYRICS = """Headlights on the empty road
Counting signals as they glow
Every mile a little slower
Every song a little closer

We were running from the morning
Chasing echoes through the rain
And the city kept on calling
Every corner knows your name

Oh, the midnight signals
Burning bright and blue
Oh, the midnight signals
Leading me to you

Radio is playing softly
Static humming in the dark
Somewhere out beyond the river
There's a light that knows my heart"""


class Faker:
    """Gives each original name a stable invented one; songs in filled-up copies get new names."""

    def __init__(self):
        self.maps = {}
        self.used = {}

    def name(self, role, original, copy_index=0):
        pool = {"song": SONGS, "artist": ARTISTS, "album": ALBUMS, "playlist": PLAYLISTS, "genre": GENRES}[role]
        key = (role, original, copy_index if role in ("song", "playlist") else 0)
        if key not in self.maps:
            n = self.used.get(role, 0)
            self.used[role] = n + 1
            self.maps[key] = pool[n % len(pool)] + ("" if n < len(pool) else f" {n // len(pool) + 1}")
        return self.maps[key]


def role_of_endpoint(run):
    nav = run.get("navigationEndpoint") or {}
    if "watchEndpoint" in nav:
        return "song"
    browse = nav.get("browseEndpoint") or {}
    page = (((browse.get("browseEndpointContextSupportedConfigs") or {}).get("browseEndpointContextMusicConfig") or {})
            .get("pageType", ""))
    bid = browse.get("browseId", "")
    if "ARTIST" in page or "USER_CHANNEL" in page or bid.startswith("UC"):
        return "artist"
    if "ALBUM" in page or bid.startswith("MPRE"):
        return "album"
    if "PLAYLIST" in page or bid.startswith(("VL", "PL", "RD")):
        return "playlist"
    return None


def translate(text):
    if text in UI:
        return UI[text]
    if text in ("Max Muster",):
        return USER[0]
    if text == "@maxmuster":
        return USER[1]
    if "Wikipedia" in text or len(text) > 120:
        return BIO
    if "creativecommons" in text or "Creative Commons" in text or "wikipedia.org" in text or text == ")":
        return ""
    if not re.search(r"\d", text):
        return None
    out = text
    for de, en in NUMBER_WORDS:
        out = out.replace(de, en)
    if out != text:
        return re.sub(r"(\d),(\d)", r"\1.\2", out).replace("\u00a0", " ").replace(" M ", "M ").replace(" B ", "B ").replace(" K ", "K ")
    return None


class Transformer:
    def __init__(self, faker, covers, audit):
        self.faker = faker
        self.covers = covers
        self.audit = audit
        self.copy_index = 0

    def text(self, value, role=None):
        if role is None:
            role = REAL_NAMES.get(value)
        if role is None:
            for pattern, r in PLACEHOLDER_ROLES:
                if pattern.match(value):
                    role = r
                    break
        if role == "info":
            return "Playlist • Demo Music"
        if role in ("song", "artist", "album", "playlist", "genre"):
            if role == "artist" and value in ("Max Muster",):
                return USER[0]
            if re.fullmatch(r"[\d:.,\s]+|\s*[•&,]\s*|\s*", value):
                return value
            return self.faker.name(role, value, self.copy_index)
        translated = translate(value)
        if translated is not None:
            return translated
        if self.copy_index and re.fullmatch(r"\d{1,2}:\d\d", value):
            rnd = random.Random(f"{value}-{self.copy_index}")
            return f"{rnd.randint(2, 4)}:{rnd.randint(0, 59):02d}"
        if not re.fullmatch(r"[\d:.,\s]*|\s*[•&,]\s*", value):
            self.audit.add(value)
        return value

    def walk(self, node):
        if isinstance(node, list):
            return [self.walk(x) for x in node]
        if not isinstance(node, dict):
            return node
        if "__copy" in node:
            previous, self.copy_index = self.copy_index, node["__copy"]
            result = self.walk({k: v for k, v in node.items() if k != "__copy"})
            self.copy_index = previous
            return result
        out = {}
        for key, value in node.items():
            if key == "runs" and isinstance(value, list):
                out[key] = self.runs(value)
            elif key in ("text", "simpleText", "content", "title") and isinstance(value, str):
                out[key] = self.text(value)
            elif key in ("thumbnails", "sources") and isinstance(value, list) and all("url" in x for x in value):
                out[key] = [self.thumb(t) for t in value]
            elif key == "query" and isinstance(value, str):
                out[key] = ARTISTS[0]
            elif key == "urlEndpoint" and isinstance(value, dict):
                out[key] = value | {"url": "https://example.com/"}
            elif key == "videoId" and isinstance(value, str) and self.copy_index:
                out[key] = f"demo{self.copy_index:02d}{value}"[:11]
            elif key in ("accessibilityData", "accessibility", "trackingParams", "serializedShareEntity"):
                continue
            else:
                out[key] = self.walk(value)
        return out

    def runs(self, runs):
        # The sanitized fixtures replaced every part of a subtitle with "Info n" and lost the separators between
        # them: keep only the first of such parts that follow each other without a separator
        out = []
        for r in runs:
            placeholder = isinstance(r.get("text"), str) and re.fullmatch(r"Info \d+", r["text"])
            if placeholder and out and not re.fullmatch(r"\s*[•&,]\s*", out[-1].get("text", "")):
                continue
            out.append(self.run(r))
        return out

    def run(self, run):
        run = self.walk({k: v for k, v in run.items() if k != "text"}) | {"text": run.get("text", "")}
        if isinstance(run["text"], str):
            run["text"] = self.text(run["text"], role_of_endpoint(run))
        return run

    def thumb(self, t):
        url = t.get("url", "")
        base = url.split("=")[0] + f"#{self.copy_index}"
        index = int(hashlib.sha1(base.encode()).hexdigest(), 16) % len(self.covers)
        return t | {"url": self.covers[index]}


def add_playlist_covers(node):
    """Gives the playlists of the library a cover; the fixture has them without one."""
    for x in node if isinstance(node, list) else node.values() if isinstance(node, dict) else []:
        add_playlist_covers(x)
    item = node.get("musicTwoRowItemRenderer") if isinstance(node, dict) else None
    browse_id = item.get("navigationEndpoint", {}).get("browseEndpoint", {}).get("browseId") if item else None
    if browse_id and "thumbnailRenderer" not in item:
        thumbnails = [{"url": f"https://example.com/{browse_id}", "width": 192, "height": 192}]
        item["thumbnailRenderer"] = {"musicThumbnailRenderer": {"thumbnail": {"thumbnails": thumbnails}}}


def grow(node, size):
    """Fills up song lists (album, playlist, queue, history) to `size` items with marked copies of the first item."""
    if isinstance(node, list):
        for x in node:
            grow(x, size)
        return
    if not isinstance(node, dict):
        return
    for key, value in node.items():
        if key in ("musicShelfRenderer", "musicPlaylistShelfRenderer", "playlistPanelRenderer", "gridRenderer") \
                and isinstance(value, dict):
            items = value.get("items" if key == "gridRenderer" else "contents")
            if isinstance(items, list) and items:
                # The library grid starts with "New playlist"; its last item is a real playlist.
                template = items[-1] if key == "gridRenderer" else items[0]
                items.extend(dict(copy.deepcopy(template), __copy=i) for i in range(len(items), size))
        grow(value, size)


def png(path, size, pixel):
    raw = bytearray()
    for y in range(size):
        raw.append(0)
        for x in range(size):
            raw.extend(pixel(x / size, y / size))

    def chunk(tag, data):
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)

    path.write_bytes(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", size, size, 8, 2, 0, 0, 0))
                     + chunk(b"IDAT", zlib.compress(bytes(raw), 9)) + chunk(b"IEND", b""))


def cover(path, seed):
    """An abstract cover in one of three styles: soft lights, a sunset over stripes, or diagonal bands."""
    rnd = random.Random(seed)
    hue = rnd.random()
    c1 = colorsys.hls_to_rgb(hue, 0.35 + rnd.random() * 0.2, 0.55 + rnd.random() * 0.4)
    c2 = colorsys.hls_to_rgb((hue + 0.12 + rnd.random() * 0.3) % 1, 0.15 + rnd.random() * 0.25, 0.5 + rnd.random() * 0.4)
    accent = colorsys.hls_to_rgb((hue + 0.5) % 1, 0.7, 0.8)
    style = seed % 3
    circles = [(rnd.random(), rnd.random(), 0.15 + rnd.random() * 0.3, 0.35 + rnd.random() * 0.45) for _ in range(3)]
    sun = (0.3 + rnd.random() * 0.4, 0.35 + rnd.random() * 0.15, 0.18 + rnd.random() * 0.1)
    bands = 4 + rnd.randrange(4)

    def mix(a, b, k):
        return tuple(a[i] * (1 - k) + b[i] * k for i in range(3))

    def pixel(x, y):
        color = mix(c1, c2, (x + y) / 2)
        if style == 0:
            for cx, cy, radius, strength in circles:
                d = ((x - cx) ** 2 + (y - cy) ** 2) ** 0.5
                if d < radius:
                    color = mix(color, accent, strength * (1 - d / radius) ** 1.5)
        elif style == 1:
            cx, cy, radius = sun
            if ((x - cx) ** 2 + (y - cy) ** 2) ** 0.5 < radius and y < 0.62:
                color = mix(accent, (1, 1, 1), 0.25 * (1 - y))
            if y >= 0.62:
                color = mix(c2, (0, 0, 0), 0.35) if int((y - 0.62) * 40) % 3 else mix(accent, c2, 0.5)
        else:
            k = int((x * 0.6 + y) * bands) % 2
            color = mix(color, accent, 0.35 if k else 0.0)
        return bytes(int(max(0, min(1, v)) * 255) for v in color)

    png(path, 256, pixel)


def main():
    if len(sys.argv) < 2:
        print(__doc__)
        sys.exit(1)
    out = Path(sys.argv[1]).resolve()
    (out / "covers").mkdir(parents=True, exist_ok=True)
    covers = []
    for i in range(24):
        p = out / "covers" / f"cover{i:02d}.png"
        if not p.exists():
            cover(p, i * 7919 + 13)
        covers.append(p.as_uri())

    audit = set()
    files = {  # demo file <- fixture, list size
        "home.json": ("home.json", 0), "album.json": ("album_save.json", 11), "playlist.json": ("playlist.json", 14),
        "next.json": ("next.json", 14), "related.json": ("related.json", 0), "explore.json": ("explore.json", 0),
        "library_playlists.json": ("library_playlists.json", 7), "account_account_menu.json": ("account_menu.json", 0),
        "player.json": ("player.json", 0), "history.json": ("history.json", 12),
        "artist.json": ("artist.json", 0), "search.json": ("search_all.json", 0),
        "browse_FEmusiccharts.json": ("charts.json", 0), "browse_FEmusiclikedvideos.json": ("library_titles.json", 12),
    }
    for name, (fixture, size) in files.items():
        t = Transformer(Faker(), covers, audit)  # names are unique within a page
        data = json.loads((FIXTURES / fixture).read_text(encoding="utf-8"))
        if name == "library_playlists.json":
            add_playlist_covers(data)
        if size:
            grow(data, size)
        data = t.walk(data)
        if "videoDetails" in data:
            data["videoDetails"]["title"] = SONGS[0]
        if name == "album.json":
            header = (data["contents"]["twoColumnBrowseResultsRenderer"]["tabs"][0]["tabRenderer"]["content"]
                      ["sectionListRenderer"]["contents"][0]["musicResponsiveHeaderRenderer"])
            header["title"]["runs"][0]["text"] = ALBUMS[0]
            header["secondSubtitle"]["runs"] = [{"text": f"{size} songs"}, {"text": " • "}, {"text": "38 minutes"}]
        (out / name).write_text(json.dumps(data, ensure_ascii=False), encoding="utf-8")

    lyrics = json.loads((FIXTURES / "lyrics.json").read_text(encoding="utf-8"))
    shelf = lyrics["contents"]["sectionListRenderer"]["contents"][0]["musicDescriptionShelfRenderer"]
    shelf["description"]["runs"][0]["text"] = LYRICS.replace("\n", "\r\n")
    shelf["footer"]["runs"][0]["text"] = "Source: demo lyrics"
    (out / "lyrics.json").write_text(json.dumps(lyrics, ensure_ascii=False), encoding="utf-8")

    # The same lyrics with time stamps, a line every four seconds; the app fills in the length of the song
    synced = "\n".join(f"[{(i * 4 + 6) // 60:02}:{(i * 4 + 6) % 60:02}.00] {line}"
                       for i, line in enumerate(LYRICS.split("\n")))
    (out / "lrclib.json").write_text(json.dumps({"syncedLyrics": synced}), encoding="utf-8")

    print(f"Demo data written to {out}")
    if "--audit" in sys.argv:
        print("Texts left as they were:")
        for s in sorted(audit):
            print("  " + repr(s))


if __name__ == "__main__":
    main()
