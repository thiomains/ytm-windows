"""Shortens raw InnerTube recordings to test fixtures and removes personal data.

Usage: python sanitize.py <raw folder> <fixture folder> [fixture name ...]
Expects the files of the dump tool in the raw folder, including _account.json and
_library_playlists.json (only for recognizing personal data, they are never written).
With names (e.g. search_all.json) only these fixtures are written; missing raw files
of the start page are then skipped when recognizing the user's own playlists.
"""
import json, re, sys
from pathlib import Path

raw, out = Path(sys.argv[1]), Path(sys.argv[2])
only = set(sys.argv[3:])

def load(name): return json.loads((raw / name).read_text(encoding='utf-8'))
def load_opt(name): return load(name) if (raw / name).exists() else {}

def find_all(o, key, acc=None):
    acc = [] if acc is None else acc
    if isinstance(o, dict):
        for k, v in o.items():
            if k == key: acc.append(v)
            else: find_all(v, key, acc)
    elif isinstance(o, list):
        for i in o: find_all(i, key, acc)
    return acc

def text(o):
    if isinstance(o, dict):
        if 'simpleText' in o: return o['simpleText']
        if 'runs' in o: return ''.join(r.get('text', '') for r in o['runs'])
        if 'content' in o: return o['content']
    return ''

# ---------- recognize personal data ----------
acc = find_all(load('_account.json'), 'activeAccountHeaderRenderer')[0]
name = text(acc['accountName'])
handle = text(acc.get('channelHandle', {}))
photo_ids = {re.sub(r'=.*$', '', t['url']).rsplit('/', 1)[-1] for t in acc['accountPhoto']['thumbnails']}

replacements = {}  # Zeichenkette -> Platzhalter
own_channels = set()
for r in find_all(load('_library_playlists.json'), 'musicTwoRowItemRenderer') + find_all(load_opt('home.json'), 'musicTwoRowItemRenderer'):
    for run in r.get('subtitle', {}).get('runs', []):
        be = run.get('navigationEndpoint', {}).get('browseEndpoint', {})
        if run.get('text') == name and be.get('browseId', '').startswith('UC'):
            own_channels.add(be['browseId'])
for i, ch in enumerate(sorted(own_channels)):
    replacements[ch] = f'UCmaxmuster{i:013d}'

own_playlists = set()
for f in ['_library_playlists.json', 'home.json', 'home_continuation.json', 'home_chip.json']:
    for r in find_all(load_opt(f), 'musicTwoRowItemRenderer'):
        sub = r.get('subtitle', {}).get('runs', [])
        if any(run.get('navigationEndpoint', {}).get('browseEndpoint', {}).get('browseId') in own_channels for run in sub):
            bid = r.get('navigationEndpoint', {}).get('browseEndpoint', {}).get('browseId', '')
            if bid.startswith('VLPL'): own_playlists.add(bid[2:])
for i, pl in enumerate(sorted(own_playlists, key=len, reverse=True)):
    replacements[pl] = f'PLeigene{i:03d}'

DROP = {
    'responseContext', 'trackingParams', 'clickTrackingParams', 'loggingContext', 'frameworkUpdates',
    'microformat', 'accessibility', 'accessibilityData', 'accessibilityPlayData', 'accessibilityPauseData',
    'subscribeAccessibility', 'unsubscribeAccessibility', 'loggingDirectives', 'visitorData',
    'videoReporting', 'queueContextParams', 'shareEndpoint', 'facepile', 'hack', 'background',
    'playerParams', 'serializedShareEntity', 'onLongPress',
    'playlistEditParams', 'queueNavigationEndpoint', 'shuffleToggleButton', 'contentsMultiSelectable',
    'multiSelectCheckbox', 'musicQueueConfig', 'menuButton',
    # Look of the play button, irrelevant for tests
    'playIcon', 'pauseIcon', 'playingIcon', 'iconColor', 'backgroundColor', 'activeBackgroundColor',
    'loadingIndicatorColor', 'iconLoadingColor', 'activeScaleFactor', 'buttonSize', 'rippleTarget',
}
TOKEN_KEYS = {'feedbackToken', 'addToLibraryFeedbackToken', 'removeFromLibraryFeedbackToken',
              'undoToken', 'acceptToken', 'serializedContextData'}
