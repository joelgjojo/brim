#!/usr/bin/env python3
"""Brim for Linux (beta) — edge controls for your touchpad.  https://github.com/joelgjojo/brim

Click and slide along the touchpad edges:
  right edge -> volume, left edge -> brightness, bottom edge -> seek (on release),
  top corners -> click shortcuts (config.json).

How it works (no dependencies, X11 and Wayland):
  Brim grabs the touchpad's evdev device and re-creates it as an identical virtual
  touchpad through /dev/uinput, passing every event through untouched — except edge
  clicks, which it swallows (and it holds the pointer still while you slide).
  Volume/brightness/mute/arrows are sent from a second virtual keyboard, so your
  desktop handles them exactly like real media keys (with its own on-screen popup).
  If Brim stops for any reason, the kernel releases the grab and the touchpad works as normal.

Usage:  brim.py [--device /dev/input/eventN] [--config PATH] [--list] [--verbose]
"""
from __future__ import annotations

import argparse
import errno
import fcntl
import glob
import json
import os
import select
import shlex
import signal
import struct
import subprocess
import sys
import time

VERSION = "0.1.0"

# ----------------------------------------------------------------------------- kernel ABI

EV_SYN, EV_KEY, EV_REL, EV_ABS, EV_MSC = 0, 1, 2, 3, 4
SYN_REPORT, SYN_DROPPED = 0, 3
BTN_LEFT = 0x110
BTN_TOUCH = 0x14A
ABS_X, ABS_Y = 0x00, 0x01
ABS_MT_SLOT, ABS_MT_POSITION_X, ABS_MT_POSITION_Y, ABS_MT_TRACKING_ID = 0x2F, 0x35, 0x36, 0x39
INPUT_PROP_POINTER, INPUT_PROP_DIRECT, INPUT_PROP_BUTTONPAD = 0, 1, 2
ABS_CNT, KEY_CNT, MSC_CNT = 0x40, 0x300, 0x08
BUS_VIRTUAL = 0x06

EVENT = "llHHi"  # struct input_event: timeval, type, code, value (native sizes)
EVENT_SIZE = struct.calcsize(EVENT)
PROXY_PHYS = b"brim-proxy"
KEYS_NAME = "Brim virtual keyboard"


def _IOC(direction, typ, nr, size):
    return (direction << 30) | (size << 16) | (ord(typ) << 8) | nr


def _IO(typ, nr):
    return _IOC(0, typ, nr, 0)


def _IOW(typ, nr, size):
    return _IOC(1, typ, nr, size)


def _IOR(typ, nr, size):
    return _IOC(2, typ, nr, size)


EVIOCGID = _IOR("E", 0x02, 8)
EVIOCGRAB = _IOW("E", 0x90, 4)


def EVIOCGNAME(n): return _IOC(2, "E", 0x06, n)
def EVIOCGPHYS(n): return _IOC(2, "E", 0x07, n)
def EVIOCGPROP(n): return _IOC(2, "E", 0x09, n)
def EVIOCGBIT(ev, n): return _IOC(2, "E", 0x20 + ev, n)
def EVIOCGABS(code): return _IOR("E", 0x40 + code, 24)


UI_DEV_CREATE = _IO("U", 1)
UI_DEV_DESTROY = _IO("U", 2)
UI_DEV_SETUP = _IOW("U", 3, 92)    # struct uinput_setup
UI_ABS_SETUP = _IOW("U", 4, 28)    # struct uinput_abs_setup
UI_SET_EVBIT = _IOW("U", 100, 4)
UI_SET_KEYBIT = _IOW("U", 101, 4)
UI_SET_ABSBIT = _IOW("U", 103, 4)
UI_SET_MSCBIT = _IOW("U", 104, 4)
UI_SET_PHYS = _IOW("U", 108, struct.calcsize("P"))  # argument is a char pointer
UI_SET_PROPBIT = _IOW("U", 110, 4)

