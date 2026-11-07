namespace Brim;

enum Zone { None, Brightness, Volume, Timeline, CornerLeft, CornerRight }

/// Decides when a click on the touchpad is really an edge gesture, and drives it.
/// Same rules as the Mac version:
///  - exactly one finger, which must have *landed* inside a zone
///  - begins only on a click (mouse down), never on hover or scroll
///  - the click, drags and release are swallowed so apps never see them
///  - sliding out of the strip ends the gesture
/// Windows extra: a quick *tap* on a top corner also counts, because many touchpads can't physically click up there.
/// Coordinates are 0..1 with the origin at the top-left (y grows downward).
sealed class GestureEngine
{
    public BrimConfig Config = new();
    private readonly Touchpad pad;
    private readonly Control ui;
    private readonly Hud hud;

    private sealed class Slide
    {
        public Zone Zone; public int FingerId; public PointF Anchor; public bool OnLeftSide; public int Emitted;
    }

    private Slide? slide;
    private Zone cornerDown = Zone.None;
    public bool IsSwallowing { get; private set; }
    public bool IsSliding => slide != null;

    private Zone pendingCorner = Zone.None;
    private int cornerClicks;
    private readonly System.Windows.Forms.Timer cornerTimer = new() { Interval = 320 };

    public GestureEngine(Touchpad pad, Control ui, Hud hud)
    {
        this.pad = pad; this.ui = ui; this.hud = hud;
        pad.Frame += Update;
        cornerTimer.Tick += (_, _) => FireCorner();
    }

    // ---------- zones ----------

    public Zone ZoneFor(PointF p)
    {
        float e = (float)Config.EdgeWidth, c = (float)Config.CornerSize, b = (float)Config.BottomHeight;
        if (p.Y < c)
        {
            if (p.X < c && Config.Corners.TopLeft.Count > 0) return Zone.CornerLeft;
            if (p.X > 1 - c && Config.Corners.TopRight.Count > 0) return Zone.CornerRight;
        }
        if (p.Y > 1 - b) return Zone.Timeline; // bottom corners belong to the timeline strip
        if (p.X < e) return Config.SwapSides ? Zone.Volume : Zone.Brightness;
        if (p.X > 1 - e) return Config.SwapSides ? Zone.Brightness : Zone.Volume;
        return Zone.None;
    }

    private bool StillInside(PointF p, Slide s)
    {
        const float slack = 1.6f; // a little forgiveness so a wobble doesn't cancel
        if (s.Zone == Zone.Timeline) return p.Y > 1 - (float)Config.BottomHeight * slack;
        float e = (float)Config.EdgeWidth * slack;
        return s.OnLeftSide ? p.X < e : p.X > 1 - e;
    }

    // ---------- mouse events (called from the low-level hook: keep them fast). Return true to swallow. ----------

    public bool MouseDown()
    {
        if (IsSwallowing) { Log.Write("missed mouse-up, resetting stale gesture"); Reset(); }
        if (!Config.Enabled) return false;

        var touches = pad.Touches.Values.ToList();
        if (touches.Count == 0)
        {
            // Tap-to-click: Windows sends the click just *after* the finger lifts.
            var tap = pad.LastTap;
            if (tap != null && Environment.TickCount64 - tap.LiftTick < 400)
            {
                var z = ZoneFor(tap.Start);
                if ((z == Zone.CornerLeft || z == Zone.CornerRight) && ZoneFor(tap.End) == z)
                {
                    pad.ConsumeTap();
                    IsSwallowing = true;
                    cornerDown = z;
                    return true;
                }
            }
            return false;
        }

        if (touches.Count != 1) return false;
        var t = touches[0];
        var zone = ZoneFor(t.Start);
        if (zone == Zone.None || ZoneFor(t.Current) != zone) return false;

        IsSwallowing = true;
        if (zone is Zone.CornerLeft or Zone.CornerRight)
        {
            cornerDown = zone;
        }
        else
        {
            slide = new Slide { Zone = zone, FingerId = t.Id, Anchor = t.Current, OnLeftSide = t.Current.X < 0.5f };
            if (zone == Zone.Brightness) Brightness.Invalidate();
            if (zone == Zone.Timeline) ui.BeginInvoke(() => hud.Display(ScrubLabel(0), -1, 0));
        }
        return true;
    }

