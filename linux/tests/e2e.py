#!/usr/bin/env python3
"""End-to-end test for Brim on Linux. Needs root and /dev/uinput (CI: `sudo modprobe uinput`).

Creates a fake clickpad with uinput, runs brim.py on it, performs gestures, and checks
  - which keys come out of Brim's virtual keyboard, and
  - what reaches Brim's virtual (proxy) touchpad — i.e. what the desktop would see.
"""
import glob
import json
import os
import subprocess
import sys
import tempfile
import time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.dirname(HERE))
import brim as B  # noqa: E402

MAX = 1000
BTN_TOOL_FINGER = 0x145
KEY_NAMES = {}
for _k, _v in B.KEY.items():
    KEY_NAMES.setdefault(_v, _k)  # first name wins: 'super' not 'meta', 'printscreen' not 'print'


def make_pad():
    abs_info = {
        B.ABS_X: (0, 0, MAX, 0, 0, 10), B.ABS_Y: (0, 0, MAX, 0, 0, 10),
        B.ABS_MT_SLOT: (0, 0, 4, 0, 0, 0),
        B.ABS_MT_POSITION_X: (0, 0, MAX, 0, 0, 10), B.ABS_MT_POSITION_Y: (0, 0, MAX, 0, 0, 10),
        B.ABS_MT_TRACKING_ID: (0, 0, 65535, 0, 0, 0),
    }
    keys = [B.BTN_LEFT, B.BTN_TOUCH, BTN_TOOL_FINGER, 0x14D, 0x14E]
    return B.Uinput("Brimtest Touchpad", bustype=0x18, vendor=0x1234, product=0x5678, keys=keys,
                    abs_info=abs_info, props=[B.INPUT_PROP_POINTER, B.INPUT_PROP_BUTTONPAD])


class Pad:
    def __init__(self, u):
        self.u, self.next_id, self.down_count = u, 100, 0

    def frame(self, ev):
        self.u.write(ev + [(B.EV_SYN, B.SYN_REPORT, 0)])
        time.sleep(0.006)

    def down(self, x, y, slot=0):
        self.next_id += 1
        self.down_count += 1
        ev = [(B.EV_ABS, B.ABS_MT_SLOT, slot), (B.EV_ABS, B.ABS_MT_TRACKING_ID, self.next_id),
              (B.EV_ABS, B.ABS_MT_POSITION_X, x), (B.EV_ABS, B.ABS_MT_POSITION_Y, y)]
        if self.down_count == 1:
            ev += [(B.EV_KEY, B.BTN_TOUCH, 1), (B.EV_KEY, BTN_TOOL_FINGER, 1)]
        self.frame(ev + [(B.EV_ABS, B.ABS_X, x), (B.EV_ABS, B.ABS_Y, y)])

    def move(self, x, y, slot=0):
        self.frame([(B.EV_ABS, B.ABS_MT_SLOT, slot), (B.EV_ABS, B.ABS_MT_POSITION_X, x),
                    (B.EV_ABS, B.ABS_MT_POSITION_Y, y), (B.EV_ABS, B.ABS_X, x), (B.EV_ABS, B.ABS_Y, y)])

    def up(self, slot=0):
        self.down_count -= 1
        ev = [(B.EV_ABS, B.ABS_MT_SLOT, slot), (B.EV_ABS, B.ABS_MT_TRACKING_ID, -1)]
        if self.down_count == 0:
            ev += [(B.EV_KEY, B.BTN_TOUCH, 0), (B.EV_KEY, BTN_TOOL_FINGER, 0)]
        self.frame(ev)

    def click(self, value):
        self.frame([(B.EV_KEY, B.BTN_LEFT, value)])


def find_node(test):
    for path in glob.glob("/dev/input/event*"):
        try:
            d = B.Device(path)
        except OSError:
            continue
        if test(d):
            return d
        d.close()
    return None


