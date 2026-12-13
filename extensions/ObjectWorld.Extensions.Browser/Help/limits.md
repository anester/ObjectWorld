---
id: objectworld.browser/limits
keywords: browser, safety, download, popup, trust, private, profile, cookies, permissions
order: 20
---
# What the browser won't do

The Browser is for showing pages next to your data, not for everything a full browser does.

- **Untrusted worlds** show no pages. The browser says "Web pages are off until you trust this
  world" under the start page; **Load this page** loads it for this session. Safe mode never
  loads pages.
- **Only `http`, `https` and `about:blank`.** `file:`, `javascript:` and other addresses are
  cancelled; links to other programs (`mailto:`, `ms-settings:` …) are refused, and the status bar
  says so.
- **No downloads.** Use **⋯ → Open in default browser** to download.
- **No new windows.** Pop-ups (`window.open`, `target=_blank`) open in the same browser, subject to
  `allowNavigation`.
- **No permissions.** Camera, microphone, location, notifications and clipboard reads are denied
  without asking.
- **No bridge.** Pages can't reach the world's objects or scripts, and scripts can't read pages.
- **Passwords can be saved.** After you sign in, the browser offers to remember the password and
  fills it in next time, on that site only. They are encrypted for your Windows account. A private
  session saves none, and **Clear browsing data** removes them.
- **One profile.** Sign-ins, cookies and saved passwords are shared by every world, and kept in
  `%LOCALAPPDATA%\ObjectWorld\Browser` (or the folder `--browser-data` names). `privateSession`
  keeps nothing after the browser closes. **⋯ → Clear browsing data** clears the shared profile.
- **Always on top.** A web page is a separate window drawn above the canvas: objects placed over a
  browser are hidden behind it in interact mode, and the inspector warns about them. While a Window
  above it overlaps the browser, the browser shows a still picture of its page.
