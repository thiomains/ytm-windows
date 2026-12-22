"""yt-dlp plugin of YTM for Windows: prepares everything a song needs before the song is known.

The app starts yt-dlp with the address "ytmwindows:". This extractor downloads the client config and the player
script, makes sure the parsed player script is on disk (parsing takes Node about a second), and then waits for the
real address on standard input. If yt-dlp changes and the preparation fails, the song is still resolved, only slower.

With "ytmwindows:many" one process resolves one address after the other, until standard input is closed. It writes
"ytm-windows: ready" to standard output whenever it waits for an address; errors go to standard output as well, so
that they arrive before the next "ready".
"""
import sys

from yt_dlp.extractor.common import InfoExtractor


class YtmWindowsIE(InfoExtractor):
    _VALID_URL = r'ytmwindows:(?P<id>many)?'
    _CLIENT = 'tv_downgraded'

    def _real_extract(self, url):
        youtube = self._downloader.get_info_extractor('Youtube')
        for step in (self._keep_loudness, self._prepare):
            try:
                step(youtube)
            except Exception as e:
                # The app writes lines with this prefix to its log
                sys.stderr.write(f'ytm-windows: {step.__name__} failed: {type(e).__name__}: {e}\n')
                sys.stderr.flush()

        if self._match_id(url):
            return self.playlist_result(self._many(youtube), 'many')
        address = self._next_address(youtube)
        if not address:
            sys.exit(0)  # the app was closed or no longer needs this process
        return self.url_result(address, 'Youtube')

    def _many(self, youtube):
        files = self._downloader._out_files
        files.error = files.out
        while True:
            self._downloader.to_stdout('ytm-windows: ready')
            address = self._next_address(youtube)
            if not address:
                return
            yield self.url_result(address, 'Youtube')

    def _next_address(self, youtube):
        address = sys.stdin.readline().strip()
        jar = self._downloader.cookiejar
        self._downloader.params['cookiefile'] = None  # already loaded into the jar, do not write it back at the end
        if address:
            # The cookie file is written just before the address. Forget the cookies so far and sign in.
            jar.clear()
            if jar.filename:
                jar.load()
            youtube._ready = False
        return address

    def _keep_loudness(self, youtube):
        """YouTube says how loud a song is in the same answer; without this the app has to ask again.

        Take the absolute value (LKFS): loudnessDb compares with -14 for this client and with -7 on YouTube Music.
        """
        ask, extract = youtube._extract_player_response, youtube._real_extract
        found = []

        def ask_and_look(*args, **kwargs):
            response = ask(*args, **kwargs)
            try:
                found.append(response['playerConfig']['audioConfig']['perceptualLoudnessDb'])
            except (KeyError, TypeError):
                pass
            return response

        def extract_and_add(url):
            found.clear()
            info = extract(url)
            if found:
                info['ytm_windows_lkfs'] = found[-1]
            return info

        youtube._extract_player_response = ask_and_look
        youtube._real_extract = extract_and_add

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