KEY = {
    "esc": 1, "escape": 1, "1": 2, "2": 3, "3": 4, "4": 5, "5": 6, "6": 7, "7": 8, "8": 9, "9": 10, "0": 11,
    "-": 12, "=": 13, "backspace": 14, "delete": 14, "tab": 15,
    "q": 16, "w": 17, "e": 18, "r": 19, "t": 20, "y": 21, "u": 22, "i": 23, "o": 24, "p": 25, "[": 26, "]": 27,
    "return": 28, "enter": 28, "ctrl": 29, "a": 30, "s": 31, "d": 32, "f": 33, "g": 34, "h": 35, "j": 36, "k": 37,
    "l": 38, ";": 39, "'": 40, "`": 41, "shift": 42, "\\": 43, "z": 44, "x": 45, "c": 46, "v": 47, "b": 48, "n": 49,
    "m": 50, ",": 51, ".": 52, "/": 53, "alt": 56, "space": 57,
    "f1": 59, "f2": 60, "f3": 61, "f4": 62, "f5": 63, "f6": 64, "f7": 65, "f8": 66, "f9": 67, "f10": 68,
    "f11": 87, "f12": 88, "printscreen": 99, "print": 99, "home": 102, "up": 103, "pageup": 104, "left": 105,
    "right": 106, "end": 107, "down": 108, "pagedown": 109, "insert": 110, "forwarddelete": 111, "del": 111,
    "mute": 113, "volumedown": 114, "volumeup": 115, "super": 125, "win": 125, "meta": 125,
    "playpause": 164, "brightnessdown": 224, "brightnessup": 225,
}
MODIFIERS = {
    "ctrl": 29, "control": 29, "cmd": 29, "command": 29, "shift": 42, "alt": 56, "opt": 56, "option": 56,
    "super": 125, "win": 125, "windows": 125, "meta": 125,
}


def ioctl_buf(fd, req, size):
    buf = bytearray(size)
    fcntl.ioctl(fd, req, buf, True)
    return bytes(buf)