ITEM_KEYS = {'musicTwoRowItemRenderer', 'musicResponsiveListItemRenderer', 'lockupViewModel',
             'playlistPanelVideoWrapperRenderer', 'playlistPanelVideoRenderer', 'searchSuggestionRenderer',
             'musicMultiRowListItemRenderer', 'automixPreviewVideoRenderer', 'musicNavigationButtonRenderer'}
cont_counter = [0]
cont_map = {}

def placeholder_cont(v):
    if v not in cont_map:
        cont_counter[0] += 1
        cont_map[v] = f'CONT_{cont_counter[0]}'
    return cont_map[v]

keep_menus = [False]  # keep menus (feedback fixture of the start page)

def clean(o, limit, key=None):
    if isinstance(o, dict):
        res = {}
        for k, v in o.items():
            if k in DROP and not (keep_menus[0] and k == 'menuButton'): continue
            if k in TOKEN_KEYS and isinstance(v, str):
                res[k] = v if v.startswith('FEEDBACK_') else 'TOKEN'; continue
            if k == 'continuation' and isinstance(v, str): res[k] = placeholder_cont(v); continue
            if k == 'token' and isinstance(v, str): res[k] = placeholder_cont(v); continue
            if k == 'menuRenderer' and not keep_menus[0]:
                # Menu entries are very large; keep only the buttons at the top (like)
                res[k] = clean({'topLevelButtons': v.get('topLevelButtons', [])}, limit, k); continue
            if k == 'thumbnails' and isinstance(v, list) and len(v) > 2:
                v = [v[0], v[-1]]
            if k == 'sources' and isinstance(v, list) and len(v) > 2:
                v = [v[0], v[-1]]
            res[k] = clean(v, limit, k)
        return res
    if isinstance(o, list):
        items = [x for x in o if isinstance(x, dict) and set(x) & ITEM_KEYS]
        if key in ('contents', 'items') and len(items) > limit:
            keep, n = [], 0
            for x in o:
                if isinstance(x, dict) and set(x) & ITEM_KEYS:
                    n += 1
                    if n > limit: continue
                keep.append(x)
            o = keep
        return [clean(x, limit, key) for x in o]
    if isinstance(o, str):
        return scrub(o)
    return o

def scrub(s):
    for a, b in replacements.items():
        s = s.replace(a, b)
    if name and name in s: s = s.replace(name, 'Max Muster')
    if handle and handle in s: s = s.replace(handle, '@maxmuster')
    if any(p in s for p in photo_ids): s = 'https://yt3.ggpht.com/PROFILBILD=s88'
    return s

def section_list(d):
    return find_all(d, 'sectionListRenderer') or find_all(d, 'sectionListContinuation')

def rename_own_playlists(data):
    # Replace playlist names chosen by the user with neutral titles
    for r in find_all(data, 'musicTwoRowItemRenderer') + find_all(data, 'musicResponsiveListItemRenderer'):
        bid = find_all(r.get('navigationEndpoint', {}), 'browseId') or find_all(r, 'browseId')
        if bid and bid[0][2:] in own_playlists:
            n = sorted(own_playlists).index(bid[0][2:]) + 1
            for t in find_all(r.get('title', {}), 'runs') + find_all(r.get('flexColumns', [{}])[:1], 'runs'):
                for run in t: run['text'] = f'Eigene Playlist {n}'

def wanted(name): return not only or name in only

def write(name, data, limit=4):
    if not wanted(name): return
    rename_own_playlists(data)
    data = clean(data, limit)
    s = json.dumps(data, ensure_ascii=False, indent=1)
    # Final check: nothing personal may be left
    for bad in [name_ for name_ in (acc_name_check, handle) if name_] + list(own_channels) + list(own_playlists) + list(photo_ids):
        assert bad not in s, f'{name}: still contains {bad!r}'
    assert not re.search(r'[\w.+-]+@(gmail|googlemail|outlook|hotmail|icloud|gmx|web)\.', s), f'{name}: email address?'
    (out / name).write_text(s + '\n', encoding='utf-8')
    print(f'{name}: {len(s)//1024} KB')

acc_name_check = name

def keep_sections(d, pred):
    for sl in section_list(d):
        if 'contents' in sl:
            sl['contents'] = [c for i, c in enumerate(sl['contents']) if pred(i, c)]
    return d

# Start page: speed dial + two shelves
if wanted('home.json'): write('home.json', keep_sections(load('home.json'), lambda i, c: i < 3), limit=6)
if wanted('home_continuation.json'): write('home_continuation.json', keep_sections(load('home_continuation.json'), lambda i, c: i < 2), limit=3)
if wanted('home_chip.json'): write('home_chip.json', keep_sections(load('home_chip.json'), lambda i, c: i < 3), limit=3)

