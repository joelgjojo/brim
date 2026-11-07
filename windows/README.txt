Brim for Windows (beta) — edge controls for your touchpad
https://github.com/joelgjojo/brim

HOW TO USE
  Right edge   click, hold and slide up/down  -> volume (Windows volume popup)
  Left edge    click, hold and slide up/down  -> screen brightness (laptop screens)
  Bottom edge  scrub (seek) the video in the front app:
                 1. play a video and click on it once so it's in front
                 2. click and hold on the bottom edge
                 3. slide right = forward, left = back (a pill shows e.g. "+30s", 5 s per step)
                 4. let go -> the video jumps. Slide out of the strip first to cancel.
               Works with YouTube/Netflix/most sites in Chrome or Edge and players that seek with
               the arrow keys. Some players (e.g. VLC) need Shift/Alt/Ctrl+arrows and may ignore it.
  Top corners  click or tap -> top-left: mute; top-right: 1x Snipping Tool, 2x Task View
  Hold Shift+Alt while sliding for finer steps.
  The middle of the touchpad works exactly as before.

RUN IT
  Double-click Brim.exe. It lives in the system tray (click ^ next to the clock).
  If SmartScreen says "Windows protected your PC": More info -> Run anyway.
  Tray menu -> Start with Windows, to launch it at login.

SETTINGS
  Tray menu -> Edit Settings... opens %APPDATA%\Brim\config.json. Save, then Reload Settings.

NEEDS
  Windows 10 or 11 and a Precision Touchpad
  (Settings -> Bluetooth & devices -> Touchpad says "Your PC has a precision touchpad").

SOMETHING WRONG?
  Tray menu -> Open Log, and paste it into an issue on GitHub.

UNINSTALL
  Tray menu -> Quit Brim (untick Start with Windows first if you turned it on),
  then delete %LOCALAPPDATA%\Programs\Brim (or wherever you unzipped it) and the Brim Start menu shortcut.

Free and open source, MIT license. Inspired by MacEdge.