def bits(buf):
    return [i for i in range(len(buf) * 8) if buf[i // 8] & (1 << (i % 8))]


# ----------------------------------------------------------------------------- logging

LOG_PATH = os.path.join(os.environ.get("XDG_STATE_HOME", os.path.expanduser("~/.local/state")), "brim", "brim.log")
VERBOSE = False


def log(msg):
    line = time.strftime("%Y-%m-%d %H:%M:%S ") + msg
    print(line, file=sys.stderr, flush=True)
    try:
        os.makedirs(os.path.dirname(LOG_PATH), exist_ok=True)
        if os.path.exists(LOG_PATH) and os.path.getsize(LOG_PATH) > 512 * 1024:
            os.remove(LOG_PATH)
        with open(LOG_PATH, "a") as f:
            f.write(line + "\n")
    except OSError:
        pass


# ----------------------------------------------------------------------------- devices

class Device:
    """An evdev device and what it can do."""

    def __init__(self, path):
        self.path = path
        self.fd = os.open(path, os.O_RDONLY | os.O_NONBLOCK)
        self.name = ioctl_buf(self.fd, EVIOCGNAME(256), 256).split(b"\0")[0].decode(errors="replace")
        try:
            self.phys = ioctl_buf(self.fd, EVIOCGPHYS(256), 256).split(b"\0")[0]
        except OSError:
            self.phys = b""
        self.id = struct.unpack("4H", ioctl_buf(self.fd, EVIOCGID, 8))
        self.props = set(bits(ioctl_buf(self.fd, EVIOCGPROP(4), 4)))
        self.evbits = set(bits(ioctl_buf(self.fd, EVIOCGBIT(0, 4), 4)))
        self.keys = bits(ioctl_buf(self.fd, EVIOCGBIT(EV_KEY, KEY_CNT // 8), KEY_CNT // 8)) if EV_KEY in self.evbits else []
        self.msc = bits(ioctl_buf(self.fd, EVIOCGBIT(EV_MSC, 1), 1)) if EV_MSC in self.evbits else []
        self.abs = {}
        if EV_ABS in self.evbits:
            for code in bits(ioctl_buf(self.fd, EVIOCGBIT(EV_ABS, ABS_CNT // 8), ABS_CNT // 8)):
                self.abs[code] = struct.unpack("6i", ioctl_buf(self.fd, EVIOCGABS(code), 24))  # value,min,max,fuzz,flat,res

    @property
    def is_touchpad(self):
        return (ABS_MT_POSITION_X in self.abs and ABS_MT_POSITION_Y in self.abs and BTN_LEFT in self.keys
                and BTN_TOUCH in self.keys and INPUT_PROP_DIRECT not in self.props
                and self.phys != PROXY_PHYS and not self.name.startswith("Brim "))

    def grab(self, on=True):
        fcntl.ioctl(self.fd, EVIOCGRAB, 1 if on else 0)

    def close(self):
        try:
            os.close(self.fd)
        except OSError:
            pass


def find_touchpads():
    found = []
    for path in sorted(glob.glob("/dev/input/event*"), key=lambda p: int(p.rsplit("event", 1)[1])):
        try:
            d = Device(path)
        except OSError:
            continue
        if d.is_touchpad:
            found.append(d)
        else:
            d.close()
    # Prefer built-in clickpads.
    found.sort(key=lambda d: (INPUT_PROP_BUTTONPAD not in d.props, d.path))
    return found


class Uinput:
    """A virtual input device."""

    def __init__(self, name, bustype=BUS_VIRTUAL, vendor=0, product=0, version=1, phys=None,
                 keys=(), abs_info=None, props=(), msc=()):
        self.fd = os.open("/dev/uinput", os.O_WRONLY | os.O_NONBLOCK)
        if keys:
            fcntl.ioctl(self.fd, UI_SET_EVBIT, EV_KEY)
            for k in keys:
                fcntl.ioctl(self.fd, UI_SET_KEYBIT, k)
        if abs_info:
            fcntl.ioctl(self.fd, UI_SET_EVBIT, EV_ABS)
            for code, info in abs_info.items():
                fcntl.ioctl(self.fd, UI_SET_ABSBIT, code)
                fcntl.ioctl(self.fd, UI_ABS_SETUP, struct.pack("HH6i", code, 0, *info))
        if msc:
            fcntl.ioctl(self.fd, UI_SET_EVBIT, EV_MSC)
            for m in msc:
                fcntl.ioctl(self.fd, UI_SET_MSCBIT, m)
        for p in props:
            fcntl.ioctl(self.fd, UI_SET_PROPBIT, p)
        if phys:
            fcntl.ioctl(self.fd, UI_SET_PHYS, phys + b"\0")
        fcntl.ioctl(self.fd, UI_DEV_SETUP, struct.pack("4H80sI", bustype, vendor, product, version, name.encode()[:79], 0))
        fcntl.ioctl(self.fd, UI_DEV_CREATE)

    @classmethod
    def clone(cls, dev):
        bus, vendor, product, version = dev.id
        return cls(dev.name, bus, vendor, product, version, phys=PROXY_PHYS, keys=dev.keys,
                   abs_info=dev.abs, props=dev.props, msc=dev.msc)

    @classmethod
    def keyboard(cls):
        return cls(KEYS_NAME, keys=sorted(set(KEY.values())))

    def write(self, events):
        if events:
            os.write(self.fd, b"".join(struct.pack(EVENT, 0, 0, t, c, v) for t, c, v in events))

    def tap(self, code, modifiers=(), repeat=1):
        ev = [(EV_KEY, m, 1) for m in modifiers]
        if ev:
            ev.append((EV_SYN, SYN_REPORT, 0))
        for _ in range(repeat):
            ev += [(EV_KEY, code, 1), (EV_SYN, SYN_REPORT, 0), (EV_KEY, code, 0), (EV_SYN, SYN_REPORT, 0)]
        ev += [(EV_KEY, m, 0) for m in reversed(modifiers)]
        if modifiers:
            ev.append((EV_SYN, SYN_REPORT, 0))
        self.write(ev)

    def close(self):
        try:
            fcntl.ioctl(self.fd, UI_DEV_DESTROY)
        except OSError:
            pass
        os.close(self.fd)


# ----------------------------------------------------------------------------- config

def config_path():
    return os.path.join(os.environ.get("XDG_CONFIG_HOME", os.path.expanduser("~/.config")), "brim", "config.json")


DEFAULTS = {
    "enabled": True,
    "edgeWidth": 0.10,        # left/right strip width (fraction of touchpad width)
    "bottomHeight": 0.12,     # bottom (timeline) strip height
    "cornerSize": 0.15,       # top corners
    "stepDistance": 0.045,    # finger travel per volume/brightness key press
    "scrubStepDistance": 0.035,  # finger travel per arrow key when seeking
    "swapSides": False,
    "corners": {
        "topLeft": {"1": {"type": "mute"}},
        "topRight": {
            "1": {"type": "keys", "key": "printscreen"},   # screenshot
            "2": {"type": "keys", "key": "super"},         # activities / app launcher
        },
    },
}


def load_config(path):
    cfg = json.loads(json.dumps(DEFAULTS))
    try:
        if not os.path.exists(path):
            os.makedirs(os.path.dirname(path), exist_ok=True)
            with open(path, "w") as f:
                json.dump(DEFAULTS, f, indent=2)
            return cfg
        with open(path) as f:
            user = json.load(f)
        for k, v in user.items():
            if k in cfg:
                cfg[k] = v
        corners = user.get("corners", {})
        cfg["corners"] = {"topLeft": corners.get("topLeft", {}), "topRight": corners.get("topRight", {})} if corners else DEFAULTS["corners"]
    except (OSError, ValueError) as e:
        log(f"config.json has an error, using defaults: {e}")
    def clamp(k, lo, hi):
        try:
            cfg[k] = min(max(float(cfg[k]), lo), hi)
        except (TypeError, ValueError):
            cfg[k] = DEFAULTS[k]
    clamp("edgeWidth", 0.04, 0.3); clamp("bottomHeight", 0.04, 0.3); clamp("cornerSize", 0.05, 0.4)
    clamp("stepDistance", 0.01, 0.3); clamp("scrubStepDistance", 0.01, 0.3)
    return cfg


# ----------------------------------------------------------------------------- actions

def run_action(action, keys):
    t = str(action.get("type", "")).lower()
    try:
        if t == "mute":
            keys.tap(KEY["mute"])
        elif t == "playpause":
            keys.tap(KEY["playpause"])
        elif t == "keys":
            name = str(action.get("key", "")).lower()
            if name not in KEY:
                log(f"unknown key in action {action}")
                return
            mods = []
            for m in action.get("modifiers", []) or []:
                if str(m).lower() in MODIFIERS:
                    mods.append(MODIFIERS[str(m).lower()])
                else:
                    log(f"unknown modifier {m}")
            keys.tap(KEY[name], mods)
        elif t in ("app", "run"):
            value = action.get("value")
            if value:
                subprocess.Popen(shlex.split(os.path.expanduser(value)), start_new_session=True,
                                 stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        elif t == "url":
            value = action.get("value")
            if value:
                browser = action.get("browser")
                cmd = [browser, value] if browser else ["xdg-open", value]
                subprocess.Popen(cmd, start_new_session=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        elif t == "shortcut":
            log('"shortcut" actions are macOS-only; use "run" on Linux')
        else:
            log(f"unknown action type {t}")
    except OSError as e:
        log(f"action {action} failed: {e}")


# ----------------------------------------------------------------------------- gestures

NONE, BRIGHTNESS, VOLUME, TIMELINE, CORNER_LEFT, CORNER_RIGHT = range(6)


class Engine:
    """Same rules as the Mac app: one finger that *landed* in a zone + a physical click.
    The click, drags and release are swallowed; the pointer is held still while sliding."""

    def __init__(self, dev, proxy, keys, cfg):
        self.proxy, self.keys, self.cfg = proxy, keys, cfg
        xi, yi = dev.abs[ABS_MT_POSITION_X], dev.abs[ABS_MT_POSITION_Y]
        self.xmin, self.xspan = xi[1], max(1, xi[2] - xi[1])
        self.ymin, self.yspan = yi[1], max(1, yi[2] - yi[1])
        self.slot = 0
        self.slots = {}          # slot -> {"id", "x", "y"}; id -1 = empty. Positions persist like the kernel's,
                                 # which won't resend a value that didn't change since the last finger in that slot.
        self.touches = {}        # tracking id -> {"start": (x, y), "cur": (x, y)}
        self.frame = []
        self.swallowing = False
        self.slide = None        # dict(zone, id, anchor, left, emitted)
        self.corner_down = NONE
        self.freeze = False      # hold the pointer still until all fingers lift
        self.known_ids = set()   # tracking ids already seen before the current frame (while frozen)
        self.pending_corner, self.corner_clicks, self.corner_deadline = NONE, 0, None

    # -- zones (normalised 0..1, origin top-left)
    def zone(self, p):
        c, e, b = self.cfg["cornerSize"], self.cfg["edgeWidth"], self.cfg["bottomHeight"]
        x, y = p
        corners = self.cfg["corners"]
        if y < c:
            if x < c and corners.get("topLeft"):
                return CORNER_LEFT
            if x > 1 - c and corners.get("topRight"):
                return CORNER_RIGHT
        if y > 1 - b:
            return TIMELINE
        if x < e:
            return VOLUME if self.cfg["swapSides"] else BRIGHTNESS
        if x > 1 - e:
            return BRIGHTNESS if self.cfg["swapSides"] else VOLUME
        return NONE

    def still_inside(self, p, s):
        slack = 1.6
        if s["zone"] == TIMELINE:
            return p[1] > 1 - self.cfg["bottomHeight"] * slack
        e = self.cfg["edgeWidth"] * slack
        return p[0] < e if s["left"] else p[0] > 1 - e

    def norm(self, x, y):
        return ((x - self.xmin) / self.xspan, (y - self.ymin) / self.yspan)

    # -- event intake
    def feed(self, t, c, v):
        if t == EV_SYN and c == SYN_REPORT:
            self.end_frame()
        elif t == EV_SYN and c == SYN_DROPPED:
            log("events dropped by the kernel; resetting")
            self.frame = []
            self.reset()
        else:
            self.frame.append((t, c, v))

    def end_frame(self):
        frame, self.frame = self.frame, []
        out = []
        button = None
        slot = self.slot
        for t, c, v in frame:
            if t == EV_ABS:
                if c == ABS_MT_SLOT:
                    slot = v
                elif c == ABS_MT_TRACKING_ID:
                    self.slots.setdefault(slot, {"id": -1, "x": 0, "y": 0})["id"] = v
                elif c in (ABS_MT_POSITION_X, ABS_MT_POSITION_Y):
                    self.slots.setdefault(slot, {"id": -1, "x": 0, "y": 0})["x" if c == ABS_MT_POSITION_X else "y"] = v
            elif t == EV_KEY and c == BTN_LEFT:
                button = v

        # Touches by tracking id, with where each one landed.
        alive = {}
        for s in self.slots.values():
            if s["id"] < 0:
                continue
            p = self.norm(s["x"], s["y"])
            prev = self.touches.get(s["id"])
            alive[s["id"]] = {"start": prev["start"] if prev else p, "cur": p}
        self.touches = alive

        swallow_button = False
        if button == 1:
            swallow_button = self.mouse_down()
        elif button == 0:
            swallow_button = self.mouse_up()
        self.update()

        # Rebuild the frame for the virtual touchpad.
        slot = self.slot
        for t, c, v in frame:
            if t == EV_ABS and c == ABS_MT_SLOT:
                slot = v
            if t == EV_KEY and c == BTN_LEFT and swallow_button:
                continue
            if self.freeze and t == EV_ABS:
                if c in (ABS_X, ABS_Y):
                    continue
                if c in (ABS_MT_POSITION_X, ABS_MT_POSITION_Y):
                    sid = self.slots.get(slot, {}).get("id", -1)
                    if sid >= 0 and sid in self.known_ids:
                        continue  # hold this finger still
            out.append((t, c, v))
        self.slot = slot
        if self.freeze:
            self.known_ids |= set(self.touches)  # new fingers move for one frame, then freeze too
            if not self.touches:
                self.freeze = False
                self.known_ids = set()
        if out:
            out.append((EV_SYN, SYN_REPORT, 0))
            self.proxy.write(out)

    # -- clicks. Return True to swallow.
    def mouse_down(self):
        if self.swallowing:
            log("missed button-up, resetting stale gesture")
            self.reset()
        if not self.cfg.get("enabled", True) or len(self.touches) != 1:
            return False
        tid, t = next(iter(self.touches.items()))
        z = self.zone(t["start"])
        if z == NONE or self.zone(t["cur"]) != z:
            return False
        self.swallowing = True
        if z in (CORNER_LEFT, CORNER_RIGHT):
            self.corner_down = z
        else:
            self.slide = {"zone": z, "id": tid, "anchor": t["cur"], "left": t["cur"][0] < 0.5, "emitted": 0}
            self.freeze = True
            self.known_ids = set(self.touches)
        return True

    def mouse_up(self):
        if not self.swallowing:
            return False
        self.swallowing = False
        if self.slide:
            self.end_slide(cancelled=False)
        if self.corner_down != NONE:
            corner, self.corner_down = self.corner_down, NONE
            self.register_corner_click(corner)
        return True

    def reset(self):
        if self.slide:
            self.end_slide(cancelled=True)
        self.corner_down = NONE
        self.swallowing = False

    # -- sliding
    def update(self):
        s = self.slide
        if not s:
            return
        t = self.touches.get(s["id"])
        if t is None:
            self.end_slide(cancelled=False)  # finger lifted
            return
        if not self.still_inside(t["cur"], s):
            self.end_slide(cancelled=True)
            return
        if s["zone"] == TIMELINE:
            delta, step = t["cur"][0] - s["anchor"][0], self.cfg["scrubStepDistance"]
        else:
            delta, step = s["anchor"][1] - t["cur"][1], self.cfg["stepDistance"]  # up = more
        target = int(delta / step)
        diff = target - s["emitted"]
        if diff == 0:
            return
        s["emitted"] = target
        if s["zone"] == VOLUME:
            self.keys.tap(KEY["volumeup" if diff > 0 else "volumedown"], repeat=abs(diff))
        elif s["zone"] == BRIGHTNESS:
            self.keys.tap(KEY["brightnessup" if diff > 0 else "brightnessdown"], repeat=abs(diff))
        if VERBOSE:
            log(f"zone {s['zone']} step {target}")

    def end_slide(self, cancelled):
        s, self.slide = self.slide, None
        if not s or s["zone"] != TIMELINE or cancelled or s["emitted"] == 0:
            return
        # The jump happens on release: one arrow key per step to the front app.
        self.keys.tap(KEY["right" if s["emitted"] > 0 else "left"], repeat=abs(s["emitted"]))

    # -- corners
    def corner_actions(self, corner):
        return self.cfg["corners"].get("topLeft" if corner == CORNER_LEFT else "topRight", {}) or {}

    def register_corner_click(self, corner):
        if self.pending_corner != corner:
            self.corner_clicks = 0
        self.pending_corner = corner
        self.corner_clicks += 1
        counts = [int(k) for k in self.corner_actions(corner) if str(k).isdigit()] or [1]
        if self.corner_clicks >= max(counts):
            self.fire_corner()
        else:
            self.corner_deadline = time.monotonic() + 0.32

    def fire_corner(self):
        corner, count = self.pending_corner, self.corner_clicks
        self.pending_corner, self.corner_clicks, self.corner_deadline = NONE, 0, None
        action = self.corner_actions(corner).get(str(count))
        if action:
            run_action(action, self.keys)

    def timeout(self):
        if self.corner_deadline is None:
            return None
        return max(0.0, self.corner_deadline - time.monotonic())

    def tick(self):
        if self.corner_deadline is not None and time.monotonic() >= self.corner_deadline:
            self.fire_corner()


# ----------------------------------------------------------------------------- main loop

RELOAD = False


def on_hup(*_):
    global RELOAD
    RELOAD = True


def serve(dev, cfg_path):
    global RELOAD
    cfg = load_config(cfg_path)
    keys = Uinput.keyboard()
    proxy = None
    try:
        dev.grab(True)
        proxy = Uinput.clone(dev)
        log(f"Brim {VERSION} running on {dev.name} ({dev.path})")
        engine = Engine(dev, proxy, keys, cfg)
        pending = b""
        while True:
            if RELOAD:
                RELOAD = False
                engine.reset()
                engine.cfg = load_config(cfg_path)
                log("settings reloaded")
            r, _, _ = select.select([dev.fd], [], [], engine.timeout())
            if r:
                try:
                    data = os.read(dev.fd, EVENT_SIZE * 64)
                except BlockingIOError:
                    data = None  # spurious wake-up, nothing to read yet
                if data == b"":
                    raise OSError(errno.ENODEV, "touchpad went away")
                pending += data or b""
                n = len(pending) // EVENT_SIZE
                for i in range(n):
                    _, _, t, c, v = struct.unpack_from(EVENT, pending, i * EVENT_SIZE)
                    engine.feed(t, c, v)
                pending = pending[n * EVENT_SIZE:]
            engine.tick()
    finally:
        try:
            dev.grab(False)
        except OSError:
            pass
        if proxy:
            proxy.close()
        keys.close()


def main():
    global VERBOSE
    ap = argparse.ArgumentParser(description="Brim for Linux — edge controls for your touchpad")
    ap.add_argument("--device", help="touchpad event device, e.g. /dev/input/event5 (default: auto)")
    ap.add_argument("--config", default=config_path(), help="path to config.json")
    ap.add_argument("--list", action="store_true", help="list detected touchpads and exit")
    ap.add_argument("--verbose", action="store_true")
    ap.add_argument("--version", action="version", version=f"Brim {VERSION}")
    args = ap.parse_args()
    VERBOSE = args.verbose

    signal.signal(signal.SIGHUP, on_hup)
    signal.signal(signal.SIGTERM, lambda *_: sys.exit(0))

    if args.list:
        pads = find_touchpads()
        for d in pads:
            print(f"{d.path}\t{d.name}\t{'clickpad' if INPUT_PROP_BUTTONPAD in d.props else 'buttons'}")
        if not pads:
            print("No touchpad found (or no permission to read /dev/input — see the README).")
        return

    if not os.access("/dev/uinput", os.W_OK):
        log("Can't write /dev/uinput. Run the installer (it adds a udev rule), or see the README.")
        sys.exit(1)

    while True:
        try:
            dev = Device(args.device) if args.device else (find_touchpads() or [None])[0]
        except OSError as e:
            dev = None
            log(f"can't open {args.device}: {e}")
        if dev is None:
            log("No touchpad found (or no permission to read it). Retrying in 5 s…")
            time.sleep(5)
            continue
        try:
            serve(dev, args.config)
        except OSError as e:
            log(f"touchpad stopped ({e}); looking again in 2 s")
            time.sleep(2)
        finally:
            dev.close()


if __name__ == "__main__":
    try:
        main()
    except KeyboardInterrupt:
        pass
