"""yt-dlp plugin of YTM for Windows: prepares everything a song needs before the song is known.

The app starts yt-dlp with the address "ytmwindows:". This extractor downloads the client config and the player
script, makes sure the parsed player script is on disk (parsing takes Node about a second), and then waits for the
real address on standard input. If yt-dlp changes and the preparation fails, the song is still resolved, only slower.
"""
import sys

from yt_dlp.extractor.common import InfoExtractor


class YtmWindowsIE(InfoExtractor):
    _VALID_URL = r'ytmwindows:'
    _CLIENT = 'tv_downgraded'

    def _real_extract(self, url):
        youtube = self._downloader.get_info_extractor('Youtube')
        try:
            self._prepare(youtube)
        except Exception as e:
            # The app writes lines with this prefix to its log
            sys.stderr.write(f'ytm-windows: preparation failed: {type(e).__name__}: {e}\n')
            sys.stderr.flush()

        address = sys.stdin.readline().strip()
        jar = self._downloader.cookiejar
        self._downloader.params['cookiefile'] = None  # already loaded into the jar, do not write it back at the end
        if not address:
            sys.exit(0)  # the app was closed or no longer needs this process

        # The cookie file is written just before the address. Forget the cookies of the preparation and sign in.
        jar.clear()
        if jar.filename:
            jar.load()
        youtube._ready = False
        return self.url_result(address, 'Youtube')

    def _prepare(self, youtube):
        from yt_dlp.extractor.youtube.jsc._builtin.ejs import EJSBaseJCP
        from yt_dlp.extractor.youtube.jsc.provider import JsChallengeRequest, JsChallengeType, NChallengeInput

        # Off in yt-dlp because the files (5 MB per player version) pile up; the app deletes old ones
        EJSBaseJCP._ENABLE_PREPROCESSED_PLAYER_CACHE = True

        youtube.initialize()
        download = youtube._download_ytcfg
        config = download(self._CLIENT, 'prepare')
        player_url = youtube._construct_player_url(
            player_id=youtube._extract_player_info(youtube._extract_player_url(config, raw=True)),
            variant=youtube._DEFAULT_PLAYER_JS_VARIANT_BY_STS_SUFFIX[
                youtube._get_default_ytcfg(self._CLIENT)['FORCE_STS_SUFFIX']])
        youtube._extract_signature_timestamp('prepare', player_url)  # downloads the player script
        youtube._download_ytcfg = lambda client, video_id: (
            config if client == self._CLIENT else download(client, video_id))

        if not self.cache.load(EJSBaseJCP._CACHE_SECTION, f'player:{player_url}'):
            # Any challenge will do, the parsed player script is saved along the way
            youtube._jsc_director.bulk_solve([
                JsChallengeRequest(JsChallengeType.N, NChallengeInput(player_url, ['abcdefghijklmnop']))])
