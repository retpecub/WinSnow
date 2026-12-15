using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading;

namespace WinSnow
{
    // Snowballs, snowmen and Santa.
    partial class Engine
    {
        class Ball
        {
            public int Id, Style = -1;
            public float X, Y, Vx, Vy, R, Rot, S = 1, SVx, SVy;
            public bool Grabbed, Resting, HardThrow;
            public float Yellow;
            public Ball Below, Above;
            public Pile On;
        }

        readonly List<Ball> balls = new List<Ball>();
        int nextBallId = 1;
        int nextSnowmanStyle;
        Ball grabbed;
        float gox, goy;
        const int MaxBalls = 24;

        // ---- mouse hook (own thread so the cursor never lags behind rendering)
        Thread hookTh;
        uint hookTid;
        N.HookProc hookProc;
        bool hookSwallow;
        readonly N.MSLLHOOKSTRUCT[] pointerSamples = new N.MSLLHOOKSTRUCT[16];
        int pointerSampleCount;

        struct SnowTarget { public RectangleF Area; public Pile Pile; public int Column; }
        class Snap { public float[] Bx, By, Br; public int[] Id; public SnowTarget[] Snow; public RectangleF Gift; public int GiftId; }
        volatile Snap snap;
        struct Ev { public int Type, Id, Column; public float X, Y, Vx, Vy; public Pile Pile; }
        readonly Queue<Ev> evq = new Queue<Ev>();
        int snapFrame;

        // ---- santa
        bool santaOn;
        float santaX, santaY, santaDir, santaT, santaS, santaSpeed;
        double nextSanta = -1;
        bool santaFalling, santaWaitsForElf;
        float santaFallVy, santaTilt, santaPrevX, santaPrevY;
        Bitmap[] goldSpr;

        void StartHook()
        {
            hookTh = new Thread(() =>
            {
                try
                {
                    hookTid = N.GetCurrentThreadId();
                    hookProc = HookCb;
                    IntPtr h = N.SetWindowsHookEx(14, hookProc, N.GetModuleHandle(null), 0);
                    if (h == IntPtr.Zero) Settings.Log("mouse hook failed: " + Marshal.GetLastWin32Error());
                    N.MSG m;
                    while (N.GetMessage(out m, IntPtr.Zero, 0, 0) > 0) { N.TranslateMessage(ref m); N.DispatchMessage(ref m); }
                    if (h != IntPtr.Zero) N.UnhookWindowsHookEx(h);
                }
                catch (Exception ex) { Settings.Log("hook: " + ex); }
            });
            hookTh.IsBackground = true;
            hookTh.Name = "WinSnow mouse";
            hookTh.Start();
        }

        void StopHook()
        {
            if (hookTid != 0) N.PostThreadMessage(hookTid, 0x12, IntPtr.Zero, IntPtr.Zero);
        }

        IntPtr HookCb(int code, IntPtr w, IntPtr l)
        {
            try
            {
                if (code >= 0)
                {
                    int msg = w.ToInt32();
                    if (msg == 0x201) // WM_LBUTTONDOWN
                    {
                        var info = (N.MSLLHOOKSTRUCT)Marshal.PtrToStructure(l, typeof(N.MSLLHOOKSTRUCT));
                        if ((info.flags & 1) != 0) return N.CallNextHookEx(IntPtr.Zero, code, w, l);
                        if (!hookSwallow && BeginGiftClick(info)) return new IntPtr(1);
                        if (Settings.Snowballs)
                        {
                            Ev e;
                            if (HitSnap(info.pt.X, info.pt.Y, out e))
                            {
                                lock (evq) evq.Enqueue(e);
                                hookSwallow = true;
                                pointerSampleCount = 0;
                                RememberPointer(info);
                                return new IntPtr(1);
                            }
                        }
                    }
                    else if (msg == 0x202 && giftDownId != 0)
                    {
                        var info = (N.MSLLHOOKSTRUCT)Marshal.PtrToStructure(l, typeof(N.MSLLHOOKSTRUCT));
                        EndGiftClick(info);
                        return new IntPtr(1);
                    }
                    else if (msg == 0x200 && giftDownId != 0)
                    {
                        var info = (N.MSLLHOOKSTRUCT)Marshal.PtrToStructure(l, typeof(N.MSLLHOOKSTRUCT));
                        if (!WithinClickSlop(info.pt, giftDownPoint)) giftClickMoved = true;
                    }
                    else if (msg == 0x200 && hookSwallow)
                    {
                        var info = (N.MSLLHOOKSTRUCT)Marshal.PtrToStructure(l, typeof(N.MSLLHOOKSTRUCT));
                        RememberPointer(info);
                    }
                    else if (msg == 0x202 && hookSwallow) // WM_LBUTTONUP
                    {
                        hookSwallow = false;
                        var info = (N.MSLLHOOKSTRUCT)Marshal.PtrToStructure(l, typeof(N.MSLLHOOKSTRUCT));
                        var release = new Ev { Type = 3, X = info.pt.X, Y = info.pt.Y };
                        for (int i = Math.Max(0, pointerSampleCount - pointerSamples.Length); i < pointerSampleCount; i++)
                        {
                            var sample = pointerSamples[i % pointerSamples.Length];
                            uint elapsed = unchecked(info.time - sample.time);
                            if (elapsed < 8 || elapsed > 70) continue;
                            release.Vx = (info.pt.X - sample.pt.X) * 1000f / elapsed;
                            release.Vy = (info.pt.Y - sample.pt.Y) * 1000f / elapsed;
                            break;
                        }
                        lock (evq) evq.Enqueue(release);
                        return new IntPtr(1);
                    }
                }
            }
            catch { }
            return N.CallNextHookEx(IntPtr.Zero, code, w, l);
        }

        void RememberPointer(N.MSLLHOOKSTRUCT info)
        {
            if (pointerSampleCount > 0)
            {
                var last = pointerSamples[(pointerSampleCount - 1) % pointerSamples.Length];
                if (unchecked(info.time - last.time) < 8) return;
            }
            pointerSamples[pointerSampleCount++ % pointerSamples.Length] = info;
        }

