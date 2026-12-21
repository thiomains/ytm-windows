# Security policy

## Reporting a vulnerability

Please do not open a public issue for a security problem. Report it privately in one of these ways:

- Use [GitHub private vulnerability reporting](https://github.com/thiomains/ytm-windows/security/advisories/new).
- Or send an email to security@tlcz.de.

Describe what you found, how to reproduce it and what an attacker could do. You can expect a first answer within 7 days. Please give us reasonable time to fix the problem before you make it public.

## What is in scope

The app handles the cookies of a Google account, so these matter most:

- Leaking or logging cookies, tokens or `session.bin`
- Weaknesses in how the session is stored (Windows DPAPI) or renewed
- Weaknesses in how yt-dlp is downloaded and verified
- Anything that lets a web page or a stream URL run code or read local files

## What is not in scope

- Changes or breakage on the side of YouTube or Google, and the use of undocumented APIs as such (see the notice in the README)
- Problems that need an attacker who already controls your Windows account

## Supported versions

Only the latest release and `main` get security fixes.

## For everyone

Never post a cookie header, `session.bin`, `dumps/` or a log file in an issue. If you did, sign out of the app, change your Google password and remove the post.