def drain(dev):
    out = []
    while True:
        try:
            data = os.read(dev.fd, B.EVENT_SIZE * 256)
        except BlockingIOError:
            break
        for i in range(len(data) // B.EVENT_SIZE):
            _, _, t, c, v = B.struct.unpack_from(B.EVENT, data, i * B.EVENT_SIZE)
            out.append((t, c, v))
    return out


def presses(events):
    """Key names pressed (value 1) on the virtual keyboard."""
    return [KEY_NAMES.get(c, c) for t, c, v in events if t == B.EV_KEY and v == 1]


def buttons(events):
    return [v for t, c, v in events if t == B.EV_KEY and c == B.BTN_LEFT]


def y_moves(events):
    return sum(1 for t, c, v in events if t == B.EV_ABS and c == B.ABS_MT_POSITION_Y)


results = []


def check(name, ok, detail=""):
    results.append(ok)
    print(f"{'PASS' if ok else 'FAIL'}  {name}{'  — ' + detail if detail else ''}", flush=True)


def main():
    if os.geteuid() != 0:
        sys.exit("run as root")
    fake = make_pad()
    time.sleep(0.5)
    pad_dev = find_node(lambda d: d.name == "Brimtest Touchpad" and d.phys != B.PROXY_PHYS)
    assert pad_dev, "fake touchpad didn't appear"
    print(f"fake touchpad: {pad_dev.path}, detected as touchpad: {pad_dev.is_touchpad}")
    check("fake clickpad is detected as a touchpad", pad_dev.is_touchpad)
    pad_dev.close()

    cfg = tempfile.NamedTemporaryFile("w", suffix=".json", delete=False)
    json.dump(B.DEFAULTS, cfg)
    cfg.close()
    logf = open(os.path.join(tempfile.gettempdir(), "brim-e2e.log"), "w+")
    proc = subprocess.Popen([sys.executable, os.path.join(os.path.dirname(HERE), "brim.py"),
                             "--device", pad_dev.path, "--config", cfg.name, "--verbose"], stdout=logf, stderr=logf)
    proxy = keys = None
    for _ in range(50):
        time.sleep(0.1)
        proxy = proxy or find_node(lambda d: d.phys == B.PROXY_PHYS)
        keys = keys or find_node(lambda d: d.name == B.KEYS_NAME)
        if proxy and keys:
            break
    check("Brim creates its virtual touchpad and keyboard", bool(proxy and keys))
    if not (proxy and keys):
        proc.terminate(); logf.seek(0); print(logf.read()); sys.exit(1)
    check("virtual touchpad keeps the real name/ids", proxy.name == "Brimtest Touchpad" and proxy.id[0] == 0x18)

    p = Pad(fake)

    def scenario():
        time.sleep(0.25)
        drain(proxy); drain(keys)

    # 1. Normal click in the middle passes straight through.
    scenario()
    p.down(500, 500); p.click(1); p.click(0); p.up()
    time.sleep(0.2)
    pe, ke = drain(proxy), drain(keys)
    check("middle click reaches the desktop", buttons(pe) == [1, 0], f"buttons={buttons(pe)}")
    check("middle click sends no keys", presses(ke) == [], f"keys={presses(ke)}")

    # 2. Right edge: click, slide up 0.38 → 8 volume steps; click swallowed, pointer held still.
    scenario()
    p.down(950, 700); p.click(1)
    time.sleep(0.1)
    pe_start = drain(proxy)          # landing + click frames
    for y in range(680, 300, -20):
        p.move(950, y)
    time.sleep(0.15)
    pe_mid = drain(proxy)            # only the slide
    p.click(0); p.up()
    time.sleep(0.2)
    pe, ke = pe_start + pe_mid + drain(proxy), drain(keys)
    check("right edge slide up → 8× volume up", presses(ke) == ["volumeup"] * 8, f"keys={presses(ke)}")
    check("edge click never reaches the desktop", buttons(pe) == [], f"buttons={buttons(pe)}")
    check("pointer is held still while sliding", y_moves(pe_mid) == 0, f"y moves forwarded={y_moves(pe_mid)}")

    # 3. Left edge: slide down 0.3 → 6 brightness down.
    scenario()
    p.down(50, 300); p.click(1)
    for y in range(320, 620, 20):
        p.move(50, y)
    p.click(0); p.up()
    time.sleep(0.2)
    ke = drain(keys)
    check("left edge slide down → 6× brightness down", presses(ke) == ["brightnessdown"] * 6, f"keys={presses(ke)}")

    # 4. Bottom edge: slide right 0.38 → 10 steps, sent only on release.
    scenario()
    p.down(300, 950); p.click(1)
    for x in range(320, 700, 20):
        p.move(x, 950)
    time.sleep(0.15)
    before = presses(drain(keys))
    p.click(0); p.up()
    time.sleep(0.2)
    after = presses(drain(keys))
    check("scrub sends nothing until release", before == [], f"keys={before}")
    check("scrub release → 10× right arrow", after == ["right"] * 10, f"keys={after}")

    # 5. Scrub cancelled by sliding up out of the strip.
    scenario()
    p.down(300, 950); p.click(1)
    for x in range(320, 600, 20):
        p.move(x, 950)
    p.move(600, 500)
    p.click(0); p.up()
    time.sleep(0.2)
    check("scrub cancels when the finger leaves the strip", presses(drain(keys)) == [])

    # 6. Top-left corner click → mute (only one action → fires immediately).
    scenario()
    p.down(50, 50); p.click(1); p.click(0); p.up()
    time.sleep(0.2)
    pe, ke = drain(proxy), drain(keys)
    check("top-left click → mute", presses(ke) == ["mute"], f"keys={presses(ke)}")
    check("corner click is swallowed", buttons(pe) == [], f"buttons={buttons(pe)}")

    # 7. Top-right double click → action 2 (super), not action 1.
    scenario()
    p.down(950, 50); p.click(1); p.click(0); time.sleep(0.1); p.click(1); p.click(0); p.up()
    time.sleep(0.5)
    ke = presses(drain(keys))
    check("top-right double click → super only", ke == ["super"], f"keys={ke}")

    # 8. Top-right single click → action 1 after the double-click window.
    scenario()
    p.down(950, 50); p.click(1); p.click(0); p.up()
    time.sleep(0.6)
    ke = presses(drain(keys))
    check("top-right single click → printscreen", ke == ["printscreen"], f"keys={ke}")

    # 9. Two fingers (one on the edge) + click: not a gesture.
    scenario()
    p.down(950, 700, slot=0); p.down(500, 500, slot=1); p.click(1); p.click(0); p.up(slot=1); p.up(slot=0)
    time.sleep(0.2)
    pe, ke = drain(proxy), drain(keys)
    check("two-finger click passes through", buttons(pe) == [1, 0] and presses(ke) == [], f"buttons={buttons(pe)} keys={presses(ke)}")

    # 10. Palm/finger that started in the middle and drifted onto the edge: not a gesture.
    scenario()
    p.down(500, 600)
    for x in range(520, 960, 40):
        p.move(x, 600)
    p.click(1); p.click(0); p.up()
    time.sleep(0.2)
    pe, ke = drain(proxy), drain(keys)
    check("finger that landed in the middle can't trigger the edge", buttons(pe) == [1, 0] and presses(ke) == [], f"buttons={buttons(pe)} keys={presses(ke)}")

    # 11. Pointer works again after a gesture.
    scenario()
    p.down(500, 500)
    for y in range(500, 600, 20):
        p.move(500, y)
    p.up()
    time.sleep(0.2)
    check("pointer moves normally after gestures", y_moves(drain(proxy)) >= 4)

    # 12. Brim exits cleanly and releases the touchpad.
    proc.terminate()
    proc.wait(5)
    time.sleep(0.3)
    gone = find_node(lambda d: d.phys == B.PROXY_PHYS) is None
    check("on quit, the virtual devices are removed", gone)

    logf.seek(0)
    print("\n--- brim log ---\n" + logf.read())
    fake.close()
    print(f"\n{sum(results)}/{len(results)} checks passed")
    sys.exit(0 if all(results) else 1)


if __name__ == "__main__":
    main()