        bool HitSnap(int x, int y, out Ev e)
        {
            e = new Ev();
            var s = snap;
            if (s == null) return false;
            for (int i = s.Id.Length - 1; i >= 0; i--)
            {
                float dx = x - s.Bx[i], dy = y - s.By[i], r = s.Br[i] + 3;
                if (dx * dx + dy * dy <= r * r) { e.Type = 1; e.Id = s.Id[i]; e.X = x; e.Y = y; return true; }
            }
            float nearest = float.MaxValue;
            foreach (var target in s.Snow)
            {
                if (!target.Area.Contains(x, y)) continue;
                float distance = Math.Abs(x - (target.Area.Left + target.Area.Width / 2));
                if (distance >= nearest) continue;
                nearest = distance;
                e = new Ev { Type = 2, X = x, Y = y, Pile = target.Pile, Column = target.Column };
            }
            return e.Type != 0;
        }

        void BuildSnap()
        {
            var s = new Snap();
            var vis = new List<Ball>();
            foreach (var b in balls)
            {
                var m = MonAt(b.X, b.Y);
                if (m != null && m.Shown && !m.Fullscreen) vis.Add(b);
            }
            s.Bx = new float[vis.Count]; s.By = new float[vis.Count]; s.Br = new float[vis.Count]; s.Id = new int[vis.Count];
            for (int i = 0; i < vis.Count; i++) { s.Bx[i] = vis[i].X; s.By[i] = vis[i].Y; s.Br[i] = vis[i].R; s.Id[i] = vis[i].Id; }

            var targets = new List<SnowTarget>();
            if (Settings.Snowballs)
            {
                foreach (var p in pileList)
                {
                    if (p.Total < 1 * p.S) continue;
                    for (int c = 0; c < p.Cols; c++)
                    {
                        float left = p.R.Left + c * Pile.CW;
                        float right = Math.Min(left + Pile.CW, p.R.Right);
                        float cx = (left + right) * 0.5f;
                        float height = p.Hgt[c];
                        if (height < 0.85f * p.S || Occluded(p, cx, p.R.Top - height * 0.5f)) continue;
                        var m = MonAt(cx, p.R.Top - 1);
                        if (m == null || m.Fullscreen || !m.Shown) continue;
                        var area = RectangleF.FromLTRB(Math.Max(m.B.Left, left - 4 * p.S),
                            Math.Max(m.B.Top, p.R.Top - height - 7 * p.S),
                            Math.Min(m.B.Right, right + 4 * p.S), p.R.Top);
                        targets.Add(new SnowTarget { Area = area, Pile = p, Column = c });
                    }
                }
            }
            s.Snow = targets.ToArray();
            if (santaGiftOn && !santaGiftOpened && santaGiftMon.Shown && !santaGiftMon.Fullscreen
                && santaGiftY >= santaGiftFloor && santaGiftVy == 0)
            {
                float S = santaGiftMon.S;
                s.Gift = RectangleF.FromLTRB(santaGiftX - 40 * S, santaGiftY - 69 * S,
                    santaGiftX + 40 * S, santaGiftY + 1);
                s.GiftId = santaGiftId;
            }
            snap = s;
        }

        // ------------------------------------------------------------ update

        void UpdateFun(float dt, double now)
        {
            if (Settings.ClearBallsRequested)
            {
                Settings.ClearBallsRequested = false;
                foreach (var b in balls.ToArray()) { Puff(b.X, b.Y, b.S, 10); }
                balls.Clear(); grabbed = null;
            }
            ProcessEvents();
            UpdateSantaSpeech(now);
            UpdateSanta(dt, now);
            UpdateSantaGift(dt);
            UpdateGlass(dt);
            UpdateBalls(dt, now);
            UpdateElf(dt);
            if (++snapFrame % 3 == 0 || grabbed != null) BuildSnap();
        }

        void ProcessEvents()
        {
            while (true)
            {
                Ev e;
                lock (evq) { if (evq.Count == 0) break; e = evq.Dequeue(); }
                if (e.Type == 1)
                {
                    var b = balls.Find(q => q.Id == e.Id);
                    if (b != null) Grab(b, e.X, e.Y);
                }
                else if (e.Type == 2) GrabSnow(e);
                else if (e.Type == 4) OpenSantaGift(e.Id);
                else if (e.Type == 3 && grabbed != null)
                {
                    grabbed.X = e.X + gox;
                    grabbed.Y = e.Y + goy;
                    grabbed.SVx = e.Vx;
                    grabbed.SVy = e.Vy;
                    Release(true);
                }
            }
        }

        void Grab(Ball b, float x, float y)
        {
            if (grabbed != null) Release();
            if (b.Below != null) { b.Below.Above = null; b.Below = null; }
            b.Grabbed = true; b.Resting = false; b.On = null;
            b.SVx = b.SVy = 0;
            gox = b.X - x; goy = b.Y - y;
            grabbed = b;
        }

        void GrabSnow(Ev e)
        {
            var pile = e.Pile;
            if (!pile.Alive || e.Column >= pile.Cols) return;
            float S = pile.S;
            float columnX = Math.Min(pile.R.Right - 0.5f, pile.R.Left + (e.Column + 0.5f) * Pile.CW);
            if (Math.Abs(e.X - columnX) > Pile.CW + 4 * S || e.Y >= pile.R.Top
                || e.Y < pile.R.Top - pile.Cap - 8 * S || Occluded(pile, e.X, e.Y)) return;

            if (balls.Count >= MaxBalls)
            {
                var old = balls.Find(b => b.Below == null && b.Above == null && !b.Grabbed);
                if (old == null) return;
                RemoveBall(old, true);
            }
            if (grabbed != null) Release();

            int radius = (int)(9 * S / Pile.CW) + 1;
            float taken = 0;
            for (int c = Math.Max(0, e.Column - radius); c <= Math.Min(pile.Cols - 1, e.Column + radius); c++)
            {
                float x = Math.Min(pile.R.Right - 0.5f, pile.R.Left + (c + 0.5f) * Pile.CW);
                if (Occluded(pile, x, pile.R.Top - pile.Hgt[c] * 0.5f)) continue;
                float amount = pile.Hgt[c] * 0.9f;
                pile.Hgt[c] -= amount;
                taken += amount;
            }
            if (taken <= 0.01f) return;
            pile.Total = Math.Max(0, pile.Total - taken);
            var ball = new Ball { Id = nextBallId++, S = S, Grabbed = true };
            ball.R = Math.Max(4.5f * S, Math.Min(13 * S, (float)Math.Sqrt(taken * Pile.CW / Math.PI)));
            ball.X = e.X;
            ball.Y = Math.Min(e.Y - ball.R * 0.6f, pile.R.Top - ball.R);
            gox = ball.X - e.X;
            goy = ball.Y - e.Y;
            balls.Add(ball);
            grabbed = ball;
            Puff(e.X, e.Y, S, 5);
        }