# Search "All": leave out profiles/podcasts of other people, only a few single hits
def search_pred():
    seen = [0]
    def pred(i, c):
        r = find_all(c, 'musicResponsiveListItemRenderer')
        if 'itemSectionRenderer' in c and len(r) == 1 and 'musicShelfRenderer' not in c['itemSectionRenderer']['contents'][0]:
            cols = r[0].get('flexColumns', [])
            sub = text(cols[1]['musicResponsiveListItemFlexColumnRenderer']['text']) if len(cols) > 1 else ''
            if sub.startswith(('Profil', 'Folge', 'Podcast')): return False
            seen[0] += 1
            return seen[0] <= 8
        return True
    return pred
if wanted('search_all.json'): write('search_all.json', keep_sections(load('search_all.json'), search_pred()), limit=3)
if wanted('search_songs.json'): write('search_songs.json', load('search_songs.json'), limit=4)
if wanted('artist.json'): write('artist.json', load('artist.json'), limit=3)

# ---------- Search (2E) ----------
# Keep only the test terms in the history, earlier searches of the account are dropped
TEST_QUERIES = {'coldplay', 'colplay yelow', 'coldpaly', 'coldplay parachutes album', 'viva la vida coldplay',
                'adel helo', 'metalica enter sandman', 'beatels', 'linkin prak numb'}
def only_test_history(d):
    for sh in find_all(d, 'musicShelfRenderer'):
        sh['contents'] = [c for c in sh.get('contents', []) if 'historySuggestionRenderer' not in c
                          or text(c['historySuggestionRenderer'].get('suggestion')).lower() in TEST_QUERIES]
    return d
if wanted('search_suggestions.json'): write('search_suggestions.json', only_test_history(load('search_suggestions.json')), limit=20)
if wanted('search_suggestions_empty.json'): write('search_suggestions_empty.json', only_test_history(load('search_suggestions_empty.json')), limit=20)

for f in ['search_top_song.json', 'search_top_album.json', 'search_corrected.json', 'search_did_you_mean.json']:
    if wanted(f): write(f, keep_sections(load(f), search_pred()), limit=3)
for f, raw_name in [('search_filter_titel.json', None), ('search_filter_titel_continuation.json', None),
                    ('search_filter_videos.json', None), ('search_filter_alben.json', None),
                    ('search_filter_kuenstler.json', 'search_filter_künstler.json'),
                    ('search_filter_communityplaylists.json', None), ('search_filter_angesagteplaylists.json', None)]:
    if wanted(f): write(f, load(raw_name or f), limit=3)

# Profiles of other people: neutralize names and handles, only two entries
def neutral_profiles(d):
    n = 0
    for r in find_all(d, 'musicResponsiveListItemRenderer'):
        n += 1
        cols = r.get('flexColumns', [])
        for run in find_all(cols[:1], 'runs'):
            for x in run: x['text'] = f'Profil {n}'
        for run in find_all(cols[1:2], 'runs'):
            for x in run:
                if x.get('text', '').startswith('@'): x['text'] = f'@profil{n}'
        for t in find_all(r, 'thumbnails'):
            for x in t: x['url'] = f'https://yt3.ggpht.com/PROFIL{n}=s120'
        for e in find_all(r, 'browseEndpoint'):
            if e.get('browseId', '').startswith('UC'): e['browseId'] = f'UCprofil{n:014d}'
    return d
if wanted('search_filter_profile.json'): write('search_filter_profile.json', neutral_profiles(load('search_filter_profile.json')), limit=2)

# ---------- Artist page (2F) ----------
# "More" page with the albums of a public artist (from `dumps browse more_albums MPAD… <params>`)
if wanted('artist_albums.json'): write('artist_albums.json', load('more_albums.json'), limit=6)

# Profile of someone else's account: neutralize name, channel, images and playlist names
def neutral_profile(d):
    header = d['header']['musicVisualHeaderRenderer']
    who = text(header['title'])
    channel = find_all(header, 'channelId')[0]
    replacements[channel] = 'UCprofil00000000000001'
    replacements[who] = 'Profil 1'
    for t in find_all(d, 'thumbnails'):
        for x in t: x['url'] = 'https://yt3.ggpht.com/PROFIL1=s120'
    playlists = sorted(set(re.findall(r'PL[\w-]{16,}', json.dumps(d))), key=len, reverse=True)
    for n, pl in enumerate(playlists, 1): replacements[pl] = f'PLfremd{n:03d}'
    for n, r in enumerate(find_all(d, 'musicTwoRowItemRenderer'), 1):
        for run in r.get('title', {}).get('runs', []): run['text'] = f'Playlist {n}'
    return d
