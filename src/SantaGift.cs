using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace WinSnow
{
    partial class Engine
    {
        double santaReturnAt = -1;
        Rectangle santaReturnScreen;
        bool santaReturning, santaDropPending, santaGiftOn;
        Mon santaGiftMon;
        bool santaGiftOpened;
        int santaGiftId;
        int giftDownId, previousGiftClickId;
        uint giftDownTime, previousGiftClickTime;
        N.POINT giftDownPoint, previousGiftClickPoint;
        bool giftClickMoved;

        static bool WithinClickSlop(N.POINT a, N.POINT b)
        {
            return Math.Abs(a.X - b.X) <= Math.Max(2, N.GetSystemMetrics(36) / 2)
                && Math.Abs(a.Y - b.Y) <= Math.Max(2, N.GetSystemMetrics(37) / 2);
        }

        bool BeginGiftClick(N.MSLLHOOKSTRUCT info)
        {
            var s = snap;
            if (s == null || s.GiftId == 0 || !s.Gift.Contains(info.pt.X, info.pt.Y))
            {
                previousGiftClickId = 0;
                return false;
            }
            giftDownId = s.GiftId;
            giftDownPoint = info.pt;
            giftDownTime = info.time;
            giftClickMoved = false;
            return true;
        }

        void EndGiftClick(N.MSLLHOOKSTRUCT info)
        {
            int id = giftDownId;
            giftDownId = 0;
            var s = snap;
            if (giftClickMoved || !WithinClickSlop(giftDownPoint, info.pt) ||
                s == null || s.GiftId != id || !s.Gift.Contains(info.pt.X, info.pt.Y))
            {
                previousGiftClickId = 0;
                return;
            }

            uint window = N.GetDoubleClickTime();
            if (previousGiftClickId == id && unchecked(giftDownTime - previousGiftClickTime) <= window
                && WithinClickSlop(giftDownPoint, previousGiftClickPoint))
            {
                lock (evq) evq.Enqueue(new Ev { Type = 4, Id = id });
                previousGiftClickId = 0;
                return;
            }

            previousGiftClickId = id;
            previousGiftClickTime = giftDownTime;
            previousGiftClickPoint = giftDownPoint;
        }

        void OpenSantaGift(int id)
        {
            if (!santaGiftOn || santaGiftOpened || santaGiftId != id || santaGiftMon.Fullscreen) return;
            santaGiftOpened = true;
            santaGiftAge = 0;
            Puff(santaGiftX, santaGiftY - 42 * santaGiftMon.S, santaGiftMon.S, 12);
            BuildSnap();
        }
        float santaGiftX, santaGiftY, santaGiftVy, santaGiftFloor, santaGiftAge;

        void StartSantaReturn(double now)
        {
            Mon target = null;
            foreach (var m in mons)
                if (m.B == santaReturnScreen) { target = m; break; }
            if (target == null)
                foreach (var m in mons)
                    if (!m.Fullscreen && (target == null || m.Primary)) target = m;
            if (target == null || target.Fullscreen) return;

            santaReturnAt = -1;
            nextSanta = now + Rnd(150, 360);
            BeginSantaRoute(target, false, false, 0.47f);
            santaDropPending = santaStreak == 1;
            if (santaStreak >= 3)
            {
                santaAngry = true;
                santaShotCount = 0;
                santaShotDelay = 0;
                santaMuzzleFlash = 0;
                santaSpeed *= 0.74f;
            }
        }

        void DropSantaGift(Mon target, float x)
        {
            santaGiftMon = target;
            santaGiftOn = true;
            santaGiftOpened = false;
            if (++santaGiftId == 0) santaGiftId = 1;
            santaGiftX = Math.Max(target.B.Left + 42 * target.S, Math.Min(target.B.Right - 42 * target.S, x));
            santaGiftY = santaY + 32 * santaS;
            santaGiftVy = 90 * santaS;
            santaGiftAge = 0;
            var m = santaGiftMon;
            santaGiftFloor = m.Work.Bottom - 16 * m.S;
            foreach (var p in pileList)
                if (p.Taskbar && santaGiftX >= p.R.Left && santaGiftX < p.R.Right && p.R.Top > m.B.Top)
                    santaGiftFloor = Math.Min(santaGiftFloor, p.R.Top - 16 * m.S);
        }

        void UpdateSantaGift(float dt)
        {
            if (!santaGiftOn) return;
            if (!mons.Contains(santaGiftMon)) { santaGiftOn = false; return; }
            if (santaGiftMon.Fullscreen) return;
            if (santaGiftOpened)
            {
                santaGiftAge += dt;
                if (santaGiftAge >= 12) santaGiftOn = false;
                return;
            }

            float S = santaGiftMon.S;
            if (santaGiftY < santaGiftFloor || santaGiftVy < 0)
            {
                santaGiftVy += 1050 * S * dt;
                santaGiftY += santaGiftVy * dt;
                if (santaGiftY < santaGiftFloor) return;
                santaGiftY = santaGiftFloor;
                santaGiftVy = santaGiftVy > 100 * S ? -santaGiftVy * 0.26f : 0;
                if (santaGiftVy != 0) Puff(santaGiftX, santaGiftY, S, 8);
            }
        }

        void DrawSantaGift(Mon m, Graphics g)
        {
            var state = g.Save();
            g.TranslateTransform(santaGiftX - m.B.Left, santaGiftY - m.B.Top);
            g.ScaleTransform(m.S, m.S);

            float opacity = santaGiftOpened ? Math.Min(1, Math.Max(0, (12 - santaGiftAge) / 2)) : 1;
            if (santaGiftY >= santaGiftFloor - 3 * m.S)
                using (var shadow = new SolidBrush(Color.FromArgb((int)(86 * opacity), 30, 20, 19)))
                    g.FillEllipse(shadow, -42, -4, 84, 11);

            float progress = santaGiftOpened ? Math.Min(1, santaGiftAge / 0.62f) : 0;
            if (santaGiftOpened && progress > 0)
            {
                var reveal = g.Save();
                g.TranslateTransform(0, -38 * progress - 31 * (float)Math.Sin(Math.PI * progress));
                float pop = 0.20f + 0.68f * progress;
                g.ScaleTransform(pop, pop);
                DrawGiftSurprise(g, opacity);
                g.Restore(reveal);
            }
            DrawGiftBox(g, opacity, progress);
            g.Restore(state);
        }

        static void DrawGiftBox(Graphics g, float opacity, float progress)
        {
            int a = (int)(255 * opacity);
            using (var paper = new LinearGradientBrush(new RectangleF(-36, -44, 72, 44),
                Color.FromArgb(a, 209, 42, 63), Color.FromArgb(a, 150, 21, 43), LinearGradientMode.ForwardDiagonal))
            using (var inner = new SolidBrush(Color.FromArgb(a, 102, 25, 45)))
            using (var ribbon = new SolidBrush(Color.FromArgb(a, 255, 202, 87)))
            using (var shine = new SolidBrush(Color.FromArgb(a, 255, 229, 153)))
            {
                g.FillRectangle(paper, -36, -40, 72, 40);
                if (progress > 0)
                    g.FillPolygon(inner, new[] { new PointF(-36, -40), new PointF(-29, -47),
                        new PointF(29, -47), new PointF(36, -40) });
                g.FillRectangle(ribbon, -8, -40, 16, 40);
                g.FillRectangle(shine, -4, -40, 3, 40);

                var lid = g.Save();
                g.TranslateTransform(44 * progress, -31 * (float)Math.Sin(Math.PI * progress) + 35 * progress);
                g.RotateTransform(28 * progress);
                using (var lidPaint = new SolidBrush(Color.FromArgb(a, 230, 58, 76)))
                using (var bow = new GraphicsPath())
                {
                    g.FillRectangle(lidPaint, -40, -48, 80, 14);
                    g.FillRectangle(ribbon, -9, -48, 18, 14);
                    bow.AddBezier(0, -50, -26, -76, -37, -58, -19, -51);
                    bow.AddBezier(-19, -51, -10, -48, -5, -49, 0, -50);
                    bow.CloseFigure();
                    bow.StartFigure();
                    bow.AddBezier(0, -50, 26, -76, 37, -58, 19, -51);
                    bow.AddBezier(19, -51, 10, -48, 5, -49, 0, -50);
                    bow.CloseFigure();
                    g.FillPath(ribbon, bow);
                    g.FillEllipse(shine, -7, -56, 14, 11);
                }
                g.Restore(lid);
            }
        }

        static void DrawGiftSurprise(Graphics g, float opacity)
        {
            using (var silhouette = new GraphicsPath())
            {
                silhouette.StartFigure();
                silhouette.AddBezier(-33, 0, -51, 0, -52, -21, -32, -25);
                silhouette.AddBezier(-32, -25, -44, -33, -29, -48, -18, -47);
                silhouette.AddBezier(-18, -47, -25, -58, -16, -69, -5, -70);
                silhouette.AddBezier(-5, -70, 4, -73, 12, -76, 8, -85);
                silhouette.AddBezier(8, -85, 24, -77, 29, -58, 16, -47);
                silhouette.AddBezier(16, -47, 33, -48, 41, -32, 31, -25);
                silhouette.AddBezier(31, -25, 52, -23, 52, 0, 34, 0);
                silhouette.CloseFigure();
                using (var fill = new LinearGradientBrush(new RectangleF(-50, -86, 100, 87),
                    Color.FromArgb((int)(255 * opacity), 176, 113, 62),
                    Color.FromArgb((int)(255 * opacity), 101, 57, 34), LinearGradientMode.Vertical))
                    g.FillPath(fill, silhouette);
                using (var outline = new Pen(Color.FromArgb((int)(245 * opacity), 73, 44, 32), 1.8f))
                    g.DrawPath(outline, silhouette);
            }

            using (var white = new SolidBrush(Color.FromArgb((int)(255 * opacity), 255, 249, 235)))
            using (var dark = new SolidBrush(Color.FromArgb((int)(255 * opacity), 53, 27, 21)))
            using (var smile = new GraphicsPath())
            {
                g.FillEllipse(white, -23, -41, 18, 19);
                g.FillEllipse(white, 5, -41, 18, 19);
                g.FillEllipse(dark, -15, -36, 7, 9);
                g.FillEllipse(dark, 8, -36, 7, 9);
                smile.AddBezier(-12, -18, -7, -16, 7, -16, 12, -18);
                smile.AddBezier(12, -18, 9, -4, -9, -4, -12, -18);
                smile.CloseFigure();
                g.FillPath(dark, smile);
                g.FillEllipse(white, -9, -17, 18, 4);
            }
        }
    }
}