        void Release(bool place = false)
        {
            if (grabbed == null) return;
            var b = grabbed;
            float lim = 2600 * b.S;
            b.Vx = Math.Max(-lim, Math.Min(lim, b.SVx));
            b.Vy = Math.Max(-lim, Math.Min(lim, b.SVy));
            b.Grabbed = false;
            b.HardThrow = place && b.Vx * b.Vx + b.Vy * b.Vy >= 650 * b.S * 650 * b.S;
            grabbed = null;
            if (!place || Math.Abs(b.Vx) > 350 * b.S || Math.Abs(b.Vy) > 350 * b.S) return;

            float nearest = 14 * b.S;
            Ball below = null;
            foreach (var o in balls)
            {
                if (!CanStack(b, o)) continue;
                float targetY = o.Y - (o.R + b.R) * 0.8f;
                float distance = Math.Abs(b.Y - targetY);
                if (b.Y >= o.Y || distance >= nearest) continue;
                nearest = distance;
                below = o;
            }
            if (below != null) Stack(b, below);
        }

        static bool CanStack(Ball b, Ball below)
        {
            if (b == below || below.Grabbed || below.Above != null || !(below.Resting || below.Below != null)) return false;
            if (b.R > below.R * 1.15f || Math.Abs(b.X - below.X) > below.R * 0.8f + 3 * b.S) return false;
            for (var baseBall = below; baseBall != null; baseBall = baseBall.Below)
                if (baseBall == b) return false;
            return true;
        }

        void Stack(Ball b, Ball below)
        {
            var baseBall = below;
            while (baseBall.Below != null) baseBall = baseBall.Below;
            if (baseBall.Style < 0)
            {
                baseBall.Style = nextSnowmanStyle;
                nextSnowmanStyle = (nextSnowmanStyle + 1) % SnowmanStyleCount;
            }
            b.Below = below;
            below.Above = b;
            b.Vx = b.Vy = 0;
            b.Resting = false;
            b.HardThrow = false;
            b.On = null;
            b.X = below.X;
            b.Y = below.Y - (below.R + b.R) * 0.8f;
            Puff(b.X, below.Y - below.R * 0.7f, b.S, 4);
        }

        void RemoveBall(Ball b, bool puff)
        {
            if (b.Above != null) b.Above.Below = null;
            if (b.Below != null) b.Below.Above = null;
            b.Above = b.Below = null;
            balls.Remove(b);
            if (grabbed == b) grabbed = null;
            if (puff) Puff(b.X, b.Y, b.S, 8);
        }

        void Puff(float x, float y, float S, int n)
        {
            var m = MonAt(x, y);
            if (m == null) return;
            for (int i = 0; i < n && m.Ps.Count < 4000; i++)
                AddChunk(m, x + Rnd(-6, 6) * S, y + Rnd(-4, 4) * S, Rnd(-110, 110) * S, -Rnd(40, 200) * S, Rnd(1, 2.4f) * S);
        }

        Rectangle VirtualBounds()
        {
            if (mons.Count == 0) return new Rectangle(0, 0, 1920, 1080);
            var r = mons[0].B;
            foreach (var m in mons) r = Rectangle.Union(r, m.B);
            return r;
        }

        void MoveBallsWith(Pile p, Rectangle nr)
        {
            float dx = nr.Left - p.R.Left, dy = nr.Top - p.R.Top;
            foreach (var b in balls)
                if (b.On == p && b.Resting && b.Below == null)
                {
                    b.X += dx; b.Y += dy;
                    if (b.X < nr.Left || b.X >= nr.Right) { b.Resting = false; b.On = null; }
                }
        }

        // landing: first surface (window top, snow, monitor floor) crossed by the ball's bottom
        bool Land(float x, float y0, float y1, out float sy, out Pile on)
        {
            on = Hit(x, y0, y1, out sy);
            if (on != null) return true;
            foreach (var m in mons)
                if (x >= m.B.Left && x < m.B.Right && y0 <= m.B.Bottom && y1 >= m.B.Bottom && MonAt(x, m.B.Bottom) == null) { sy = m.B.Bottom; return true; }
            return false;
        }

        bool Support(Ball b, float tol, out float sy, out Pile on)
        {
            float bottom = b.Y + b.R;
            float best = float.MaxValue;
            sy = 0; on = null;
            bool found = false;
            foreach (var p in pileList)
            {
                if (b.X < p.R.Left || b.X >= p.R.Right) continue;
                int c = (int)((b.X - p.R.Left) / Pile.CW);
                if (c < 0 || c >= p.Cols) continue;
                float top = p.R.Top - p.Hgt[c];
                float d = Math.Abs(top - bottom);
                if (d > tol || d >= best) continue;
                if (Occluded(p, b.X, top - 1) || Occluded(p, b.X, p.R.Top - 1)) continue;
                best = d; sy = top; on = p; found = true;
            }
            foreach (var m in mons)
            {
                if (b.X < m.B.Left || b.X >= m.B.Right) continue;
                if (MonAt(b.X, m.B.Bottom) != null) continue;
                float d = Math.Abs(m.B.Bottom - bottom);
                if (d <= tol && d < best) { best = d; sy = m.B.Bottom; on = null; found = true; }
            }
            return found;
        }