if wanted('profile.json'): write('profile.json', neutral_profile(load('profile1.json')), limit=3)

# Album header with the save button ("In library"), album of a public artist
if wanted('album_save.json'): write('album_save.json', load('album_save.json'), limit=2)

# Playlist of an album (playlist?list=OLAK…): songs without a page header
if wanted('album_playlist.json'): write('album_playlist.json', load('linkalbum.json'), limit=2)

if wanted('next.json'):
  nxt = load('next.json')
  for tab in find_all(nxt, 'tabRenderer'):
      if 'sectionListRenderer' in tab.get('content', {}): tab.pop('content')  # Kommentare
  write('next.json', nxt, limit=5)
if wanted('next_continuation.json'): write('next_continuation.json', load('next_continuation.json'), limit=3)
if wanted('playlist_liked.json'): write('playlist_liked.json', load('playlist_liked.json'), limit=3)

# ---------- Lyrics and related songs (3A.6/3A.7, from `dumps track <videoId>`) ----------
# The lyrics are protected by copyright: only placeholder lines, structure (\r\n, empty lines) and source stay
def placeholder_lyrics(d):
    for r in find_all(d, 'musicDescriptionShelfRenderer'):
        for run in r['description']['runs']:
            stanzas = run['text'].split('\r\n\r\n')
            run['text'] = '\r\n\r\n'.join('\r\n'.join(f'Zeile {s + 1}.{l + 1}' for l in range(len(st.split('\r\n'))))
                                         for s, st in enumerate(stanzas[:3]))
    return d
if wanted('lyrics.json'): write('lyrics.json', placeholder_lyrics(load('lyrics.json')), limit=3)
# Community playlists of other people: neutralize titles, creators and images
def neutral_community(d):
    n = 0
    for shelf in find_all(d, 'musicCarouselShelfRenderer'):
        for r in find_all(shelf.get('contents', []), 'musicTwoRowItemRenderer'):
            runs = r.get('subtitle', {}).get('runs', [])
            if not any(x.get('text') == 'Playlist' for x in runs) or any(x.get('text') == 'YouTube Music' for x in runs):
                continue
            n += 1
            for run in r.get('title', {}).get('runs', []): run['text'] = f'Playlist {n}'
            for x in runs:
                if x.get('text') not in ('Playlist', ' • ') and 'Aufrufe' not in x.get('text', ''): x['text'] = f'Nutzer {n}'
            for t in find_all(r, 'thumbnails'):
                for x in t: x['url'] = f'https://i.ytimg.com/PLAYLIST{n}=s226'
            for e in find_all(r, 'browseEndpoint'):
                if e.get('browseId', '').startswith('UC'): e['browseId'] = f'UCnutzer{n:014d}'
            for pl in set(re.findall(r'PL[\w-]{16,}', json.dumps(r))): replacements[pl] = f'PLfremd{n:03d}'
    return d
if wanted('related.json'): write('related.json', neutral_community(load('related.json')), limit=3)
# Song without lyrics (instrumental): the "Lyrics" tab is unselectable, the page is a message
if wanted('lyrics_none.json'): write('lyrics_none.json', load('lyrics_none.json'))
if wanted('next_no_lyrics.json'):
  nxt = load('next_no_lyrics.json')
  for tab in find_all(nxt, 'tabRenderer'):
      if 'sectionListRenderer' in tab.get('content', {}): tab.pop('content')  # Kommentare
  write('next_no_lyrics.json', nxt, limit=2)

# ---------- Manage playlists (3B, from `dumps playlists`) ----------
# The test playlist is deleted afterwards; replace its ID anyway. The dialog contains all of the user's playlists:
# titles and covers reveal the taste in music and are neutralized, only "Liked music" stays.
if (raw / 'playlist_create.json').exists():
    replacements[load('playlist_create.json')['playlistId']] = 'PLtestliste01'
