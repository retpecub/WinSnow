using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace WinSnow
{
    partial class Engine
    {
        const float ElfWalkIn = 1.65f, ElfAct = 1.45f, ElfWalkOut = 2.0f;
        Mon elfMonitor, elfCallMonitor;
        Ball elfTarget;
        float elfAge, elfAnchor, elfFloor, elfSide, elfRoom, elfSnowRadius;

        Mon ElfTargetMonitor(Ball b)
        {
            if (b == null || !b.Resting || b.Grabbed || b.Below != null || b.Above == null) return null;
            var m = MonAt(b.X, b.Y);
            return m == null || m.Fullscreen ? null : m;
        }

        void UpdateElf(float dt)
        {
            if (elfMonitor != null)
            {
                if (!mons.Contains(elfMonitor) || elfMonitor.Fullscreen)
                {
                    elfMonitor = null;
                    elfTarget = null;
                    return;
                }
                elfAge += dt;
                if (elfTarget != null)
                {
                    if (ElfTargetMonitor(elfTarget) != elfMonitor || Math.Abs(elfTarget.X - elfAnchor) > 22 * elfMonitor.S)
                    {
                        elfTarget = null;
                        elfAge = Math.Max(elfAge, ElfWalkIn + ElfAct);
                    }
                    else if (elfAge >= ElfWalkIn && elfAge < ElfWalkIn + ElfAct)
                    {
                        for (var b = elfTarget; b != null; b = b.Above)
                            b.Yellow = Math.Min(1, b.Yellow + dt * 0.9f);
                    }
                }
                if (elfAge < ElfWalkIn + ElfAct + ElfWalkOut) return;
                elfMonitor = null;
                elfTarget = null;
            }

            var preferred = elfCallMonitor;
            if (preferred == null) return;
            elfCallMonitor = null;

            Ball found = null;
            Mon targetMonitor = null;
            foreach (var b in balls)
            {
                var m = ElfTargetMonitor(b);
                if (m == null) continue;
                if (found != null && m != preferred) continue;
                found = b;
                targetMonitor = m;
                if (m == preferred) break;
            }

            if (found == null)
            {
                if (mons.Contains(preferred) && !preferred.Fullscreen) targetMonitor = preferred;
                else
                    foreach (var m in mons)
                        if (!m.Fullscreen && (targetMonitor == null || m.Primary)) targetMonitor = m;
            }
            if (targetMonitor != null) BeginElf(targetMonitor, found);
        }

        void BeginElf(Mon m, Ball b)
        {
            elfMonitor = m;
            elfTarget = b;
            elfAge = 0;
            elfAnchor = b == null ? m.B.Left + m.B.Width * 0.52f : b.X;
            elfFloor = b == null ? (m.Work.Height > 0 ? m.Work.Bottom : m.B.Bottom) - 6 * m.S : b.Y + b.R;
            elfSnowRadius = b == null ? 0 : b.R;
            elfSide = (elfAnchor - m.B.Left > m.B.Right - elfAnchor) ? -1 : 1;
            float available = elfSide < 0 ? elfAnchor - m.B.Left : m.B.Right - elfAnchor;
            elfRoom = Math.Max(0, Math.Min(162 * m.S, available - elfSnowRadius - 64 * m.S));
        }

        void DrawElf(Mon m, Graphics g)
        {
            bool acting = elfAge >= ElfWalkIn && elfAge < ElfWalkIn + ElfAct;
            bool leaving = elfAge >= ElfWalkIn + ElfAct;
            float walk = leaving ? (elfAge - ElfWalkIn - ElfAct) / ElfWalkOut : 1 - elfAge / ElfWalkIn;
            walk = acting ? 0 : Math.Max(0, Math.Min(1, walk));
            float alpha = Math.Min(1, Math.Min(elfAge / 0.28f, (ElfWalkIn + ElfAct + ElfWalkOut - elfAge) / 0.38f));
            float x = elfAnchor + elfSide * (elfSnowRadius + 49 * m.S + elfRoom * walk);
            if (elfRoom < 15 * m.S) x = Math.Max(m.B.Left + 26 * m.S, Math.Min(m.B.Right - 26 * m.S, x));
            var state = g.Save();
            g.TranslateTransform(x - m.B.Left, elfFloor - m.B.Top);
            g.ScaleTransform((leaving ? elfSide : -elfSide) * m.S, m.S);

            if (acting && elfTarget != null)
            {
                float t = (elfAge - ElfWalkIn) / ElfAct;
                float reach = Math.Max(12, Math.Abs(elfAnchor - x) / m.S - elfSnowRadius / m.S + 7);
                using (var stream = new Pen(Color.FromArgb((int)(210 * Math.Sin(Math.PI * t)), 255, 216, 75), 2.1f))
                using (var drops = new SolidBrush(Color.FromArgb(221, 255, 226, 104)))
                {
                    g.DrawBezier(stream, 12, -32, reach * 0.43f, -39, reach * 0.73f, -27, reach, -13);
                    for (int i = 0; i < 4; i++)
                    {
                        float f = (t * 5 + i * 0.25f) % 1;
                        g.FillEllipse(drops, reach * f, -35 + 22 * f * f, 2.5f, 3.2f);
                    }
                }
            }
            DrawElfCharacter(g, alpha, acting ? 0 : (float)Math.Sin(elfAge * 19), acting && elfTarget == null);
            g.Restore(state);
        }

        static void DrawElfCharacter(Graphics g, float opacity, float stride, bool wave)
        {
            int a = (int)(255 * Math.Max(0, opacity));
            using (var coat = new SolidBrush(Color.FromArgb(a, 40, 82, 65)))
            using (var trim = new SolidBrush(Color.FromArgb(a, 72, 112, 82)))
            using (var skin = new SolidBrush(Color.FromArgb(a, 234, 188, 155)))
            using (var shade = new SolidBrush(Color.FromArgb(a, 193, 139, 119)))
            using (var dark = new SolidBrush(Color.FromArgb(a, 50, 39, 43)))
            using (var pale = new SolidBrush(Color.FromArgb(a, 251, 242, 226)))
            using (var cap = new SolidBrush(Color.FromArgb(a, 141, 54, 72)))
            using (var gold = new SolidBrush(Color.FromArgb(a, 225, 175, 75)))
            using (var line = new Pen(Color.FromArgb(a, 86, 59, 56), 1.15f))
            using (var leg = new Pen(Color.FromArgb(a, 78, 61, 68), 5f))
            {
                g.DrawLine(leg, -6, -19, -7 + stride * 7, -5);
                g.DrawLine(leg, 6, -19, 7 - stride * 7, -5);
                g.FillEllipse(coat, -13 + stride * 7, -7, 18, 7);
                g.FillEllipse(coat, 1 - stride * 7, -7, 18, 7);
                g.FillEllipse(trim, -14, -53, 29, 21);
                g.FillPolygon(coat, new[] { new PointF(-11,-49), new PointF(10,-49),
                    new PointF(16,-19), new PointF(-15,-19) });
                g.FillRectangle(dark, -13, -31, 26, 6);
                g.FillRectangle(gold, -3, -32, 8, 8);
                g.FillRectangle(dark, -1, -30, 4, 4);
                g.FillEllipse(skin, wave ? 15 : -15, wave ? -48 : -28, 7, 9);
                g.FillEllipse(skin, 8, -31, 7, 8);
                g.FillEllipse(skin, -20,-92, 40,49);
                g.FillPolygon(skin, new[] { new PointF(-15,-69), new PointF(-32,-76), new PointF(-22,-59) });
                g.FillPolygon(shade, new[] { new PointF(-15,-69), new PointF(-27,-73), new PointF(-21,-63) });
                g.FillPolygon(skin, new[] { new PointF(10,-71), new PointF(30,-79), new PointF(18,-63) });
                g.FillEllipse(skin, 8,-75, 16,13);
                g.FillEllipse(pale, -12,-79, 14,12);
                g.FillEllipse(pale, 3,-84, 15,13);
                g.FillEllipse(dark, -3,-74, 3, 3);
                g.FillEllipse(dark, 13,-79, 3, 3);
                g.DrawArc(line, -12,-75, 14,8, 12, 150);
                g.DrawArc(line, -2,-63, 13,9, 8, 140);
                g.FillPolygon(dark, new[] { new PointF(-16,-87), new PointF(-8,-94), new PointF(11,-92),
                    new PointF(-2,-82), new PointF(-5,-87), new PointF(-11,-79) });
                using (var hat = new GraphicsPath())
                {
                    hat.AddBezier(-19,-87, -32,-98, -36,-115, -29,-117);
                    hat.AddBezier(-29,-117, -22,-115, -20,-105, -13,-106);
                    hat.AddBezier(-13,-106, 1,-111, 18,-105, 19,-94);
                    hat.AddLine(19,-94, -19,-87);
                    hat.CloseFigure();
                    g.FillPath(cap, hat);
                }
                var cuff = g.Save();
                g.RotateTransform(-8);
                g.FillEllipse(pale, -11,-99, 38,9);
                g.Restore(cuff);
                g.FillEllipse(pale, -38,-122, 11,11);
            }
        }
    }
}
