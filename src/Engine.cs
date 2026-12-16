using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace WinSnow
{
    // ---------------------------------------------------------------- data

    enum K { Snow, Rain, Drop, Petal, Leaf, Firefly, Star, Chunk, Spark }

    class P
    {
        public K Kind;
        public float X, Y, Vx, Vy, Z, R, Phase, Freq, Sway, Rot, Vrot, Flip, FlipSpeed, Life, MaxLife, Alpha;
        public int Color;
        public bool Resting;
        public Pile RestPile;
        public Rectangle RestRect;
        public float RestT, RestDur;
    }

    class Pile
    {
        public const int CW = 3;               // column width, px
        public IntPtr H;
        public Rectangle R;
        public float[] Hgt;
        public int Cols, Z;
        public bool Seen, Taskbar, Alive = true;
        public float Cap, S, Total, Seed, SpillL, SpillR;

        public Pile(IntPtr h, Rectangle r, bool taskbar, float s, float seed)
        {
            H = h; Taskbar = taskbar; S = s; Seed = seed; SetRect(r);
        }

        public void SetRect(Rectangle r)
        {
            R = r;
            Cols = Math.Max(1, (r.Width + CW - 1) / CW);
            Hgt = new float[Cols];
            Total = 0;
            Cap = (Taskbar ? 16f : 12f) * S;
        }
    }

    class Mon
    {
        public Rectangle B, Work;
        public float S = 1;
        public bool Primary;
        public IntPtr Hwnd, MemDC, Dib, OldBmp, Bits;
        public Bitmap Bmp;
        public Engine.FrostSheet FrostSheet;
        public Mon FrostLayer;
        public int FrostLayerStep = -1, FrostLayerAlpha = -1;
        public Graphics G;
        public bool Shown, Fullscreen, AboveTaskbar;
        public List<P> Ps = new List<P>();
        public int[] Count = new int[9];
        public float SpawnAcc;
        public Matrix Mtx = new Matrix();
        public Bitmap[] Glow, StarHead;
        public Pen[] RainPens;
    }

    class Plow
    {
        public bool Active;
        public float X, BaseY, Left, Right, Carry, SprayAcc, S = 1, WheelRot;
        public Pile P;
        public readonly List<Mon> Stops = new List<Mon>();
        public int StopIndex;
    }

    // ---------------------------------------------------------------- engine

    partial class Engine
    {
        Thread th;
        volatile bool stop;
        readonly List<Mon> mons = new List<Mon>();
        readonly Dictionary<IntPtr, Pile> piles = new Dictionary<IntPtr, Pile>();
        readonly List<Pile> pileList = new List<Pile>();
        readonly List<RectangleF> occ = new List<RectangleF>();
        readonly List<IntPtr> zl = new List<IntPtr>();
        readonly Random rnd = new Random();
        readonly Plow plow = new Plow();
        readonly StringBuilder sb = new StringBuilder(256);
        N.EnumWindowsProc enumCb;
        N.MonitorEnumProc monCb;
        List<KeyValuePair<IntPtr, N.RECT>> monTmp = new List<KeyValuePair<IntPtr, N.RECT>>();
        IntPtr hInst;
        const string WndClass = "WinSnowOverlayWnd";
        uint myPid;
        string monSig = "";
        float t, wind;
        double lastAutoPlow = -100;
        int cx = int.MinValue, cy;
        bool hiddenIdle, stackChanged;
        int errCount;

        // shared sprites
        Bitmap[,] snowSpr;           // [radius bucket, alpha level]
        static readonly float[] AlphaLv = { 0.4f, 0.6f, 0.8f, 1f };
        GraphicsPath petalPath, leafPath;
        SolidBrush[] petalBr, leafBr;
        Pen[] leafVein;

        public void Start()
        {
            th = new Thread(Run);
            th.IsBackground = true;
            th.Name = "WinSnow render";
            th.Start();
            StartHook();
        }

        public void Stop()
        {
            stop = true;
            StopHook();
            if (th != null) th.Join(3000);
        }

        float Rnd(float a, float b) { return a + (float)rnd.NextDouble() * (b - a); }

        void Run()
        {
            try
            {
                Init();
                Loop();
            }
            catch (Exception ex) { Settings.Log("fatal: " + ex); }
            finally
            {
                try { DestroyMons(); } catch { }
                if (newYearCard != null) newYearCard.Dispose();
            }
        }

        void Init()
        {
            myPid = (uint)Process.GetCurrentProcess().Id;
            hInst = N.GetModuleHandle(null);
            var wc = new N.WNDCLASSEX();
            wc.cbSize = Marshal.SizeOf(typeof(N.WNDCLASSEX));
            wc.lpfnWndProc = N.GetProcAddress(N.LoadLibrary("user32.dll"), "DefWindowProcW");
            wc.hInstance = hInst;
            wc.lpszClassName = WndClass;
            N.RegisterClassEx(ref wc);

            enumCb = (h, l) => { zl.Add(h); return true; };
            monCb = (IntPtr hm, IntPtr dc, ref N.RECT rc, IntPtr d) => { monTmp.Add(new KeyValuePair<IntPtr, N.RECT>(hm, rc)); return true; };

            BuildSprites();
        }

        // ------------------------------------------------------------ main loop

        void Loop()
        {
            var sw = Stopwatch.StartNew();
            double last = 0, scanT = -1, monT = -10, topT = 0;
            while (!stop)
            {
                Pump();
                double frameStart = sw.Elapsed.TotalSeconds;
                float dt = (float)Math.Min(0.05, Math.Max(0.0005, frameStart - last));
                last = frameStart;

                try
                {
                    if (frameStart - monT > 1.0) { monT = frameStart; CheckMonitors(); }

                    UpdateFrost(frameStart, dt);
                    if (IsIdle())
                    {
                        if (!hiddenIdle) { HideAll(); hiddenIdle = true; }
                        Thread.Sleep(150);
                        continue;
                    }
                    hiddenIdle = false;
                    t += dt;

                    if (frameStart - scanT > 0.1) { scanT = frameStart; ScanWindows(); DetectFullscreen(); }
                    if (stackChanged || frameStart - topT > 2.0) { topT = frameStart; Retop(); }

                    if (Settings.PlowRequested) { Settings.PlowRequested = false; StartPlow(); }
                    if (Settings.ShakeRequested) { Settings.ShakeRequested = false; foreach (var p in pileList) Shed(p, true); }

                    Simulate(dt, frameStart);
                    foreach (var m in mons) Render(m);
                }
                catch (Exception ex)
                {
                    if (errCount++ < 20) Settings.Log("frame: " + ex);
                    Thread.Sleep(50);
                }

                // vsync-paced frame limiter
                double minFrame = 1.0 / Math.Max(15, Settings.Fps);
                int guard = 0;
                do
                {
                    if (N.DwmFlush() != 0) Thread.Sleep(8);
                } while (sw.Elapsed.TotalSeconds - frameStart < minFrame * 0.8 && ++guard < 6);
            }
        }

        void Pump()
        {
            N.MSG msg;
            while (N.PeekMessage(out msg, IntPtr.Zero, 0, 0, 1))
            {
                N.TranslateMessage(ref msg);
                N.DispatchMessage(ref msg);
            }
        }

        bool IsIdle()
        {
            if (Settings.NewYearTree || Settings.Mode != Mode.Off || plow.Active || Settings.PlowRequested || Settings.ShakeRequested) return false;
            if (balls.Count > 0 || santaOn || santaReturnAt >= 0 || santaGiftOn || Settings.SantaRequested || elfMonitor != null || elfCallMonitor != null || glassHits.Count > 0 || santaSpeechOn) return false;
            lock (evq) if (evq.Count > 0) return false;
            foreach (var m in mons) if (m.Ps.Count > 0) return false;
            foreach (var p in pileList) if (p.Total > 0.01f) return false;
            return true;
        }

        void HideAll()
        {
            foreach (var m in mons)
            {
                HideOverlay(m.FrostLayer);
                HideOverlay(m);
            }
        }

        static void HideOverlay(Mon m)
        {
            if (m == null || !m.Shown) return;
            N.ShowWindow(m.Hwnd, 0);
            m.Shown = false;
        }

        static void RaiseOverlay(Mon m)
        {
            N.SetWindowPos(m.Hwnd, N.HWND_TOPMOST, 0, 0, 0, 0, N.SWP_NOMOVE | N.SWP_NOSIZE | N.SWP_NOACTIVATE | N.SWP_NOOWNERZORDER);
        }

        void Retop()
        {
            foreach (var m in mons)
                if (m.FrostLayer != null && m.FrostLayer.Shown) RaiseOverlay(m.FrostLayer);
            foreach (var m in mons)
                if (m.Shown) RaiseOverlay(m);
        }

        // ------------------------------------------------------------ monitors & overlay windows

        void CheckMonitors()
        {
            monTmp.Clear();
            N.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, monCb, IntPtr.Zero);
            var sig = new StringBuilder();
            var infos = new List<Mon>();
            foreach (var kv in monTmp)
            {
                var mi = new N.MONITORINFO();
                mi.cbSize = Marshal.SizeOf(typeof(N.MONITORINFO));
                if (!N.GetMonitorInfo(kv.Key, ref mi)) continue;
                uint dx = 96, dy = 96;
                try { if (N.GetDpiForMonitor(kv.Key, 0, out dx, out dy) != 0) dx = 96; } catch { dx = 96; }
                var m = new Mon();
                m.B = Rectangle.FromLTRB(mi.rcMonitor.L, mi.rcMonitor.T, mi.rcMonitor.R, mi.rcMonitor.B);
                m.Work = Rectangle.FromLTRB(mi.rcWork.L, mi.rcWork.T, mi.rcWork.R, mi.rcWork.B);
                m.S = Math.Max(1f, Math.Min(3f, dx / 96f));
                m.Primary = (mi.dwFlags & 1) != 0;
                infos.Add(m);
                sig.Append(m.B).Append(m.S).Append(m.Primary).Append(';');
            }
            string s = sig.ToString();
            if (s == monSig)
            {
                for (int i = 0; i < mons.Count; i++) mons[i].Work = infos[i].Work;
                return;
            }
            monSig = s;
            DestroyMons();
            foreach (var m in infos) CreateMon(m);
            mons.AddRange(infos);
            plow.Active = false;
        }

        void CreateMon(Mon m)
        {
            CreateOverlay(m, "WinSnow");
            InitMonRes(m);
        }

        void CreateOverlay(Mon m, string title)
        {
            int w = m.B.Width, h = m.B.Height;
            m.Hwnd = N.CreateWindowEx(N.WS_EX_LAYERED | N.WS_EX_TRANSPARENT | N.WS_EX_TOPMOST | N.WS_EX_TOOLWINDOW | N.WS_EX_NOACTIVATE,
                WndClass, title, N.WS_POPUP, m.B.X, m.B.Y, w, h, IntPtr.Zero, IntPtr.Zero, hInst, IntPtr.Zero);
            IntPtr sdc = N.GetDC(IntPtr.Zero);
            m.MemDC = N.CreateCompatibleDC(sdc);
            N.ReleaseDC(IntPtr.Zero, sdc);
            var bi = new N.BITMAPINFOHEADER();
            bi.biSize = Marshal.SizeOf(typeof(N.BITMAPINFOHEADER));
            bi.biWidth = w; bi.biHeight = -h; bi.biPlanes = 1; bi.biBitCount = 32;
            m.Dib = N.CreateDIBSection(m.MemDC, ref bi, 0, out m.Bits, IntPtr.Zero, 0);
            m.OldBmp = N.SelectObject(m.MemDC, m.Dib);
            m.Bmp = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, m.Bits);
            m.G = Graphics.FromImage(m.Bmp);
            m.G.CompositingMode = CompositingMode.SourceOver;
            m.G.CompositingQuality = CompositingQuality.HighSpeed;
            m.G.InterpolationMode = InterpolationMode.Bilinear;
            m.G.SmoothingMode = SmoothingMode.AntiAlias;
            m.G.PixelOffsetMode = PixelOffsetMode.Half;
        }

        void InitMonRes(Mon m)
        {
            float S = m.S;
            m.Glow = new Bitmap[10];
            m.StarHead = new Bitmap[10];
            for (int i = 0; i < 10; i++)
            {
                float a = (i + 1) / 10f;
                m.Glow[i] = Dot(2.2f * S, 9f * S, a, 1.0f, Color.FromArgb(255, 255, 200), Color.FromArgb(190, 255, 90));
                m.StarHead[i] = Dot(1.5f * S, 5f * S, a, 0.7f, Color.White, Color.FromArgb(170, 200, 255));
            }
            m.RainPens = new Pen[4];
            for (int i = 0; i < 4; i++)
            {
                m.RainPens[i] = new Pen(Color.FromArgb(45 + i * 30, 205, 220, 240), (0.8f + 0.25f * i) * S);
                m.RainPens[i].StartCap = m.RainPens[i].EndCap = LineCap.Round;
            }
        }

        void DestroyMons()
        {
            foreach (var m in mons)
            {
                if (m.FrostLayer != null) DestroyOverlay(m.FrostLayer);
                DestroyOverlay(m);
                if (m.Glow != null) foreach (var b in m.Glow) b.Dispose();
                if (m.StarHead != null) foreach (var b in m.StarHead) b.Dispose();
                if (m.RainPens != null) foreach (var p in m.RainPens) p.Dispose();
            }
            mons.Clear();
        }

        static void DestroyOverlay(Mon m)
        {
            if (m.G != null) m.G.Dispose();
            if (m.Bmp != null) m.Bmp.Dispose();
            if (m.MemDC != IntPtr.Zero) { N.SelectObject(m.MemDC, m.OldBmp); N.DeleteDC(m.MemDC); }
            if (m.Dib != IntPtr.Zero) N.DeleteObject(m.Dib);
            if (m.Hwnd != IntPtr.Zero) N.DestroyWindow(m.Hwnd);
        }

        Mon MonAt(float x, float y)
        {
            foreach (var m in mons)
                if (x >= m.B.Left && x < m.B.Right && y >= m.B.Top && y < m.B.Bottom) return m;
            return null;
        }

        // ------------------------------------------------------------ window surfaces

        void ScanWindows()
        {
            zl.Clear();
            N.EnumWindows(enumCb, IntPtr.Zero);
            stackChanged = false;
            foreach (var m in mons) m.AboveTaskbar = false;
            IntPtr foreground = N.GetForegroundWindow();
            occ.Clear();
            foreach (var p in pileList) p.Seen = false;

            foreach (var h in zl)
            {
                if (!N.IsWindowVisible(h) || N.IsIconic(h)) continue;
                uint pid;
                N.GetWindowThreadProcessId(h, out pid);
                if (pid == myPid)
                {
                    foreach (var m in mons)
                        if (h == m.Hwnd) m.AboveTaskbar = true;
                    continue;
                }
                sb.Length = 0;
                N.GetClassName(h, sb, sb.Capacity);
                string cls = sb.ToString();
                bool taskbar = cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd";
                int cloaked;
                if (N.DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked != 0) continue;
                if (cls == "Progman" || cls == "WorkerW") continue;

                int ex = N.GetWindowLong(h, N.GWL_EXSTYLE);
                if (!taskbar && (ex & N.WS_EX_TRANSPARENT) != 0) continue;
                N.RECT rc;
                if (taskbar)
                {
                    if (!N.GetWindowRect(h, out rc)) continue;
                }
                else if (N.DwmGetWindowAttribute(h, 9, out rc, 16) != 0 && !N.GetWindowRect(h, out rc)) continue;
                var r = Rectangle.FromLTRB(rc.L, rc.T, rc.R, rc.B);
                if (r.Width <= 0 || r.Height <= 0) continue;

                // Screen-covering, non-activating tool windows can be mostly transparent
                // (for example browser overlays). Their frame is not an opaque surface.
                const int helperStyles = N.WS_EX_TOOLWINDOW | N.WS_EX_NOACTIVATE;
                if (!taskbar && h != foreground && (ex & helperStyles) == helperStyles && CoversMonitor(r)) continue;
                int z = occ.Count;
                occ.Add(r);

                bool surface = taskbar || ((ex & (N.WS_EX_TOOLWINDOW | N.WS_EX_NOACTIVATE)) == 0 && r.Width >= 120 && r.Height >= 60);
                if (!surface) continue;
                var mon = SurfaceMonitor(r);
                if (mon == null || r.Top <= mon.B.Top + 3 || r.Top >= mon.B.Bottom) continue;
                if (taskbar && mon.Shown && !mon.AboveTaskbar) stackChanged = true;

                Pile pile;
                if (piles.TryGetValue(h, out pile))
                {
                    if (pile.R != r) { MoveBallsWith(pile, r); Shed(pile, false); pile.SetRect(r); }
                }
                else
                {
                    pile = new Pile(h, r, taskbar, mon.S, Rnd(0, 100));
                    piles[h] = pile;
                    pileList.Add(pile);
                }
                pile.Z = z;
                pile.Seen = true;
            }

            for (int i = pileList.Count - 1; i >= 0; i--)
            {
                var p = pileList[i];
                if (p.Seen) continue;
                Shed(p, false);
                p.Alive = false;
                piles.Remove(p.H);
                pileList.RemoveAt(i);
            }
        }

        Mon SurfaceMonitor(Rectangle r)
        {
            foreach (var m in mons)
                if (r.Left < m.B.Right && r.Right > m.B.Left && r.Top >= m.B.Top && r.Top < m.B.Bottom)
                    return m;
            return null;
        }

        bool CoversMonitor(Rectangle r)
        {
            foreach (var m in mons)
                if (r.Left <= m.B.Left + 2 && r.Right >= m.B.Right - 2 &&
                    r.Top <= m.B.Top + 2 && r.Bottom >= m.B.Bottom - 2) return true;
            return false;
        }

        void DetectFullscreen()
        {
            foreach (var m in mons) m.Fullscreen = false;
            frostFullscreen = false;
            if (!Settings.HideFullscreen && !Settings.IdleFrost) return;
            IntPtr fg = N.GetForegroundWindow();
            if (fg == IntPtr.Zero) return;
            uint pid;
            N.GetWindowThreadProcessId(fg, out pid);
            if (pid == myPid) return;
            sb.Length = 0;
            N.GetClassName(fg, sb, sb.Capacity);
            string cls = sb.ToString();
            if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd") return;
            N.RECT rc;
            if (N.DwmGetWindowAttribute(fg, 9, out rc, 16) != 0 && !N.GetWindowRect(fg, out rc)) return;
            foreach (var m in mons)
                if (rc.L <= m.B.Left && rc.T <= m.B.Top && rc.R >= m.B.Right && rc.B >= m.B.Bottom)
                {
                    frostFullscreen = true;
                    m.Fullscreen = Settings.HideFullscreen;
                }
        }

        bool Occluded(Pile p, float x, float y)
        {
            for (int i = 0; i < p.Z && i < occ.Count; i++)
            {
                var o = occ[i];
                if (p.Taskbar && o.Bottom <= p.R.Top) continue;
                if (x >= o.Left && x < o.Right && y >= o.Top && y < o.Bottom) return true;
            }
            return false;
        }

        // returns the pile whose (visible) top line the segment y0->y1 crosses at x
        Pile Hit(float x, float y0, float y1, out float sy)
        {
            sy = 0;
            Pile hit = null;
            for (int i = 0; i < pileList.Count; i++)
            {
                var p = pileList[i];
                if (x < p.R.Left || x >= p.R.Right) continue;
                int c = (int)((x - p.R.Left) / Pile.CW);
                if (c < 0 || c >= p.Cols) continue;
                float top = p.R.Top - p.Hgt[c];
                if (y0 > top || y1 < top) continue;
                if (Occluded(p, x, top - 1) || Occluded(p, x, p.R.Top - 1)) continue;
                if (hit == null || top < sy || (top == sy && p.Z < hit.Z)) { sy = top; hit = p; }
            }
            return hit;
        }

        void AddSnow(Pile p, float x, float amt)
        {
            int c = (int)((x - p.R.Left) / Pile.CW);
            for (int k = -1; k <= 1; k++)
            {
                int cc = c + k;
                if (cc < 0 || cc >= p.Cols) continue;
                float cap = p.Cap * (0.86f + 0.14f * (float)Math.Sin(cc * 0.29f + p.Seed) * (float)Math.Sin(cc * 0.071f + p.Seed * 1.7f));
                float w = k == 0 ? 0.5f : 0.25f;
                p.Hgt[cc] = Math.Min(cap, p.Hgt[cc] + amt * w);
            }
        }

        void Shed(Pile p, bool shake)
        {
            if (p.Total <= 0.01f) { Array.Clear(p.Hgt, 0, p.Cols); p.Total = 0; return; }
            int step = Math.Max(1, p.Cols / (shake ? 160 : 90));
            float S = p.S;
            for (int i = 0; i < p.Cols; i += step)
            {
                float hh = p.Hgt[i];
                if (hh < 1f) continue;
                float x = p.R.Left + i * Pile.CW + 1.5f;
                var m = MonAt(x, p.R.Top - hh * 0.5f);
                if (m == null || m.Ps.Count > 4000) continue;
                int n = hh > 6 * S ? 2 : 1;
                for (int k = 0; k < n; k++)
                    AddChunk(m, x + Rnd(-2, 2) * S, p.R.Top - Rnd(0, hh), Rnd(-35, 35) * S, Rnd(shake ? -160 : -40, 10) * S, Rnd(1.1f, 2.6f) * S);
            }
            Array.Clear(p.Hgt, 0, p.Cols);
            p.Total = 0;
        }

        void AddChunk(Mon m, float x, float y, float vx, float vy, float r)
        {
            var c = new P();
            c.Kind = K.Chunk; c.X = x; c.Y = y; c.Vx = vx; c.Vy = vy; c.R = r; c.Life = 4; c.Alpha = 1;
            m.Ps.Add(c);
        }

        // ------------------------------------------------------------ simulation

        void Simulate(float dt, double now)
        {
            Mode mode = Settings.Mode;
            wind = (float)(Math.Sin(t * 0.11) * 0.6 + Math.Sin(t * 0.37 + 1.3) * 0.4);

            foreach (var m in mons)
            {
                if (!m.Fullscreen) Spawn(m, mode, dt);
                UpdateParticles(m, mode, dt);
            }
            UpdatePiles(mode, dt);

            if (!plow.Active && Settings.AutoPlow && now - lastAutoPlow > 25)
            {
                foreach (var p in pileList)
                    if (p.Taskbar && p.Total / p.Cols > p.Cap * 0.5f) { StartPlow(); break; }
            }
            if (plow.Active) { lastAutoPlow = now; UpdatePlow(dt); }

            UpdateFun(dt, now);
#if !PREVIEW
            CursorSweep(dt);
#endif
        }

        void Spawn(Mon m, Mode mode, float dt)
        {
            float S = m.S;
            float area = (float)m.B.Width * m.B.Height / (1920f * 1080f) / (S * S);
            float H = m.B.Height;
            switch (mode)
            {
                case Mode.Snow:
                case Mode.HeavySnow:
                    {
                        bool heavy = mode == Mode.HeavySnow;
                        float target = (heavy ? 560 : 240) * area * (Settings.SnowAmount / 100f);
                        if (m.Count[(int)K.Snow] > target * 1.2f) break;
                        float rate = target * (heavy ? 90 : 62) * S / H * (Settings.SnowSpeed / 100f);
                        m.SpawnAcc += rate * dt;
                        while (m.SpawnAcc >= 1) { m.SpawnAcc -= 1; m.Ps.Add(NewSnow(m, heavy)); }
                        break;
                    }
                case Mode.Rain:
                    {
                        float target = 280 * area;
                        float rate = target * 1300 * S / H;
                        m.SpawnAcc += rate * dt;
                        while (m.SpawnAcc >= 1)
                        {
                            m.SpawnAcc -= 1;
                            var p = new P();
                            p.Kind = K.Rain; p.Z = (float)Math.Pow(rnd.NextDouble(), 1.3);
                            p.Vy = (950 + 650 * p.Z) * S; p.Vx = (90 + 50 * p.Z) * S;
                            p.R = (11 + 20 * p.Z) * S;
                            p.X = m.B.Left + Rnd(-0.15f, 1.05f) * m.B.Width; p.Y = m.B.Top - Rnd(0, 60) * S;
                            m.Ps.Add(p);
                        }
                        break;
                    }
                case Mode.Sakura:
                case Mode.Leaves:
                    {
                        bool leaf = mode == Mode.Leaves;
                        float target = (leaf ? 42 : 70) * area;
                        float rate = target * (leaf ? 70 : 50) * S / H;
                        m.SpawnAcc += rate * dt;
                        while (m.SpawnAcc >= 1)
                        {
                            m.SpawnAcc -= 1;
                            var p = new P();
                            p.Kind = leaf ? K.Leaf : K.Petal;
                            p.Z = (float)rnd.NextDouble();
                            p.R = (leaf ? 16 + 12 * p.Z : 10 + 8 * p.Z) * S;
                            p.Vy = (leaf ? 45 + 45 * p.Z : 32 + 38 * p.Z) * S;
                            p.Sway = (leaf ? 35 : 22) * S * Rnd(0.6f, 1.3f);
                            p.Freq = Rnd(0.6f, 1.6f);
                            p.Phase = Rnd(0, 6.28f);
                            p.Rot = Rnd(0, 360); p.Vrot = Rnd(-140, 140) * (leaf ? 1.5f : 1f);
                            p.Flip = Rnd(0, 6.28f); p.FlipSpeed = Rnd(1.5f, 4.5f);
                            p.Color = rnd.Next(leaf ? leafBr.Length / 2 : petalBr.Length / 2);
                            p.X = m.B.Left + Rnd(-0.1f, 1.0f) * m.B.Width; p.Y = m.B.Top - p.R * 2;
                            p.Alpha = 1;
                            m.Ps.Add(p);
                        }
                        break;
                    }
                case Mode.Fireflies:
                    {
                        float target = 30 * area;
                        if (m.Count[(int)K.Firefly] < target)
                        {
                            m.SpawnAcc += 4 * dt;
                            while (m.SpawnAcc >= 1)
                            {
                                m.SpawnAcc -= 1;
                                var p = new P();
                                p.Kind = K.Firefly;
                                p.X = m.B.Left + Rnd(0.02f, 0.98f) * m.B.Width;
                                p.Y = m.B.Top + Rnd(0.35f, 0.97f) * m.B.Height;
                                p.Rot = Rnd(0, 6.28f); p.Vx = Rnd(14, 34) * S;
                                p.Phase = Rnd(0, 6.28f); p.Freq = Rnd(1.2f, 2.8f);
                                p.Alpha = 0;
                                m.Ps.Add(p);
                            }
                        }
                        break;
                    }
                case Mode.Starfall:
                    {
                        float rate = 0.55f * (float)Math.Sqrt(Math.Max(0.3f, area));
                        if (rnd.NextDouble() < rate * dt)
                        {
                            var p = new P();
                            p.Kind = K.Star;
                            float dir = rnd.Next(2) == 0 ? -1 : 1;
                            float ang = Rnd(16, 34) * (float)Math.PI / 180f;
                            float sp = Rnd(650, 1100) * S;
                            p.Vx = dir * sp * (float)Math.Cos(ang); p.Vy = sp * (float)Math.Sin(ang);
                            p.X = m.B.Left + (dir > 0 ? Rnd(0f, 0.65f) : Rnd(0.35f, 1f)) * m.B.Width;
                            p.Y = m.B.Top + Rnd(0.02f, 0.4f) * m.B.Height;
                            p.R = Rnd(110, 240) * S;
                            p.Life = p.MaxLife = Rnd(0.6f, 1.1f);
                            m.Ps.Add(p);
                        }
                        break;
                    }
            }
        }

        P NewSnow(Mon m, bool heavy)
        {
            float S = m.S;
            var p = new P();
            p.Kind = K.Snow;
            p.Z = (float)Math.Pow(rnd.NextDouble(), 1.4);
            p.R = (0.8f + 2.5f * p.Z + (heavy ? 0.7f : 0f)) * S * Rnd(0.85f, 1.15f);
            p.Vy = (24 + 68 * p.Z) * S * (heavy ? 1.35f : 1f) * Rnd(0.85f, 1.15f);
            p.Sway = (6 + 18 * p.Z) * S;
            p.Freq = Rnd(0.5f, 1.4f);
            p.Phase = Rnd(0, 6.28f);
            p.Alpha = 0.45f + 0.55f * p.Z;
            p.X = m.B.Left + Rnd(-0.1f, 1.1f) * m.B.Width;
            p.Y = m.B.Top - p.R - Rnd(0, 30) * S;
            return p;
        }

        void UpdateParticles(Mon m, Mode mode, float dt)
        {
            float S = m.S;
            var ps = m.Ps;
            Array.Clear(m.Count, 0, m.Count.Length);
            bool accum = Settings.Accumulate;
            float snowSpeed = Settings.SnowSpeed / 100f;
            float bottom = m.B.Bottom + 12 * S;
            float left = m.B.Left - 80 * S, right = m.B.Right + 80 * S;
            float windSnow = wind * (mode == Mode.HeavySnow ? 65 : 24) * S;
            float windLeaf = wind * (mode == Mode.Leaves ? 70 : 45) * S;

            for (int i = ps.Count - 1; i >= 0; i--)
            {
                var p = ps[i];
                bool dead = false;
                switch (p.Kind)
                {
                    case K.Snow:
                        {
                            p.Phase += p.Freq * dt;
                            float nx = p.X + (windSnow * (0.3f + 0.7f * p.Z) + (float)Math.Sin(p.Phase) * p.Sway) * dt;
                            float ny = p.Y + p.Vy * snowSpeed * dt;
                            if (p.Z > 0.28f)
                            {
                                float sy;
                                var pile = Hit(nx, p.Y, ny, out sy);
                                if (pile != null)
                                {
                                    if (accum) AddSnow(pile, nx, (2.6f + 3.6f * p.Z) * S);
                                    dead = true; break;
                                }
                            }
                            p.X = nx; p.Y = ny;
                            dead = p.Y > bottom || p.X < left || p.X > right;
                            break;
                        }
                    case K.Rain:
                        {
                            float nx = p.X + (p.Vx + wind * 60 * S) * dt;
                            float ny = p.Y + p.Vy * dt;
                            if (p.Z > 0.3f)
                            {
                                float sy;
                                var pile = Hit(nx, p.Y, ny, out sy);
                                if (pile != null)
                                {
                                    if (ps.Count < 3000)
                                        for (int k = 0; k < 2; k++)
                                        {
                                            var d = new P();
                                            d.Kind = K.Drop; d.X = nx; d.Y = sy - 1;
                                            d.Vx = Rnd(-90, 90) * S; d.Vy = -Rnd(60, 150) * S;
                                            d.Life = d.MaxLife = Rnd(0.2f, 0.35f); d.R = Rnd(0.7f, 1.2f) * S;
                                            ps.Add(d);
                                        }
                                    dead = true; break;
                                }
                            }
                            p.X = nx; p.Y = ny;
                            dead = p.Y - p.R > bottom || p.X > right + p.R;
                            break;
                        }
                    case K.Drop:
                    case K.Chunk:
                    case K.Spark:
                        {
                            float g = p.Kind == K.Spark ? 25 * S : 900 * S;
                            p.Vy += g * dt;
                            p.Vx *= 1 - Math.Min(1, 0.9f * dt);
                            p.X += p.Vx * dt; p.Y += p.Vy * dt;
                            p.Life -= dt;
                            dead = p.Life <= 0 || p.Y > bottom;
                            break;
                        }
                    case K.Petal:
                    case K.Leaf:
                        {
                            if (p.Resting)
                            {
                                if (!p.RestPile.Alive || p.RestPile.R != p.RestRect) { p.Resting = false; p.Vy *= 0.6f; break; }
                                p.RestT += dt;
                                if (p.RestT > p.RestDur) { p.Alpha -= dt * 0.6f; dead = p.Alpha <= 0; }
                                break;
                            }
                            p.Phase += p.Freq * dt;
                            p.Flip += p.FlipSpeed * dt;
                            p.Rot += p.Vrot * dt;
                            float s = (float)Math.Sin(p.Phase);
                            float nx = p.X + (windLeaf * (0.4f + 0.6f * p.Z) + s * p.Sway) * dt;
                            float ny = p.Y + p.Vy * (0.65f + 0.35f * Math.Abs(s)) * dt;
                            if (p.Z > 0.35f)
                            {
                                float sy;
                                var pile = Hit(nx, p.Y, ny, out sy);
                                if (pile != null && rnd.NextDouble() < 0.85)
                                {
                                    p.Resting = true; p.RestPile = pile; p.RestRect = pile.R;
                                    p.X = nx; p.Y = sy - p.R * 0.12f;
                                    p.Rot = Rnd(-18, 18); p.Flip = Rnd(-0.5f, 0.5f);
                                    p.RestT = 0; p.RestDur = Rnd(3, 9);
                                    break;
                                }
                            }
                            p.X = nx; p.Y = ny;
                            dead = p.Y - p.R > bottom || p.X < left || p.X > right;
                            break;
                        }
                    case K.Firefly:
                        {
                            p.Rot += Rnd(-2.2f, 2.2f) * dt * 2;
                            float minY = m.B.Top + m.B.Height * 0.3f;
                            if (p.Y < minY) p.Rot += (1.57f - p.Rot % 6.283f) * dt;
                            p.X += (float)Math.Cos(p.Rot) * p.Vx * dt;
                            p.Y += (float)Math.Sin(p.Rot) * p.Vx * 0.6f * dt;
                            if (p.X < m.B.Left + 5 || p.X > m.B.Right - 5) { p.Rot = 3.1416f - p.Rot; p.X = Math.Max(m.B.Left + 5, Math.Min(m.B.Right - 5, p.X)); }
                            if (p.Y > m.B.Bottom - 5) { p.Rot = -p.Rot; p.Y = m.B.Bottom - 5; }
                            p.Phase += p.Freq * dt;
                            if (mode == Mode.Fireflies) p.Alpha = Math.Min(1, p.Alpha + dt * 0.5f);
                            else { p.Alpha -= dt * 0.8f; dead = p.Alpha <= 0; }
                            break;
                        }
                    case K.Star:
                        {
                            p.X += p.Vx * dt; p.Y += p.Vy * dt;
                            p.Life -= dt;
                            if (rnd.NextDouble() < 25 * dt && ps.Count < 3000)
                            {
                                var sp = new P();
                                sp.Kind = K.Spark; sp.X = p.X + Rnd(-3, 3) * S; sp.Y = p.Y + Rnd(-3, 3) * S;
                                sp.Vx = p.Vx * 0.05f; sp.Vy = Rnd(5, 25) * S; sp.Life = sp.MaxLife = Rnd(0.35f, 0.7f); sp.R = Rnd(0.6f, 1.1f) * S;
                                ps.Add(sp);
                            }
                            dead = p.Life <= 0;
                            break;
                        }
                }
                if (dead)
                {
                    int last = ps.Count - 1;
                    ps[i] = ps[last];
                    ps.RemoveAt(last);
                }
                else m.Count[(int)p.Kind]++;
            }
        }

        void UpdatePiles(Mode mode, float dt)
        {
            bool snowing = mode == Mode.Snow || mode == Mode.HeavySnow;
            bool melt = !Settings.Accumulate || !snowing;
            foreach (var p in pileList)
            {
                if (p.Total <= 0.01f && !snowing) continue;
                float[] h = p.Hgt;
                int n = p.Cols;
                if (melt)
                {
                    float r = 0.45f * p.S * dt;
                    for (int i = 0; i < n; i++) h[i] = Math.Max(0, h[i] - r);
                }
                // angle of repose relaxation (alternate direction to keep it symmetric)
                float lim = 1.15f * p.S;
                bool fwd = ((int)(t * 60) & 1) == 0;
                for (int k = 0; k < n - 1; k++)
                {
                    int i = fwd ? k : n - 2 - k;
                    float d = h[i] - h[i + 1];
                    if (d > lim) { float mv = (d - lim) * 0.5f; h[i] -= mv; h[i + 1] += mv; }
                    else if (d < -lim) { float mv = (-d - lim) * 0.5f; h[i + 1] -= mv; h[i] += mv; }
                }
                float edge = lim * 1.6f;
                if (h[0] > edge) { p.SpillL += h[0] - edge; h[0] = edge; }
                if (h[n - 1] > edge) { p.SpillR += h[n - 1] - edge; h[n - 1] = edge; }
                if (p.SpillL > 3 * p.S) { SpillChunk(p.R.Left - 1, p.R.Top - edge, -1, p.S); p.SpillL = 0; }
                if (p.SpillR > 3 * p.S) { SpillChunk(p.R.Right + 1, p.R.Top - edge, 1, p.S); p.SpillR = 0; }

                float tot = 0;
                for (int i = 0; i < n; i++) tot += h[i];
                p.Total = tot;
            }
        }

        void SpillChunk(float x, float y, float dir, float S)
        {
            var m = MonAt(x, y);
            if (m == null || m.Ps.Count > 4000) return;
            AddChunk(m, x, y, dir * Rnd(5, 30) * S, Rnd(-10, 10) * S, Rnd(1.2f, 2.4f) * S);
        }

        // ------------------------------------------------------------ snowplough

        void StartPlow()
        {
            if (plow.Active) return;
            plow.Stops.Clear();
            foreach (var m in mons)
                if (!m.Fullscreen) plow.Stops.Add(m);
            if (plow.Stops.Count == 0) return;
            plow.Stops.Sort((a, b) =>
            {
                int horizontal = b.B.Right.CompareTo(a.B.Right);
                return horizontal != 0 ? horizontal : b.B.Bottom.CompareTo(a.B.Bottom);
            });
            plow.StopIndex = 0;
            plow.P = null;
            plow.Carry = plow.SprayAcc = plow.WheelRot = 0;
            SetPlowStop(plow.Stops[0], false);
            plow.Active = true;
        }

        Pile PlowTaskbar(Mon m)
        {
            Pile best = null;
            foreach (var p in pileList)
                if (p.Taskbar && p.Alive && SurfaceMonitor(p.R) == m && (best == null || p.Total > best.Total))
                    best = p;
            return best;
        }

        void SetPlowStop(Mon m, bool continuous)
        {
            plow.P = PlowTaskbar(m);
            var p = plow.P;
            plow.S = p == null ? m.S : p.S;
            plow.BaseY = p == null ? m.B.Bottom - 1 : p.R.Top;
            plow.Left = p == null ? m.B.Left : Math.Max(m.B.Left, p.R.Left);
            plow.Right = p == null ? m.B.Right : Math.Min(m.B.Right, p.R.Right);
            if (!continuous)
            {
                plow.X = plow.Right + 8 * plow.S;
                plow.Carry = plow.SprayAcc = 0;
            }
        }

        void UpdatePlow(float dt)
        {
            float S = plow.S;
            float speed = 155 * S;
            plow.X -= speed * dt;
            plow.WheelRot += speed * dt / (7 * S);
            var p = plow.P;
            if (p != null && p.Alive)
            {
                float removed = 0;
                int c0 = (int)((plow.X - 3 * S - p.R.Left) / Pile.CW);
                int c1 = (int)((plow.X + 10 * S - p.R.Left) / Pile.CW);
                for (int c = Math.Max(0, c0); c <= Math.Min(p.Cols - 1, c1); c++)
                {
                    removed += p.Hgt[c];
                    p.Hgt[c] = 0;
                }
                p.Total = Math.Max(0, p.Total - removed);
                plow.Carry += removed;
                plow.SprayAcc += removed * 0.25f / S;
                float mw = MoundW();
                var m = MonAt(plow.X, plow.BaseY - 2);
                int spawned = 0;
                while (plow.SprayAcc >= 1 && spawned < 10)
                {
                    plow.SprayAcc -= 1; spawned++;
                    if (m != null && m.Ps.Count < 4000)
                        AddChunk(m, plow.X - mw * Rnd(0.2f, 0.7f), plow.BaseY - MoundH() * Rnd(0.5f, 1f),
                            -Rnd(70, 230) * S, -Rnd(100, 260) * S, Rnd(1.1f, 2.6f) * S);
                }
                if (plow.SprayAcc > 30) plow.SprayAcc = 30;
            }
            int next = plow.StopIndex + 1;
            while (next < plow.Stops.Count && plow.Stops[next].Fullscreen) next++;
            if (next == plow.Stops.Count)
            {
                if (plow.X + 90 * S < plow.Left) plow.Active = false;
                return;
            }

            var monitor = plow.Stops[next];
            var nextBar = PlowTaskbar(monitor);
            float nextRight = nextBar == null ? monitor.B.Right : Math.Min(monitor.B.Right, nextBar.R.Right);
            float nextY = nextBar == null ? monitor.B.Bottom - 1 : nextBar.R.Top;
            bool continuous = Math.Abs(plow.Left - nextRight) <= 2 && Math.Abs(plow.BaseY - nextY) <= 2;
            if (continuous ? plow.X <= plow.Left : plow.X + 90 * S < plow.Left)
            {
                plow.StopIndex = next;
                SetPlowStop(monitor, continuous);
            }
        }

        float MoundW() { return Math.Min(46 * plow.S, 4 * plow.S + plow.Carry * 0.02f); }
        float MoundH() { return Math.Min(17 * plow.S, (float)Math.Sqrt(plow.Carry / plow.S) * 0.28f * plow.S); }

        // ------------------------------------------------------------ cursor sweeps snow

        void CursorSweep(float dt)
        {
            N.POINT pt;
            if (!N.GetCursorPos(out pt)) return;
            if (cx == int.MinValue) { cx = pt.X; cy = pt.Y; return; }
            float vx = (pt.X - cx) / dt, vy = (pt.Y - cy) / dt;
            int px = cx, py = cy;
            cx = pt.X; cy = pt.Y;
            if (!Settings.CursorSweep || grabbed != null) return;
            float sp = (float)Math.Sqrt(vx * vx + vy * vy);
            if (sp < 120) return;

            // sample along the cursor path so fast swipes still hit
            int steps = Math.Min(12, 1 + (int)(Math.Sqrt((pt.X - px) * (pt.X - px) + (pt.Y - py) * (pt.Y - py)) / 6));
            foreach (var p in pileList)
            {
                if (p.Total < 0.5f) continue;
                float S = p.S;
                for (int s = 1; s <= steps; s++)
                {
                    float x = px + (pt.X - px) * s / (float)steps;
                    float y = py + (pt.Y - py) * s / (float)steps;
                    if (x < p.R.Left || x >= p.R.Right) continue;
                    int c = (int)((x - p.R.Left) / Pile.CW);
                    float snowTop = p.R.Top - p.Hgt[c];
                    if (p.Hgt[c] < 0.6f || y < snowTop || y >= p.R.Top) continue;
                    if (Settings.Snowballs && sp < 900 * S) continue;
                    if (Occluded(p, x, p.R.Top - 1)) continue;
                    int rc = (int)(9 * S / Pile.CW) + 1;
                    float tot = 0;
                    for (int cc = Math.Max(0, c - rc); cc <= Math.Min(p.Cols - 1, c + rc); cc++)
                    {
                        float rem = p.Hgt[cc] * 0.85f;
                        p.Hgt[cc] -= rem; tot += rem;
                    }
                    var m = MonAt(x, y);
                    if (m == null) continue;
                    int n = Math.Min(14, (int)(tot / (2.5f * S)));
                    float bvx = Math.Max(-450 * S, Math.Min(450 * S, vx * 0.35f));
                    for (int k = 0; k < n && m.Ps.Count < 4000; k++)
                        AddChunk(m, x + Rnd(-6, 6) * S, p.R.Top - Rnd(0, p.Cap * 0.6f), bvx + Rnd(-50, 50) * S, -Rnd(60, 190) * S, Rnd(1.1f, 2.5f) * S);
                }
            }
        }

        // ------------------------------------------------------------ rendering

        void Render(Mon m)
        {
            RenderFrostLayer(m);
            bool need = !m.Fullscreen && (m.Ps.Count > 0 || PilesOn(m) || PlowOn(m) || BallsOn(m) || SantaOnMonitor(m) || elfMonitor == m || GlassOnMonitor(m) || SantaSpeechOn(m) || (santaGiftOn && santaGiftMon == m) || (Settings.NewYearTree && m.Primary));
            if (!need)
            {
                HideOverlay(m);
                return;
            }
            N.ZeroMemory(m.Bits, new UIntPtr((ulong)m.B.Width * (ulong)m.B.Height * 4UL));
            var g = m.G;
            DrawPiles(m, g);
            DrawBalls(m, g);
            if (plow.Active && PlowOn(m)) DrawPlow(m, g);
            DrawParticles(m, g);
            if (santaGiftOn && santaGiftMon == m) DrawSantaGift(m, g);
            if (SantaOnMonitor(m)) DrawSanta(m, g);
            if (elfMonitor == m) DrawElf(m, g);
            if (Settings.NewYearTree && m.Primary) DrawNewYear(m, g);
            DrawGlass(m, g);
            if (SantaSpeechOn(m)) DrawSantaSpeech(m, g);
            g.Flush(FlushIntention.Sync);
            PresentOverlay(m, 255);
        }

        static bool PresentOverlay(Mon m, byte opacity)
        {
            var dst = new N.POINT(m.B.X, m.B.Y);
            var size = new N.SIZE(m.B.Width, m.B.Height);
            var src = new N.POINT(0, 0);
            var bl = new N.BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
            N.UpdateLayeredWindow(m.Hwnd, IntPtr.Zero, ref dst, ref size, m.MemDC, ref src, 0, ref bl, 2);
            if (!m.Shown)
            {
                N.ShowWindow(m.Hwnd, 4); // SW_SHOWNOACTIVATE
                RaiseOverlay(m);
                m.Shown = true;
            }
            return true;
        }

        bool PilesOn(Mon m)
        {
            foreach (var p in pileList)
                if (p.Total > 0.3f && p.R.Right > m.B.Left && p.R.Left < m.B.Right && p.R.Top >= m.B.Top && p.R.Top - p.Cap <= m.B.Bottom) return true;
            return false;
        }

        bool PlowOn(Mon m)
        {
            if (!plow.Active) return false;
            float S = plow.S;
            return plow.X - 60 * S < m.B.Right && plow.X + 90 * S > m.B.Left && plow.BaseY > m.B.Top && plow.BaseY - 50 * S < m.B.Bottom;
        }

        void DrawPiles(Mon m, Graphics g)
        {
            float ox = m.B.Left, oy = m.B.Top;
            foreach (var p in pileList)
            {
                if (p.Total <= 0.3f) continue;
                if (p.R.Right <= m.B.Left || p.R.Left >= m.B.Right || p.R.Top < m.B.Top || p.R.Top - p.Cap > m.B.Bottom) continue;
                float[] h = p.Hgt;
                int a = 0, b = p.Cols - 1;
                while (a < b && h[a] < 0.05f) a++;
                while (b > a && h[b] < 0.05f) b--;
                if (b - a < 1) continue;

                var band = new RectangleF(p.R.Left, p.R.Top - p.Cap - 2, p.R.Width, p.Cap + 3);
                g.ResetClip();
                for (int i = 0; i < p.Z && i < occ.Count; i++)
                {
                    var o = occ[i];
                    if (p.Taskbar && o.Bottom <= p.R.Top) continue;
                    if (o.IntersectsWith(band)) g.ExcludeClip(new Rectangle((int)(o.X - ox), (int)(o.Y - oy), (int)o.Width, (int)o.Height));
                }

                float top = p.R.Top - oy + 1f;
                int cnt = b - a + 1;
                var pts = new PointF[cnt + 2];
                float x0 = p.R.Left - ox;
                pts[0] = new PointF(x0 + a * Pile.CW, top);
                for (int i = 0; i < cnt; i++)
                    pts[i + 1] = new PointF(Math.Min(x0 + (a + i) * Pile.CW + Pile.CW * 0.5f, p.R.Right - ox), top - h[a + i]);
                pts[cnt + 1] = new PointF(Math.Min(x0 + (b + 1) * Pile.CW, p.R.Right - ox), top);

                using (var br = new LinearGradientBrush(new RectangleF(0, top - p.Cap - 1, 10, p.Cap + 2),
                    Color.FromArgb(252, 255, 255, 255), Color.FromArgb(245, 205, 220, 242), LinearGradientMode.Vertical))
                    g.FillPolygon(br, pts);
                using (var pen = new Pen(Color.FromArgb(90, 160, 185, 225), 0.8f * p.S))
                    g.DrawLine(pen, pts[0].X, top, pts[cnt + 1].X, top);
            }
            g.ResetClip();
        }

        void DrawParticles(Mon m, Graphics g)
        {
            float ox = m.B.Left, oy = m.B.Top;
            float S = m.S;
            foreach (var p in m.Ps)
            {
                float x = p.X - ox, y = p.Y - oy;
                switch (p.Kind)
                {
                    case K.Snow:
                        DrawSnowDot(g, x, y, p.R, p.Alpha);
                        break;
                    case K.Chunk:
                        DrawSnowDot(g, x, y, p.R, Math.Min(1, p.Life * 2));
                        break;
                    case K.Drop:
                        DrawSnowDot(g, x, y, p.R, 0.6f * p.Life / p.MaxLife);
                        break;
                    case K.Spark:
                        if (p.Color == 1) DrawGold(g, x, y, p.Life / p.MaxLife);
                        else DrawSnowDot(g, x, y, p.R, p.Life / p.MaxLife);
                        break;
                    case K.Rain:
                        {
                            int lv = Math.Min(3, (int)(p.Z * 4));
                            float vx = p.Vx + wind * 60 * S;
                            float k = p.R / p.Vy;
                            g.DrawLine(m.RainPens[lv], x, y, x - vx * k, y - p.R);
                            break;
                        }
                    case K.Petal:
                    case K.Leaf:
                        {
                            bool leaf = p.Kind == K.Leaf;
                            float c = (float)Math.Cos(p.Flip);
                            int idx = p.Color * 2 + (c < 0 ? 1 : 0);
                            var mtx = m.Mtx;
                            mtx.Reset();
                            mtx.Translate(x, y);
                            mtx.Rotate(p.Rot);
                            mtx.Scale(p.R * Math.Max(0.18f, Math.Abs(c)), p.R);
                            g.Transform = mtx;
                            if (p.Alpha < 0.99f)
                            {
                                var baseC = (leaf ? leafBr : petalBr)[idx].Color;
                                using (var br = new SolidBrush(Color.FromArgb((int)(baseC.A * Math.Max(0, p.Alpha)), baseC)))
                                    g.FillPath(br, leaf ? leafPath : petalPath);
                            }
                            else g.FillPath((leaf ? leafBr : petalBr)[idx], leaf ? leafPath : petalPath);
                            if (leaf && p.Alpha > 0.5f) g.DrawLine(leafVein[idx], -0.62f, 0, 0.42f, 0);
                            g.ResetTransform();
                            break;
                        }
                    case K.Firefly:
                        {
                            float s = (float)Math.Sin(p.Phase);
                            float br = 0.18f + 0.82f * s * s;
                            int lv = (int)(br * p.Alpha * 10) - 1;
                            if (lv >= 0) DrawSprite(g, m.Glow[Math.Min(9, lv)], x, y);
                            break;
                        }
                    case K.Star:
                        {
                            float f = 1 - p.Life / p.MaxLife;
                            float env = (float)Math.Sin(Math.PI * f);
                            float sp = (float)Math.Sqrt(p.Vx * p.Vx + p.Vy * p.Vy);
                            float L = p.R * (0.35f + 0.65f * env);
                            float tx = x - p.Vx / sp * L, ty = y - p.Vy / sp * L;
                            if (L > 2)
                            {
                                using (var br = new LinearGradientBrush(new PointF(x, y), new PointF(tx, ty),
                                    Color.FromArgb((int)(230 * env), 255, 255, 255), Color.FromArgb(0, 150, 190, 255)))
                                using (var pen = new Pen(br, 2.2f * S))
                                {
                                    pen.StartCap = pen.EndCap = LineCap.Round;
                                    g.DrawLine(pen, x, y, tx, ty);
                                }
                            }
                            int lv = (int)(env * 10) - 1;
                            if (lv >= 0) DrawSprite(g, m.StarHead[Math.Min(9, lv)], x, y);
                            break;
                        }
                }
            }
        }

        void DrawSnowDot(Graphics g, float x, float y, float r, float alpha)
        {
            if (alpha <= 0.05f) return;
            int ri = Math.Max(0, Math.Min(snowSpr.GetLength(0) - 1, (int)Math.Round(r * 2) - 1));
            int ai;
            if (alpha >= 0.9f) ai = 3; else if (alpha >= 0.7f) ai = 2; else if (alpha >= 0.5f) ai = 1; else ai = 0;
            DrawSprite(g, snowSpr[ri, ai], x, y);
        }

        static void DrawSprite(Graphics g, Bitmap b, float x, float y)
        {
            float hs = b.Width * 0.5f;
            g.DrawImage(b, x - hs, y - hs, b.Width, b.Height);
        }

        void DrawPlow(Mon m, Graphics g)
        {
            float S = plow.S * 1.2f;
            var st = g.Save();
            g.ResetClip();
            float bob = (float)Math.Sin(t * 22) * 0.35f * S;
            g.TranslateTransform(plow.X - m.B.Left, plow.BaseY - m.B.Top + 1 + bob);
            g.ScaleTransform(S, S);

            // headlight cone
            using (var br = new LinearGradientBrush(new PointF(14, -18), new PointF(-70, -18), Color.FromArgb(90, 255, 235, 160), Color.FromArgb(0, 255, 235, 160)))
                g.FillPolygon(br, new[] { new PointF(14, -19), new PointF(-70, -34), new PointF(-70, -1), new PointF(14, -16) });

            // pushed snow mound
            float mw = MoundW() / S, mh = MoundH() / S;
            if (mh > 1.2f)
            {
                using (var path = new GraphicsPath())
                {
                    path.AddArc(-mw + 3, -mh, mw, mh * 2, 180, 180);
                    path.CloseFigure();
                    using (var br = new LinearGradientBrush(new RectangleF(-mw, -mh - 1, mw + 4, mh + 2), Color.White, Color.FromArgb(215, 228, 246), LinearGradientMode.Vertical))
                        g.FillPath(br, path);
                }
            }

            // blade
            using (var path = new GraphicsPath())
            {
                path.AddBezier(1, 0, -1, -7, -1, -14, 3, -21);
                path.AddLine(3, -21, 9, -21);
                path.AddLine(9, -21, 9, 0);
                path.CloseFigure();
                using (var br = new LinearGradientBrush(new RectangleF(-1, -22, 11, 23), Color.FromArgb(205, 210, 220), Color.FromArgb(120, 128, 140), LinearGradientMode.Horizontal))
                    g.FillPath(br, path);
                using (var pen = new Pen(Color.FromArgb(80, 85, 95), 0.8f)) g.DrawPath(pen, path);
            }
            using (var br = new SolidBrush(Color.FromArgb(60, 62, 70)))
            {
                g.FillRectangle(br, 8, -14, 9, 3);
                g.FillRectangle(br, 8, -8, 9, 3);
            }

            // body
            var yellow = Color.FromArgb(255, 196, 30);
            var yellowD = Color.FromArgb(214, 140, 10);
            using (var path = RoundRect(15, -25, 52, 17, 3))
            using (var br = new LinearGradientBrush(new RectangleF(15, -26, 52, 19), yellow, yellowD, LinearGradientMode.Vertical))
                g.FillPath(br, path);
            // hazard stripe
            using (var br = new SolidBrush(Color.FromArgb(40, 40, 45))) g.FillRectangle(br, 16, -12, 50, 2.5f);
            using (var br = new SolidBrush(yellow))
                for (float sx = 18; sx < 64; sx += 6) g.FillPolygon(br, new[] { new PointF(sx, -9.5f), new PointF(sx + 3, -12), new PointF(sx + 5, -12), new PointF(sx + 2, -9.5f) });

            // cab
            using (var path = RoundRect(38, -42, 24, 18, 3))
            using (var br = new LinearGradientBrush(new RectangleF(38, -43, 24, 20), yellow, yellowD, LinearGradientMode.Vertical))
                g.FillPath(br, path);
            using (var path = RoundRect(41, -39, 11, 9, 1.5f))
            using (var br = new LinearGradientBrush(new RectangleF(41, -40, 11, 11), Color.FromArgb(255, 240, 190), Color.FromArgb(255, 200, 110), LinearGradientMode.Vertical))
                g.FillPath(br, path);
            using (var br = new SolidBrush(Color.FromArgb(150, 205, 235)))
                g.FillRectangle(br, 54, -39, 5, 9);

            // headlight
            using (var br = new SolidBrush(Color.FromArgb(255, 250, 220))) g.FillEllipse(br, 14, -20, 4, 4);

            // beacon
            bool on = ((int)(t * 4)) % 2 == 0;
            if (on)
                using (var br = new SolidBrush(Color.FromArgb(150, 255, 190, 60))) g.FillEllipse(br, 44, -52, 10, 10);
            using (var br = new SolidBrush(on ? Color.FromArgb(255, 160, 20) : Color.FromArgb(170, 80, 10)))
                g.FillRectangle(br, 46.5f, -46, 5, 4);

            // wheels
            foreach (float wx in new float[] { 26, 56 })
            {
                using (var br = new SolidBrush(Color.FromArgb(28, 28, 32))) g.FillEllipse(br, wx - 7, -14, 14, 14);
                using (var br = new SolidBrush(Color.FromArgb(150, 150, 160))) g.FillEllipse(br, wx - 3, -10, 6, 6);
                using (var pen = new Pen(Color.FromArgb(70, 70, 78), 1f))
                {
                    float a = -plow.WheelRot;
                    for (int k = 0; k < 3; k++)
                    {
                        double ang = a + k * Math.PI * 2 / 3;
                        g.DrawLine(pen, wx, -7, wx + (float)Math.Cos(ang) * 6, -7 + (float)Math.Sin(ang) * 6);
                    }
                }
            }
            g.Restore(st);
        }

        static GraphicsPath RoundRect(float x, float y, float w, float h, float r)
        {
            var p = new GraphicsPath();
            float d = r * 2;
            p.AddArc(x, y, d, d, 180, 90);
            p.AddArc(x + w - d, y, d, d, 270, 90);
            p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            p.AddArc(x, y + h - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // ------------------------------------------------------------ sprites

        void BuildSprites()
        {
            int nr = 24; // radius 0.5 .. 12 px
            snowSpr = new Bitmap[nr, 4];
            for (int i = 0; i < nr; i++)
                for (int a = 0; a < 4; a++)
                {
                    float r = (i + 1) * 0.5f;
                    snowSpr[i, a] = Dot(r, Math.Max(0.8f, r * 0.7f), AlphaLv[a], 0.45f, Color.White, Color.FromArgb(225, 235, 255));
                }

            petalPath = new GraphicsPath();
            petalPath.AddBezier(-0.5f, 0f, -0.25f, -0.42f, 0.32f, -0.42f, 0.5f, -0.12f);
            petalPath.AddLine(0.5f, -0.12f, 0.36f, 0f);
            petalPath.AddLine(0.36f, 0f, 0.5f, 0.12f);
            petalPath.AddBezier(0.5f, 0.12f, 0.32f, 0.42f, -0.25f, 0.42f, -0.5f, 0f);
            petalPath.CloseFigure();

            leafPath = new GraphicsPath();
            leafPath.AddBezier(-0.5f, 0f, -0.25f, -0.36f, 0.2f, -0.34f, 0.5f, 0f);
            leafPath.AddBezier(0.5f, 0f, 0.2f, 0.34f, -0.25f, 0.36f, -0.5f, 0f);
            leafPath.CloseFigure();

            var pc = new[] { Color.FromArgb(255, 183, 197), Color.FromArgb(255, 207, 218), Color.FromArgb(248, 160, 186), Color.FromArgb(255, 226, 232) };
            petalBr = new SolidBrush[pc.Length * 2];
            for (int i = 0; i < pc.Length; i++)
            {
                petalBr[i * 2] = new SolidBrush(Color.FromArgb(235, pc[i]));
                petalBr[i * 2 + 1] = new SolidBrush(Color.FromArgb(235, Shade(pc[i], 0.86f)));
            }
            var lc = new[] { Color.FromArgb(214, 92, 26), Color.FromArgb(234, 146, 32), Color.FromArgb(186, 48, 32), Color.FromArgb(238, 184, 44), Color.FromArgb(150, 78, 32) };
            leafBr = new SolidBrush[lc.Length * 2];
            leafVein = new Pen[lc.Length * 2];
            for (int i = 0; i < lc.Length; i++)
            {
                leafBr[i * 2] = new SolidBrush(Color.FromArgb(240, lc[i]));
                leafBr[i * 2 + 1] = new SolidBrush(Color.FromArgb(240, Shade(lc[i], 0.78f)));
                leafVein[i * 2] = new Pen(Color.FromArgb(200, Shade(lc[i], 0.6f)), 0.05f);
                leafVein[i * 2 + 1] = new Pen(Color.FromArgb(200, Shade(lc[i], 0.5f)), 0.05f);
            }
        }

        static Color Shade(Color c, float f)
        {
            return Color.FromArgb((int)(c.R * f), (int)(c.G * f), (int)(c.B * f));
        }

        // soft round sprite: solid core of radius r plus a gaussian halo
        static Bitmap Dot(float r, float soft, float alpha, float haloK, Color core, Color halo)
        {
            int sz = (int)Math.Ceiling(r * 2 + soft * 2.5f + 2);
            if (sz < 3) sz = 3;
            float c = sz / 2f;
            var bmp = new Bitmap(sz, sz, PixelFormat.Format32bppPArgb);
            var px = new int[sz * sz];
            for (int y = 0; y < sz; y++)
                for (int x = 0; x < sz; x++)
                {
                    float dx = x + 0.5f - c, dy = y + 0.5f - c;
                    float d = (float)Math.Sqrt(dx * dx + dy * dy);
                    float a = Math.Max(0, Math.Min(1, r + 0.5f - d));
                    float hl = soft > 0 ? (float)Math.Exp(-Math.Pow(Math.Max(0, d - r * 0.5f) / soft, 2)) * haloK : 0;
                    float tot = Math.Min(1, a + hl * (1 - a)) * alpha;
                    float mix = (a + 0.0001f) / (a + hl * (1 - a) + 0.0001f);
                    int A = (int)(tot * 255 + 0.5f);
                    int R = (int)((core.R * mix + halo.R * (1 - mix)) * A / 255);
                    int G = (int)((core.G * mix + halo.G * (1 - mix)) * A / 255);
                    int B = (int)((core.B * mix + halo.B * (1 - mix)) * A / 255);
                    px[y * sz + x] = (A << 24) | (R << 16) | (G << 8) | B;
                }
            var bd = bmp.LockBits(new Rectangle(0, 0, sz, sz), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            for (int y = 0; y < sz; y++) Marshal.Copy(px, y * sz, bd.Scan0 + y * bd.Stride, sz);
            bmp.UnlockBits(bd);
            return bmp;
        }

#if PREVIEW
        public static void Preview(string outPrefix, int mode, float warm, bool plowShot)
        {
            var e = new Engine();
            e.BuildSprites();
            var m = new Mon();
            m.B = new Rectangle(0, 0, 1280, 800); m.S = 1; m.Primary = true;
            m.Bmp = new Bitmap(1280, 800, PixelFormat.Format32bppPArgb);
            m.G = Graphics.FromImage(m.Bmp);
            m.G.InterpolationMode = InterpolationMode.Bilinear; m.G.SmoothingMode = SmoothingMode.AntiAlias; m.G.PixelOffsetMode = PixelOffsetMode.Half;
            e.InitMonRes(m);
            e.mons.Add(m);
            var rects = new[] { new Rectangle(620, 180, 520, 380), new Rectangle(140, 300, 600, 380), new Rectangle(0, 752, 1280, 48) };
            for (int i = 0; i < rects.Length; i++)
            {
                e.occ.Add(rects[i]);
                var p = new Pile(new IntPtr(i + 1), rects[i], i == 2, 1, i * 13);
                p.Z = i; e.pileList.Add(p); e.piles[p.H] = p;
            }
            Settings.ModeVal = mode; Settings.Accumulate = true; Settings.AutoPlow = false; Settings.CursorSweep = false;
            float dt = 1 / 60f;
            int frames = (int)(warm * 60);
            for (int f = 0; f < frames; f++) { e.t += dt; e.Simulate(dt, f * dt); }
            if (mode == 1)
            {
                // a 3-ball snowman on the taskbar + a lone ball being rolled on the window
                float[] rs = { 30, 22, 16 };
                Ball below = null;
                for (int i = 0; i < 3; i++)
                {
                    var bb = new Ball { Id = i + 1, R = rs[i], X = 300, Y = 0, S = 1, Resting = i == 0 };
                    if (i == 0) bb.Y = 752 - bb.R - e.pileList[2].Hgt[100];
                    if (below != null) { bb.Below = below; below.Above = bb; }
                    below = bb; e.balls.Add(bb);
                }
                e.balls.Add(new Ball { Id = 9, R = 14, X = 400, Y = 300 - 14 - e.pileList[1].Hgt[86], S = 1, Resting = true, Rot = 1 });
                e.UpdateBalls(1 / 60f);
                e.StartSanta(); e.santaDir = 1; e.santaX = 760; e.santaY = 120; e.santaT = 0.3f;
            }
            Shot(e, m, rects, outPrefix + ".png");
            if (plowShot)
            {
                e.StartPlow();
                for (int f = 0; f < 60 * 4; f++) { e.t += dt; e.Simulate(dt, 1000 + f * dt); }
                Shot(e, m, rects, outPrefix + "_plow.png");
            }
        }

        static void Shot(Engine e, Mon m, Rectangle[] rects, string path)
        {
            m.G.Clear(Color.Transparent);
            e.DrawPiles(m, m.G);
            e.DrawBalls(m, m.G);
            if (e.plow.Active) e.DrawPlow(m, m.G);
            e.DrawParticles(m, m.G);
            if (e.santaOn) e.DrawSanta(m, m.G);
            using (var outB = new Bitmap(1280, 800))
            using (var g = Graphics.FromImage(outB))
            {
                using (var br = new LinearGradientBrush(new Rectangle(0, 0, 1280, 800), Color.FromArgb(20, 28, 70), Color.FromArgb(60, 50, 110), LinearGradientMode.Vertical)) g.FillRectangle(br, 0, 0, 1280, 800);
                var cols = new[] { Color.FromArgb(40, 44, 52), Color.FromArgb(245, 245, 248), Color.FromArgb(30, 30, 36) };
                for (int i = rects.Length - 1; i >= 0; i--)
                {
                    using (var br = new SolidBrush(cols[i])) g.FillRectangle(br, rects[i]);
                    if (i < 2) using (var br = new SolidBrush(i == 0 ? Color.FromArgb(55, 60, 70) : Color.FromArgb(225, 228, 235))) g.FillRectangle(br, rects[i].X, rects[i].Y, rects[i].Width, 32);
                }
                g.DrawImage(m.Bmp, 0, 0);
                outB.Save(path, ImageFormat.Png);
            }
        }
#endif
    }
}