def neutral_targets(d):
    n = 0
    for r in find_all(d, 'playlistAddToOptionRenderer'):
        if r.get('playlistId') == 'LM': continue
        n += 1
        replacements.setdefault(r['playlistId'], f'PLziel{n:03d}')
        for run in r.get('title', {}).get('runs', []): run['text'] = f'Playlist {n}'
        for t in find_all(r, 'thumbnails'):
            for x in t: x['url'] = f'https://i.ytimg.com/PLAYLIST{n}=s120'
    # "Recent" at the top of the dialog: the same playlists once more as tiles
    for top in find_all(d, 'topShelf'):
        for m, r in enumerate(find_all(top, 'musicTwoRowItemRenderer'), 1):
            for run in r.get('title', {}).get('runs', []): run['text'] = f'Neueste {m}'
            for t in find_all(r, 'thumbnails'):
                for x in t: x['url'] = f'https://i.ytimg.com/NEUESTE{m}=s120'
    return d
if wanted('playlist_add_dialog.json'): write('playlist_add_dialog.json', neutral_targets(load('playlist_add_dialog_after.json')), limit=10)
for f in ['playlist_create.json', 'playlist_own.json', 'playlist_edit_add.json', 'playlist_edit_add_duplicate.json',
          'playlist_edit_meta.json']:
    if wanted(f): write(f, load(f), limit=6)

# ---------- Pin to speed dial, not interested (3B.6, from `dumps browse home_now FEmusic_home`) ----------
# Menus stay; titles, subtitles, images and all IDs of the items are neutralized (taste in music),
# feedback tokens get distinguishable placeholders.
def neutral_home_feedback(d):
    d = keep_sections(d, lambda i, c: i < 3)
    for m, h in enumerate(find_all(d, 'musicCarouselShelfBasicHeaderRenderer'), 1):
        for part in ('title', 'strapline'):
            for run in h.get(part, {}).get('runs', []):
                if run.get('text') not in ('Kurzwahl', 'Song-Mixe'): run['text'] = f'Regal {m}'
    return neutralize_items(d)

def neutralize_items(d):
    """Replaces titles, subtitles, images, IDs, feedback tokens and params that carry IDs with placeholders in all items."""
    n = 0
    for key in ('lockupViewModel', 'musicTwoRowItemRenderer', 'musicResponsiveListItemRenderer'):
        for r in find_all(d, key):
            n += 1
            title = r.get('metadata', {}).get('lockupMetadataViewModel', {}).get('title')
            if title: title['content'] = f'Eintrag {n}'
            for run in r.get('title', {}).get('runs', []): run['text'] = f'Eintrag {n}'
            for run in r.get('subtitle', {}).get('runs', []):
                if run.get('text', '').strip() not in ('•', ''): run['text'] = f'Info {n}'
            for col in r.get('flexColumns', []):
                for run in find_all(col, 'runs'):
                    for x in run:
                        if x.get('text', '').strip() not in ('•', ''): x['text'] = f'Info {n}'
    for t in find_all(d, 'thumbnails') + find_all(d, 'sources'):
        for x in t:
            if isinstance(x, dict) and 'url' in x: x['url'] = 'https://i.ytimg.com/BILD=s226'
    ids = set()
    for key in ('videoId', 'playlistId', 'browseId', 'addedVideoId', 'channelId'):
        for v in find_all(d, key):
            if isinstance(v, str) and not v.startswith(('FEmusic', 'SPunlimited')) and v not in ('LM', 'VLLM'):
                ids.add(v)
    for i, v in enumerate(sorted(ids, key=len, reverse=True)):
        replacements[v] = (v[:2] if v[:2] in ('UC', 'VL', 'PL', 'MP', 'RD', 'OL') else 'id') + f'fb{i:05d}'
    tokens = {}
    params = {}
    def carries_ids(v):
        # params are base64 protobuf; "Play all" and "Go to album" carry real video/album IDs in them
        import base64, re
        try: raw = base64.urlsafe_b64decode(v.replace('%3D', '=') + '=' * (-len(v.replace('%3D', '=')) % 4))
        except Exception: return False
        if re.search(rb'[A-Za-z0-9_-]{11,}', raw): return True
        return any(carries_ids(m.decode()) for m in re.findall(rb'[A-Za-z0-9_-]{16,}={0,2}', raw))
    def tok(o):
        if isinstance(o, dict):
            for k, v in o.items():
                if k == 'feedbackToken' and isinstance(v, str): o[k] = tokens.setdefault(v, f'FEEDBACK_{len(tokens) + 1}')
                elif k == 'params' and isinstance(v, str) and carries_ids(v): o[k] = params.setdefault(v, f'PARAMS_{len(params) + 1}')
                else: tok(v)
        elif isinstance(o, list):
            for x in o: tok(x)
    tok(d)
    return d