        void Absorb(Ball b, float moved)
        {
            if (moved < 0.3f) return;
            float S = b.S;
            float maxRadius = 110 * S;
            if (b.R >= maxRadius) return;
            float bottom = b.Y + b.R;
            float areaPerSnow = Pile.CW * 2.4f;
            float capacity = (float)(Math.PI * (maxRadius * maxRadius - b.R * b.R)) / areaPerSnow;
            float taken = 0;
            float contact = Math.Max(5 * S, b.R * 0.62f);
            float tolerance = Math.Min(14 * S, 6 * S + b.R * 0.08f);
            float fraction = Math.Min(1, moved / (4 * S)) * 0.85f;
            foreach (var p in pileList)
            {
                if (b.X + contact < p.R.Left || b.X - contact >= p.R.Right) continue;
                if (bottom < p.R.Top - p.Cap - tolerance || bottom > p.R.Top + tolerance) continue;
                int first = Math.Max(0, (int)Math.Floor((b.X - contact - p.R.Left) / Pile.CW));
                int last = Math.Min(p.Cols - 1, (int)((b.X + contact - p.R.Left) / Pile.CW));
                for (int c = first; c <= last && taken < capacity; c++)
                {
                    float x = Math.Min(p.R.Right - 0.5f, p.R.Left + (c + 0.5f) * Pile.CW);
                    float snowTop = p.R.Top - p.Hgt[c];
                    if (Math.Abs(snowTop - bottom) > tolerance || Occluded(p, x, snowTop - 1)) continue;
                    float amount = Math.Min(capacity - taken, p.Hgt[c] * fraction);
                    p.Hgt[c] -= amount;
                    p.Total = Math.Max(0, p.Total - amount);
                    taken += amount;
                }
            }
            if (taken <= 0) return;

            float oldRadius = b.R;
            b.R = Math.Min(maxRadius, (float)Math.Sqrt(oldRadius * oldRadius + taken * areaPerSnow / Math.PI));
            float growth = b.R - oldRadius;
            // Keep the bottom on the snow instead of pushing the growing sphere into the ledge.
            b.Y -= growth;
            if (b.Grabbed) goy -= growth;
        }

        bool HitSanta(Ball b, float x, float y, float fraction)
        {
            if (!santaOn || santaFalling || santaAngry) return false;
            var monitor = MonAt(x, y);
            if (monitor == null || monitor.Fullscreen) return false;
            float sx = santaPrevX + (santaX - santaPrevX) * fraction;
            float sy = santaPrevY + (santaY - santaPrevY) * fraction;
            float lx = (x - sx) * santaDir / santaS, ly = (y - sy) / santaS;
            float r = b.R / santaS;
            return (lx >= -56 - r && lx <= 50 + r && ly >= -53 - r && ly <= r)
                || (lx >= -56 - r && lx <= 5 + r && ly >= -98 - r && ly <= -39 + r)
                || (lx >= 66 - r && lx <= 207 + r && ly >= -59 - r && ly <= -9 + r);
        }

        bool OutsideAtEdge(float x, float y, float insetX, float insetY)
        {
            return MonAt(x - insetX, y - insetY) != null && MonAt(x, y) == null;
        }