    public bool MouseUp()
    {
        if (!IsSwallowing) return false;
        IsSwallowing = false;
        if (slide != null) EndSlide(cancelled: false);
        if (cornerDown != Zone.None)
        {
            var c = cornerDown;
            cornerDown = Zone.None;
            ui.BeginInvoke(() => RegisterCornerClick(c));
        }
        return true;
    }

    /// Stop whatever is going on (disabling, quitting, or a stale gesture).
    public void Reset()
    {
        if (slide != null) EndSlide(cancelled: true);
        cornerDown = Zone.None;
        IsSwallowing = false;
    }

    /// Safety net, called by a timer: a slide with no touch data for a while is over.
    public void Watchdog()
    {
        if (slide != null && Environment.TickCount64 - pad.LastFrameTick > 1500)
        {
            Log.Write("watchdog: no touch frames during a slide, ending it");
            EndSlide(cancelled: true);
        }
    }

    // ---------- sliding ----------

    /// Called for every touch frame.
    private void Update()
    {
        var s = slide;
        if (s == null) return;
        if (!pad.Touches.TryGetValue(s.FingerId, out var t)) { EndSlide(cancelled: false); return; } // finger lifted
        if (!StillInside(t.Current, s)) { EndSlide(cancelled: true); return; }

        // Shift+Alt held → finer control (half the step size).
        bool fine = Keys2.IsDown(Native.VK_SHIFT) && Keys2.IsDown(Native.VK_MENU);
        float delta, step;
        if (s.Zone == Zone.Timeline) { delta = t.Current.X - s.Anchor.X; step = (float)Config.ScrubStepDistance; }
        else { delta = s.Anchor.Y - t.Current.Y; step = (float)Config.StepDistance * (fine ? 2 : 1); } // up = more

        int target = (int)(delta / step); // truncates toward zero
        int diff = target - s.Emitted;
        if (diff == 0) return;
        s.Emitted = target;

        switch (s.Zone)
        {
            case Zone.Volume:
                Keys2.Press(diff > 0 ? Keys2.VOLUME_UP : Keys2.VOLUME_DOWN, repeat: Math.Abs(diff));
                break;
            case Zone.Brightness:
                int pct = diff * Math.Max(1, fine ? Config.BrightnessStep / 2 : Config.BrightnessStep);
                Brightness.Nudge(pct, ui, level =>
                {
                    if (level < 0) hud.Display("Brightness isn't adjustable on this display", -1, 1500);
                    else hud.Display("Brightness", level / 100f, 1000);
                });
                break;
            case Zone.Timeline:
                hud.Display(ScrubLabel(target), -1, 0);
                break;
        }
    }

    private void EndSlide(bool cancelled)
    {
        var s = slide;
        if (s == null) return;
        slide = null;
        if (s.Zone != Zone.Timeline) return;
        if (cancelled || s.Emitted == 0) { ui.BeginInvoke(() => hud.HideAfter(0)); return; }
        // The jump happens on release: one arrow key per step to the frontmost player.
        int steps = s.Emitted;
        ui.BeginInvoke(() =>
        {
            Keys2.Press(steps > 0 ? Keys2.RIGHT : Keys2.LEFT, repeat: Math.Abs(steps));
            hud.HideAfter(400);
        });
    }

    private string ScrubLabel(int steps)
    {
        if (steps == 0) return "◀  scrub  ▶";
        int seconds = (int)Math.Round(Math.Abs(steps) * Config.ScrubSecondsPerStep);
        return steps > 0 ? $"▶▶  +{seconds}s" : $"◀◀  −{seconds}s";
    }

    // ---------- corners ----------

    private Dictionary<string, ActionSpec> ActionsFor(Zone corner) =>
        corner == Zone.CornerLeft ? Config.Corners.TopLeft : Config.Corners.TopRight;

    private void RegisterCornerClick(Zone corner)
    {
        if (pendingCorner != corner) cornerClicks = 0;
        pendingCorner = corner;
        cornerClicks++;
        cornerTimer.Stop();
        int max = ActionsFor(corner).Keys.Select(k => int.TryParse(k, out var n) ? n : 0).DefaultIfEmpty(1).Max();
        if (cornerClicks >= max) FireCorner(); // nothing more to wait for
        else cornerTimer.Start();
    }

    private void FireCorner()
    {
        cornerTimer.Stop();
        var corner = pendingCorner;
        int count = cornerClicks;
        pendingCorner = Zone.None;
        cornerClicks = 0;
        if (corner == Zone.None) return;
        if (ActionsFor(corner).TryGetValue(count.ToString(), out var action)) ActionRunner.Run(action);
    }
}