if wanted('home_feedback.json'):
    keep_menus[0] = True
    write('home_feedback.json', neutral_home_feedback(load('home_now.json')), limit=3)
    keep_menus[0] = False

# ---------- Library, history, Explore (session 10) ----------
# Library and history show the account's taste in music: titles, names, images, IDs and tokens are
# neutralized (neutralize_items). Charts, moods and Explore are public but are treated the same way;
# the names of the mood buttons ("Workout", "Chill") stay.
def audit(name, raw_data, out_text):
    """No title, name or ID from the raw recording may survive in the fixture (only controls)."""
    import base64
    bad = set()
    for key in ('musicTwoRowItemRenderer', 'musicResponsiveListItemRenderer'):
        for r in find_all(raw_data, key):
            if not find_all(r, 'browseId') and not find_all(r, 'videoId'): continue  # e.g. the "New playlist" tile
            parts = {k: v for k, v in r.items() if k not in ('menu', 'overlay', 'thumbnailOverlay', 'menuButton')}
            for runs in find_all(parts, 'runs'):
                for run in runs:
                    t = run.get('text', '').strip()
                    if len(t) >= 5 and t != '•': bad.add(t)
    for k in ('videoId', 'playlistId', 'browseId', 'channelId', 'playlistSetVideoId'):
        for v in find_all(raw_data, k):
            if isinstance(v, str) and len(v) >= 10 and not v.startswith(('FEmusic', 'SPunlimited')) and v not in ('LM', 'VLLM'):
                bad.add(v)
    for t in find_all(raw_data, 'feedbackToken'):
        if isinstance(t, str): bad.add(t)
    UI = {'Zufallsmix', 'Neue Playlist', 'Alle abspielen', 'Wiedergabe', 'Mix', 'Abspielen', 'Single', 'Album', 'Playlist', 'Video', 'Musikvideo', 'Charts'}
    leaks = sorted(b for b in bad if b in out_text and b not in UI)
    assert not leaks, f'{name}: raw data in the fixture: {leaks[:5]}'

def neutral_library(d, limit_shelves=None):
    return neutralize_items(d)

def write_neutral(name, raw_name, limit=3, shelves=None, menus=False, post=None):
    if not wanted(name): return
    d = load(raw_name)
    raw_text = json.dumps(d, ensure_ascii=False)
    if shelves: d = keep_sections(d, lambda i, c: i < shelves)
    keep_menus[0] = menus
    d = neutralize_items(d)
    if post: post(d)
    write(name, d, limit=limit)
    keep_menus[0] = False
    audit(name, load(raw_name), (out / name).read_text(encoding='utf-8'))

write_neutral('library_titles.json', 'liked_videos.json')
write_neutral('library_titles_sorted.json', 'liked_sort_az.json')
write_neutral('library_playlists_sorted.json', 'sort_az.json')
write_neutral('library_subscriptions.json', 'subs.json')
write_neutral('history.json', 'history.json', limit=3, shelves=3, menus=True)

# Explore (3D): from `dumps browse explore FEmusic_explore`, `newrel FEmusic_new_releases`, `moods FEmusic_moods_and_genres`,
# `mood_cat FEmusic_moods_and_genres_category <params>`, `post charts_zz browse {"browseId":"FEmusic_charts","formData":…}`
write_neutral('explore.json', 'explore.json')
write_neutral('new_releases.json', 'newrel.json')
write_neutral('new_releases_videos.json', 'newrel_videos.json', limit=4)
write_neutral('moods_and_genres.json', 'moods.json', limit=4)
write_neutral('mood_category.json', 'mood_cat.json')
def few_countries(d):
    # 70 countries are a lot of text: the chosen one, Global and two more are enough
    for menu in find_all(d, 'musicMultiSelectMenuRenderer'):
        keep = []
        for o in menu.get('options', []):
            if 'musicMultiSelectMenuItemRenderer' not in o: continue
            t = text(o['musicMultiSelectMenuItemRenderer']['title'])
            if t in ('Deutschland', 'Global', 'Argentinien', 'Frankreich'): keep.append(o)
        menu['options'] = keep
write_neutral('charts.json', 'charts.json', post=few_countries)
write_neutral('charts_global.json', 'charts_zz.json', post=few_countries)