        bool EndFlight(Ball b, float oldX, float oldY, float end, double now)
        {
            float dx = b.X - oldX, dy = b.Y - oldY;
            int steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(dx), Math.Abs(dy)) * end / 4));
            float side = Math.Sign(dx) * b.R, vertical = Math.Sign(dy) * b.R;
            bool fastX = b.HardThrow && Math.Abs(b.Vx) >= 500 * b.S;
            bool fastY = b.HardThrow && Math.Abs(b.Vy) >= 500 * b.S;
            bool flying = b.Vx * b.Vx + b.Vy * b.Vy >= 230 * b.S * 230 * b.S;
            if (!(flying && santaOn && !santaFalling) && !fastX && !fastY) return false;
            for (int i = 0; i <= steps; i++)
            {
                float f = end * i / steps;
                float x = oldX + dx * f, y = oldY + dy * f;
                bool santaHit = flying && HitSanta(b, x, y, f);
                bool hitX = fastX && OutsideAtEdge(x + side, y, side * 2, 0);
                bool hitY = fastY && OutsideAtEdge(x, y + vertical, 0, vertical * 2);
                if (!santaHit && !hitX && !hitY) continue;
                if (santaHit)
                {
                    var hitMonitor = MonAt(x, y);
                    if (santaDropPending && santaStreak == 1)
                        DropSantaGift(hitMonitor, x);
                    santaDropPending = false;
                    santaFalling = true;
                    santaStreak++;
                    double lineTime = ShowSantaSpeech(hitMonitor, x, y, now, santaStreak);
                    santaWaitsForElf = santaStreak == 2;
                    if (santaWaitsForElf) elfCallMonitor = hitMonitor;
                    santaReturnAt = now + (santaWaitsForElf ? 0 : santaStreak == 3 ? lineTime : 30);
                    santaReturnScreen = hitMonitor.B;
                    santaFallVy = Math.Max(-180 * santaS, Math.Min(120 * santaS, b.Vy * 0.18f));
                }
                BurstBall(b, x, y, hitX, hitY);
                return true;
            }
            return false;
        }

        void BurstBall(Ball b, float x, float y, bool hitX, bool hitY)
        {
            float S = b.S;
            float vx = b.Vx * (hitX ? -0.22f : 0.12f);
            float vy = b.Vy * (hitY ? -0.22f : 0.08f);
            for (int i = 0; i < 24; i++)
            {
                float px = x + Rnd(-4, 4) * S, py = y + Rnd(-4, 4) * S;
                var m = MonAt(px, py);
                if (m == null || m.Ps.Count >= 4000) continue;
                AddChunk(m, px, py, vx + Rnd(-180, 180) * S, vy + Rnd(-240, 80) * S, Rnd(1.0f, 3.2f) * S);
                var chunk = m.Ps[m.Ps.Count - 1];
                chunk.Life = Rnd(0.35f, 0.9f);
            }
            RemoveBall(b, false);
        }

        void UpdateBalls(float dt, double now = 0)
        {
            if (balls.Count == 0) return;
            var vb = VirtualBounds();

            if (grabbed != null)
            {
                var b = grabbed;
                N.POINT pt;
                if (N.GetCursorPos(out pt))
                {
                    float nx = pt.X + gox, ny = pt.Y + goy;
                    float ivx = (nx - b.X) / dt, ivy = (ny - b.Y) / dt;
                    b.SVx = b.SVx * 0.45f + ivx * 0.55f;
                    b.SVy = b.SVy * 0.45f + ivy * 0.55f;
                    float moved = Math.Abs(nx - b.X);
                    b.Rot += (nx - b.X) / b.R;
                    b.X = nx; b.Y = ny;
                    Absorb(b, moved);
                }
            }

            bool snowing = Settings.Accumulate && (Settings.Mode == Mode.Snow || Settings.Mode == Mode.HeavySnow);

            for (int i = balls.Count - 1; i >= 0; i--)
            {
                var b = balls[i];
                float S = b.S;
                if (!snowing && !b.Grabbed)
                {
                    b.R -= 0.12f * S * dt;
                    if (b.R < 3 * S) { RemoveBall(b, false); continue; }
                }
                if (b.Grabbed || b.Below != null) continue;

                if (b.Resting)
                {
                    float sy; Pile on;
                    if (Support(b, 3.5f * S, out sy, out on))
                    {
                        b.Y = sy - b.R; b.On = on;
                        float mv = b.Vx * dt;
                        b.X += mv;
                        b.Rot += mv / b.R;
                        b.Vx *= Math.Max(0, 1 - 2.0f * dt);
                        if (Math.Abs(b.Vx) < 3 * S) b.Vx = 0;
                        Absorb(b, Math.Abs(mv));
                    }
                    else { b.Resting = false; b.On = null; b.Vy = 0; }
                }
                else
                {
                    b.Vy += 1500 * S * dt;
                    b.Vx *= 1 - Math.Min(1, 0.15f * dt);
                    float oldX = b.X, oldY = b.Y;
                    float oldBottom = b.Y + b.R;
                    b.X += b.Vx * dt; b.Y += b.Vy * dt;
                    b.Rot += b.Vx * dt / b.R;

                    float ly = 0; Pile lon = null;
                    bool landed = b.Vy > 0 && Land(b.X, oldBottom, b.Y + b.R, out ly, out lon);
                    float end = landed ? Math.Max(0, Math.Min(1, (ly - oldBottom) / (b.Y - oldY))) : 1;
                    if (EndFlight(b, oldX, oldY, end, now)) continue;

                    bool stacked = false;
                    if (b.Vy > 0 && b.Above == null)
                    {
                        foreach (var o in balls)
                        {
                            if (!CanStack(b, o)) continue;
                            float topO = o.Y - o.R * 0.7f;
                            if (oldBottom <= topO + 4 * S && b.Y + b.R >= topO)
                            {
                                Stack(b, o);
                                stacked = true;
                                break;
                            }
                        }
                    }
                    if (stacked) continue;

                    if (landed)
                    {
                        b.Y = ly - b.R;
                        if (b.Vy > 380 * S) { b.Vy = -b.Vy * 0.28f; Puff(b.X, ly, S, 3); }
                        else { b.Vy = 0; b.Resting = true; b.On = lon; b.HardThrow = false; }
                        b.Vx *= 0.75f;
                    }
                    if (b.Y - b.R > vb.Bottom + 300) { RemoveBall(b, false); continue; }
                }
                if (b.X - b.R < vb.Left) { b.X = vb.Left + b.R; b.Vx = Math.Abs(b.Vx) * 0.4f; }
                if (b.X + b.R > vb.Right) { b.X = vb.Right - b.R; b.Vx = -Math.Abs(b.Vx) * 0.4f; }
                if (b.Y - b.R < vb.Top - 400) { b.Y = vb.Top - 400 + b.R; b.Vy = Math.Abs(b.Vy) * 0.3f; }
            }

            // stacked balls ride on the ball below
            foreach (var b in balls)
            {
                if (b.Below != null) continue;
                var a = b.Above;
                int guard = 0;
                while (a != null && guard++ < 10)
                {
                    a.X = a.Below.X;
                    a.Y = a.Below.Y - (a.Below.R + a.R) * 0.8f;
                    a = a.Above;
                }
            }

            // simple side-by-side pushing between free balls
            for (int i = 0; i < balls.Count; i++)
                for (int j = i + 1; j < balls.Count; j++)
                {
                    var a = balls[i]; var b = balls[j];
                    if (a.Below != null || b.Below != null) continue;
                    float dx = b.X - a.X, dy = b.Y - a.Y, rr = a.R + b.R;
                    if (Math.Abs(dx) >= rr || Math.Abs(dy) >= rr * 0.8f) continue;
                    float d = (float)Math.Sqrt(dx * dx + dy * dy);
                    if (d >= rr) continue;
                    float ov = rr - d;
                    float sgn = dx >= 0 ? 1 : -1;
                    if (a.Grabbed) b.X += sgn * ov;
                    else if (b.Grabbed) a.X -= sgn * ov;
                    else { a.X -= sgn * ov * 0.5f; b.X += sgn * ov * 0.5f; }
                    float rel = (b.Vx - a.Vx) * sgn;
                    if (rel < 0 && !a.Grabbed && !b.Grabbed)
                    {
                        float t = a.Vx; a.Vx = b.Vx * 0.8f; b.Vx = t * 0.8f;
                    }
                    else if (a.Grabbed) b.Vx = a.SVx * 0.6f;
                    else if (b.Grabbed) a.Vx = b.SVx * 0.6f;
                }
        }

        // ------------------------------------------------------------ santa

        void UpdateSanta(float dt, double now)
        {
            Mode mode = Settings.Mode;
            bool snowy = mode == Mode.Snow || mode == Mode.HeavySnow;
            if (nextSanta < 0) nextSanta = now + Rnd(45, 120);
            if (santaWaitsForElf && elfCallMonitor == null && elfMonitor == null)
                santaWaitsForElf = false;
            if (!santaWaitsForElf && santaReturnAt >= 0 && now >= santaReturnAt)
                StartSantaReturn(now);
            if (santaReturnAt < 0 && !santaOn && mons.Count > 0 && (Settings.SantaRequested || (Settings.Santa && snowy && now >= nextSanta)))
            {
                Settings.SantaRequested = false;
                StartSanta();
                nextSanta = now + Rnd(150, 360);
            }
            if (!santaOn) return;
            float S = santaS;
            santaPrevX = santaX;
            santaPrevY = santaY;
            if (santaFalling)
            {
                santaX += santaDir * 95 * S * dt;
                santaFallVy += 1150 * S * dt;
                santaY += santaFallVy * dt;
                santaTilt += 310 * dt;
                if (santaY > VirtualBounds().Bottom + 240 * S) santaOn = false;
                return;
            }
            santaT += dt;
            AdvanceSantaRoute(dt);
            if (!santaOn)
            {
                if (santaReturnAt < 0) santaStreak = 0;
                santaAngry = false;
                return;
            }
            if (santaAngry) UpdateSantaAttack(dt);

            if (santaReturning && santaDropPending && santaWaypoint > santaDropWaypoint)
            {
                if (!mons.Contains(santaGiftTarget) || santaGiftTarget.Fullscreen) santaReturnAt = now;
                else DropSantaGift(santaGiftTarget, santaRoute[santaDropWaypoint].X);
                santaDropPending = false;
            }
            int n = rnd.Next(3);
            for (int i = 0; i < n; i++)
            {
                float x = santaX - santaDir * Rnd(40, 60) * S;
                float y = santaY - Rnd(4, 30) * S;
                var m = MonAt(x, y);
                if (m == null || m.Fullscreen || m.Ps.Count >= 3500) continue;
                var sp = new P();
                sp.Kind = K.Spark; sp.Color = rnd.Next(3) == 0 ? 0 : 1;
                sp.X = x; sp.Y = y;
                sp.Vx = -santaDir * Rnd(10, 60) * S; sp.Vy = Rnd(10, 50) * S;
                sp.Life = sp.MaxLife = Rnd(0.6f, 1.3f); sp.R = Rnd(0.7f, 1.3f) * S;
                m.Ps.Add(sp);
            }
        }

        void StartSanta()
        {
            BeginSantaRoute(null, rnd.NextDouble() < 0.45, rnd.Next(2) == 0, Rnd(0.21f, 0.52f));
        }


        // ------------------------------------------------------------ drawing

        bool BallsOn(Mon m)
        {
            foreach (var b in balls)
                if (b.X + b.R * 2 > m.B.Left && b.X - b.R * 2 < m.B.Right && b.Y + b.R > m.B.Top - b.R * 3 && b.Y - b.R < m.B.Bottom) return true;
            return false;
        }

        void DrawGold(Graphics g, float x, float y, float a)
        {
            if (goldSpr == null)
            {
                goldSpr = new Bitmap[4];
                for (int i = 0; i < 4; i++) goldSpr[i] = Dot(1.2f, 3.2f, AlphaLv[i], 0.8f, Color.FromArgb(255, 250, 210), Color.FromArgb(255, 200, 70));
            }
            if (a < 0.1f) return;
            int ai = a >= 0.85f ? 3 : a >= 0.6f ? 2 : a >= 0.35f ? 1 : 0;
            DrawSprite(g, goldSpr[ai], x, y);
        }

        void DrawBalls(Mon m, Graphics g)
        {
            if (balls.Count == 0 || !BallsOn(m)) return;
            float ox = m.B.Left, oy = m.B.Top;
            var stack = new List<Ball>();
            foreach (var b in balls)
            {
                if (b.Below != null) continue;
                stack.Clear();
                for (var a = b; a != null && stack.Count < 10; a = a.Above) stack.Add(a);
                int n = stack.Count;
                // ground shadow
                if (b.Resting && !b.Grabbed)
                    using (var br = new SolidBrush(Color.FromArgb(55, 30, 40, 80)))
                        g.FillEllipse(br, b.X - ox - b.R * 0.9f, b.Y - oy + b.R * 0.78f, b.R * 1.8f, b.R * 0.4f);
                for (int i = 0; i < n; i++)
                {
                    var a = stack[i];
                    float x = a.X - ox, y = a.Y - oy, r = a.R;
                    if (n >= 2 && i == n - 2) DrawArms(g, x, y, r);
                    DrawSphere(g, x, y, r, n >= 2 ? 0 : a.Rot, n < 2, a.Yellow);
                    if (n >= 2 && i == n - 2) DrawButtons(g, x, y, r);
                    if (n >= 2 && i == n - 1)
                    {
                        DrawSnowmanHead(g, x, y, r, Math.Max(0, b.Style));
                    }
                }
            }
        }

        static void DrawSphere(Graphics g, float x, float y, float r, float rot, bool specks, float yellow)
        {
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(x - r, y - r, r * 2, r * 2);
                using (var pgb = new PathGradientBrush(path))
                {
                    pgb.CenterPoint = new PointF(x - r * 0.35f, y - r * 0.4f);
                    pgb.CenterColor = Color.FromArgb(255, 255 - (int)(8 * yellow), 255 - (int)(82 * yellow));
                    pgb.SurroundColors = new[] { Color.FromArgb(190 + (int)(43 * yellow), 207 - (int)(19 * yellow), 236 - (int)(181 * yellow)) };
                    pgb.FocusScales = new PointF(0.25f, 0.25f);
                    g.FillPath(pgb, path);
                }
            }
            if (specks && r > 3)
                using (var br = new SolidBrush(Color.FromArgb(150, 200, 214, 240)))
                    for (int k = 0; k < 4; k++)
                    {
                        double a = rot + k * 1.7;
                        float d = r * (0.35f + 0.13f * k);
                        float sx = x + (float)Math.Cos(a) * d, sy = y + (float)Math.Sin(a) * d * 0.95f;
                        float sr = r * 0.12f;
                        g.FillEllipse(br, sx - sr, sy - sr, sr * 2, sr * 1.6f);
                    }
        }

        static void DrawFace(Graphics g, float x, float y, float r)
        {
            using (var coal = new SolidBrush(Color.FromArgb(35, 35, 40)))
            {
                float e = Math.Max(1.2f, r * 0.1f);
                g.FillEllipse(coal, x - r * 0.33f - e, y - r * 0.22f - e, e * 2, e * 2);
                g.FillEllipse(coal, x + r * 0.2f - e, y - r * 0.22f - e, e * 2, e * 2);
                float d = Math.Max(0.9f, r * 0.055f);
                for (int k = 0; k < 5; k++)
                {
                    double a = (35 + k * 27.5) * Math.PI / 180;
                    float sx = x - r * 0.05f + (float)Math.Cos(a) * r * 0.42f, sy = y + r * 0.05f + (float)Math.Sin(a) * r * 0.36f;
                    g.FillEllipse(coal, sx - d, sy - d, d * 2, d * 2);
                }
            }
            using (var br = new SolidBrush(Color.FromArgb(245, 130, 30)))
                g.FillPolygon(br, new[] { new PointF(x - r * 0.06f, y - r * 0.08f), new PointF(x + r * 0.62f, y + r * 0.06f), new PointF(x - r * 0.06f, y + r * 0.1f) });
        }

        static void DrawHat(Graphics g, float x, float y, float r)
        {
            using (var br = new SolidBrush(Color.FromArgb(28, 28, 34)))
            {
                g.FillRectangle(br, x - r * 0.72f, y - r * 0.9f, r * 1.44f, r * 0.17f);
                g.FillRectangle(br, x - r * 0.46f, y - r * 1.62f, r * 0.92f, r * 0.75f);
            }
            using (var br = new SolidBrush(Color.FromArgb(200, 30, 40)))
                g.FillRectangle(br, x - r * 0.46f, y - r * 1.05f, r * 0.92f, r * 0.15f);
        }

        static void DrawScarf(Graphics g, float x, float y, float r)
        {
            using (var br = new SolidBrush(Color.FromArgb(205, 35, 45)))
            {
                g.FillEllipse(br, x - r * 0.82f, y + r * 0.6f, r * 1.64f, r * 0.34f);
                g.FillRectangle(br, x + r * 0.22f, y + r * 0.72f, r * 0.26f, r * 0.62f);
            }
            using (var br = new SolidBrush(Color.FromArgb(240, 200, 60)))
                g.FillRectangle(br, x + r * 0.22f, y + r * 1.1f, r * 0.26f, r * 0.07f);
        }

        static void DrawButtons(Graphics g, float x, float y, float r)
        {
            using (var coal = new SolidBrush(Color.FromArgb(35, 35, 40)))
            {
                float d = Math.Max(1.2f, r * 0.08f);
                for (int k = -1; k <= 1; k++) g.FillEllipse(coal, x - d, y + k * r * 0.33f - d - r * 0.05f, d * 2, d * 2);
            }
        }

        static void DrawArms(Graphics g, float x, float y, float r)
        {
            using (var pen = new Pen(Color.FromArgb(110, 70, 40), Math.Max(1.2f, r * 0.07f)))
            {
                pen.StartCap = pen.EndCap = LineCap.Round;
                foreach (float s in new[] { -1f, 1f })
                {
                    float x0 = x + s * r * 0.75f, y0 = y - r * 0.15f;
                    float x1 = x + s * r * 1.75f, y1 = y - r * 0.85f;
                    g.DrawLine(pen, x0, y0, x1, y1);
                    float mx = x0 + (x1 - x0) * 0.75f, my = y0 + (y1 - y0) * 0.75f;
                    g.DrawLine(pen, mx, my, mx + s * r * 0.15f, my - r * 0.35f);
                    g.DrawLine(pen, x1, y1, x1 + s * r * 0.3f, y1 - r * 0.05f);
                }
            }
        }

        void DrawSanta(Mon m, Graphics g)
        {
            float S = santaS;
            var st = g.Save();
            g.ResetClip();
            g.TranslateTransform(santaX - m.B.Left, santaY - m.B.Top);
            g.ScaleTransform(santaDir * S, S);
            if (santaFalling) g.RotateTransform(santaTilt);
            if (santaAngry) g.ScaleTransform(1.34f, 1.34f);
            float t = santaT;

            // gift sack
            using (var br = new SolidBrush(Color.FromArgb(165, 112, 62))) g.FillEllipse(br, -56, -78, 28, 32);
            using (var br = new SolidBrush(Color.FromArgb(40, 150, 70))) g.FillRectangle(br, -40, -60, 11, 11);
            using (var br = new SolidBrush(Color.FromArgb(240, 200, 60))) { g.FillRectangle(br, -35.5f, -60, 2, 11); g.FillRectangle(br, -40, -55.5f, 11, 2); }
            using (var br = new SolidBrush(Color.FromArgb(60, 110, 210))) g.FillRectangle(br, -50, -62, 9, 13);

            // santa
            using (var br = new SolidBrush(Color.FromArgb(205, 25, 35))) g.FillEllipse(br, -26, -70, 26, 34);
            using (var br = new SolidBrush(Color.FromArgb(30, 30, 30))) g.FillRectangle(br, -25, -52, 24, 4);
            using (var br = new SolidBrush(Color.FromArgb(235, 190, 70))) g.FillRectangle(br, -15, -53, 5, 6);
            using (var pen = new Pen(Color.FromArgb(205, 25, 35), 6)) { pen.StartCap = pen.EndCap = LineCap.Round; g.DrawLine(pen, -8, -60, 4, -50); }
            using (var br = new SolidBrush(Color.FromArgb(30, 30, 30))) g.FillEllipse(br, 1, -53, 6, 6);
            using (var br = new SolidBrush(Color.FromArgb(255, 214, 180))) g.FillEllipse(br, -19, -86, 15, 15);
            using (var br = new SolidBrush(Color.FromArgb(250, 250, 252)))
            {
                g.FillEllipse(br, -20, -79, 16, 16);
                g.FillEllipse(br, -11, -78, 9, 5);
            }
            using (var br = new SolidBrush(Color.FromArgb(240, 140, 130))) g.FillEllipse(br, -8, -80, 4, 3.5f);
            using (var br = new SolidBrush(Color.FromArgb(30, 30, 30))) g.FillEllipse(br, -8.5f, -83.5f, 2, 2);
            using (var br = new SolidBrush(Color.FromArgb(205, 25, 35)))
                g.FillPolygon(br, new[] { new PointF(-20, -84), new PointF(-4, -86), new PointF(-14, -97), new PointF(-30, -95) });
            using (var br = new SolidBrush(Color.White))
            {
                g.FillEllipse(br, -21, -88, 18, 5);
                g.FillEllipse(br, -34, -98, 7, 7);
            }

            // sleigh body
            using (var path = new GraphicsPath())
            {
                path.AddLine(-50, -10, -55, -44);
                path.AddBezier(-55, -44, -55, -53, -42, -53, -41, -44);
                path.AddLine(-41, -44, -34, -30);
                path.AddLine(-34, -30, 24, -30);
                path.AddBezier(24, -30, 36, -30, 44, -38, 42, -48);
                path.AddBezier(42, -48, 54, -42, 50, -12, 34, -10);
                path.CloseFigure();
                Color upper = santaAngry ? Color.FromArgb(43, 107, 54) : Color.FromArgb(225, 35, 45);
                Color lower = santaAngry ? Color.FromArgb(22, 53, 38) : Color.FromArgb(135, 10, 25);
                using (var br = new LinearGradientBrush(new RectangleF(-56, -54, 108, 46), upper, lower, LinearGradientMode.Vertical))
                    g.FillPath(br, path);
                using (var pen = new Pen(Color.FromArgb(240, 195, 80), 1.6f)) g.DrawPath(pen, path);
            }
            using (var pen = new Pen(Color.FromArgb(240, 195, 80), 1.2f))
            {
                g.DrawArc(pen, -20, -26, 22, 12, 200, 140);
                g.DrawArc(pen, 6, -26, 18, 12, 200, 140);
            }

            if (santaAngry) DrawRobotSanta(g);

            // runner
            using (var pen = new Pen(Color.FromArgb(235, 190, 75), 2.5f))
            {
                pen.StartCap = pen.EndCap = LineCap.Round;
                g.DrawLine(pen, -36, -10, -36, 0);
                g.DrawLine(pen, 0, -10, 0, 0);
                g.DrawLine(pen, 28, -10, 28, 0);
                using (var path = new GraphicsPath())
                {
                    path.AddLine(-54, 0, 40, 0);
                    path.AddBezier(40, 0, 56, 0, 60, -14, 50, -16);
                    g.DrawPath(pen, path);
                }
            }

            // reindeer
            float[] dx = { 82, 132, 182 };
            using (var rein = new Pen(Color.FromArgb(235, 195, 90), 1f))
            {
                g.DrawLine(rein, 44, -24, dx[0] - 14, -32);
                g.DrawLine(rein, dx[0] + 14, -32, dx[1] - 14, -32);
                g.DrawLine(rein, dx[1] + 14, -32, dx[2] - 14, -32);
                g.DrawBezier(rein, 5, -51, 60, -60, 140, -55, dx[2] + 12, -44);
            }
            for (int i = 0; i < 3; i++) DrawReindeer(g, dx[i], t * 11 + i * 1.3f, i == 2, santaAngry);
            g.Restore(st);
        }

        static void DrawReindeer(Graphics g, float x, float ph, bool lead, bool robotic)
        {
            float bob = (float)Math.Sin(ph) * 2;
            var body = robotic ? Color.FromArgb(94, 160, 173) : Color.FromArgb(150, 96, 56);
            float sw = (float)Math.Sin(ph) * 0.75f;
            using (var pen = new Pen(Color.FromArgb(105, 66, 38), 2.6f))
            {
                pen.StartCap = pen.EndCap = LineCap.Round;
                foreach (var leg in new[] { new { X = 11f, A = sw }, new { X = 7f, A = -sw }, new { X = -9f, A = -sw }, new { X = -13f, A = sw } })
                    g.DrawLine(pen, x + leg.X, -26 + bob, x + leg.X + (float)Math.Sin(leg.A) * 13, -26 + bob + (float)Math.Cos(leg.A) * 12);
            }
            using (var br = new SolidBrush(body))
            {
                g.FillEllipse(br, x - 18, -38 + bob, 36, 15);
                g.FillPolygon(br, new[] { new PointF(x + 10, -35 + bob), new PointF(x + 16, -50 + bob), new PointF(x + 23, -48 + bob), new PointF(x + 18, -31 + bob) });
                g.FillEllipse(br, x + 14, -56 + bob, 15, 9);
                g.FillEllipse(br, x + 13, -58 + bob, 5, 4);
            }
            using (var br = new SolidBrush(Color.FromArgb(205, 165, 125))) g.FillEllipse(br, x - 12, -29 + bob, 24, 6);
            using (var br = new SolidBrush(Color.FromArgb(185, 30, 40))) g.FillRectangle(br, x + 3, -38 + bob, 3, 15);
            using (var br = new SolidBrush(Color.FromArgb(250, 245, 240))) g.FillEllipse(br, x - 21, -38 + bob, 6, 5);
            using (var pen = new Pen(Color.FromArgb(95, 62, 36), 1.5f))
            {
                pen.StartCap = pen.EndCap = LineCap.Round;
                for (int k = 0; k < 2; k++)
                {
                    float ax = x + 17 + k * 4;
                    g.DrawLine(pen, ax, -55 + bob, ax - 4, -67 + bob);
                    g.DrawLine(pen, ax - 2, -61 + bob, ax - 8, -64 + bob);
                    g.DrawLine(pen, ax - 3, -64 + bob, ax + 1, -70 + bob);
                }
            }
            using (var br = new SolidBrush(Color.FromArgb(25, 25, 25))) g.FillEllipse(br, x + 21, -54 + bob, 2, 2);
            if (lead)
            {
                using (var br = new SolidBrush(Color.FromArgb(110, 255, 60, 50))) g.FillEllipse(br, x + 24.5f, -56 + bob, 10, 10);
                using (var br = new SolidBrush(Color.FromArgb(255, 40, 40))) g.FillEllipse(br, x + 27.5f, -53 + bob, 4, 4);
            }
            else using (var br = new SolidBrush(Color.FromArgb(50, 35, 25))) g.FillEllipse(br, x + 27.5f, -53 + bob, 3, 3);
        }

#if PREVIEW
        public static string PhysTest()
        {
            var e = new Engine();
            var m = new Mon(); m.B = new Rectangle(0, 0, 1280, 800); m.S = 1; e.mons.Add(m);
            var r = new Rectangle(140, 300, 600, 380);
            e.occ.Add(r);
            var p = new Pile(new IntPtr(1), r, false, 1, 0); p.Z = 0; e.pileList.Add(p);
            for (int c = 0; c < p.Cols; c++) p.Hgt[c] = 6;
            Settings.ModeVal = 1; Settings.Accumulate = true;
            var a = new Ball { Id = 1, R = 25, X = 300, Y = 100, S = 1 };
            e.balls.Add(a);
            for (int f = 0; f < 120; f++) e.UpdateBalls(1 / 60f);
            string res = "A resting=" + a.Resting + " y=" + a.Y + " bottom=" + (a.Y + a.R) + " (pile top=" + (300 - p.Hgt[53]) + ")";
            var b = new Ball { Id = 2, R = 18, X = 310, Y = 50, S = 1, Vx = 0 };
            e.balls.Add(b);
            for (int f = 0; f < 120; f++) e.UpdateBalls(1 / 60f);
            res += " | B below=" + (b.Below == a) + " y=" + b.Y;
            // roll a free ball along the snow and see it grow
            var c2 = new Ball { Id = 3, R = 8, X = 500, Y = 300 - 6 - 8, S = 1, Resting = true, Vx = 200 };
            e.balls.Add(c2);
            for (int f = 0; f < 60; f++) e.UpdateBalls(1 / 60f);
            res += " | rolled R=" + c2.R + " x=" + c2.X;
            // throw off the window edge -> should fall to the floor
            var d = new Ball { Id = 4, R = 10, X = 700, Y = 280, S = 1, Vx = 600, Vy = -300 };
            e.balls.Add(d);
            for (int f = 0; f < 240; f++) e.UpdateBalls(1 / 60f);
            res += " | thrown resting=" + d.Resting + " bottom=" + (d.Y + d.R) + " x=" + d.X;
            return res;
        }
#endif
    }
}
