using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace WinSnow
{
    partial class Engine
    {
        sealed class GlassHit
        {
            public Rectangle Screen;
            public float X, Y, Scale, Age;
            public PointF[][] Rays;
            public PointF[][] Rings;
        }

        readonly List<GlassHit> glassHits = new List<GlassHit>();
        bool santaAngry;
        int santaStreak, santaShotCount;
        float santaShotDelay, santaMuzzleFlash;

        void UpdateSantaAttack(float dt)
        {
            santaMuzzleFlash = Math.Max(0, santaMuzzleFlash - dt);
            var target = santaGiftTarget;
            if (santaShotCount >= 7 || target == null || !mons.Contains(target) ||
                target.Fullscreen || !SantaOnMonitor(target)) return;
            santaShotDelay -= dt;
            if (santaShotDelay > 0) return;
            santaShotDelay = 0.24f;
            santaMuzzleFlash = 0.085f;
            santaShotCount++;
            var b = target.B;
            float x = b.Left + b.Width * Rnd(0.13f, 0.87f);
            float y = b.Top + b.Height * Rnd(0.19f, 0.78f);
            glassHits.Add(MakeGlassHit(target, x, y));
        }

        GlassHit MakeGlassHit(Mon m, float x, float y)
        {
            float S = m.S * Rnd(0.82f, 1.22f);
            int spokes = rnd.Next(8, 12);
            var hit = new GlassHit
            {
                Screen = m.B, X = x, Y = y, Scale = S,
                Rays = new PointF[spokes][], Rings = new[] { new PointF[spokes + 1], new PointF[spokes + 1] }
            };
            float twist = Rnd(0, 6.28f);
            for (int i = 0; i < spokes; i++)
            {
                float angle = twist + (i + Rnd(-0.2f, 0.2f)) * 6.28f / spokes;
                float length = Rnd(34, 109) * S;
                float dx = (float)Math.Cos(angle), dy = (float)Math.Sin(angle);
                var inner = new PointF(dx * length * 0.30f, dy * length * 0.30f);
                var middle = new PointF(dx * length * 0.61f - dy * Rnd(2, 8) * S, dy * length * 0.61f + dx * Rnd(2, 8) * S);
                var end = new PointF(dx * length, dy * length);
                hit.Rays[i] = new[] { new PointF(dx * 5 * S, dy * 5 * S), inner, middle, end };
                hit.Rings[0][i] = inner;
                hit.Rings[1][i] = middle;
            }
            foreach (var ring in hit.Rings) ring[spokes] = ring[0];
            return hit;
        }

        void UpdateGlass(float dt)
        {
            for (int i = glassHits.Count - 1; i >= 0; i--)
            {
                glassHits[i].Age += dt;
                if (glassHits[i].Age >= 8) glassHits.RemoveAt(i);
            }
        }

        bool GlassOnMonitor(Mon m)
        {
            foreach (var hit in glassHits) if (hit.Screen == m.B) return true;
            return false;
        }

        void DrawGlass(Mon m, Graphics g)
        {
            foreach (var hit in glassHits)
            {
                if (hit.Screen != m.B) continue;
                float S = hit.Scale;
                float opacity = Math.Max(0, Math.Min(1, (8 - hit.Age) / 2));
                var state = g.Save();
                g.TranslateTransform(hit.X - m.B.Left, hit.Y - m.B.Top);
                using (var shade = new Pen(Color.FromArgb((int)(176 * opacity), 12, 22, 38), 2.4f * S))
                using (var light = new Pen(Color.FromArgb((int)(219 * opacity), 221, 241, 252), 0.9f * S))
                using (var edge = new SolidBrush(Color.FromArgb((int)(218 * opacity), 183, 206, 225)))
                using (var dark = new SolidBrush(Color.FromArgb((int)(238 * opacity), 12, 18, 30)))
                using (var flash = new SolidBrush(Color.FromArgb((int)(150 * Math.Max(0, 1 - hit.Age / 0.11f)), 255, 242, 188)))
                {
                    foreach (var ring in hit.Rings)
                    {
                        g.DrawLines(shade, ring);
                        g.DrawLines(light, ring);
                    }
                    foreach (var ray in hit.Rays)
                    {
                        g.DrawLines(shade, ray);
                        g.DrawLines(light, ray);
                    }
                    g.FillEllipse(edge, -9 * S, -7 * S, 18 * S, 14 * S);
                    g.FillEllipse(dark, -6.5f * S, -5 * S, 13 * S, 10 * S);
                    if (hit.Age < 0.11f) g.FillEllipse(flash, -24 * S, -24 * S, 48 * S, 48 * S);
                }
                g.Restore(state);
            }
        }

        void DrawRobotSanta(Graphics g)
        {
            using (var steel = new SolidBrush(Color.FromArgb(120, 144, 164)))
            using (var steelDark = new SolidBrush(Color.FromArgb(45, 59, 78)))
            using (var red = new SolidBrush(Color.FromArgb(204, 39, 61)))
            using (var pale = new SolidBrush(Color.FromArgb(239, 247, 251)))
            using (var amber = new SolidBrush(Color.FromArgb(255, 129, 31)))
            {
                g.FillEllipse(red, -38, -88, 42, 48);
                g.FillPolygon(red, new[] { new PointF(-31,-83), new PointF(-28,-101), new PointF(-3,-111), new PointF(-4,-86) });
                g.FillEllipse(pale, -6,-114, 7,7);
                g.FillRectangle(pale, -31,-91, 28,6);
                g.FillPolygon(steel, new[] { new PointF(-29,-85), new PointF(-6,-85), new PointF(1,-76),
                    new PointF(-3,-60), new PointF(-24,-60), new PointF(-32,-73) });
                g.FillEllipse(steelDark, -35,-80, 8,12);
                g.FillRectangle(steelDark, -26,-72, 22,4);
                g.FillPolygon(amber, new[] { new PointF(-26,-80), new PointF(-17,-76), new PointF(-25,-75) });
                g.FillPolygon(amber, new[] { new PointF(-14,-76), new PointF(-6,-80), new PointF(-6,-75) });
                g.FillRectangle(steelDark, -22,-68, 15,5);
                for (int i = 0; i < 4; i++) g.FillRectangle(pale, -21 + i * 4,-68, 2,3);

                // A cartoon snow cannon mounted on the sleigh.
                g.FillPolygon(steelDark, new[] { new PointF(-9,-54), new PointF(13,-58), new PointF(28,-44),
                    new PointF(50,-41), new PointF(50,-27), new PointF(22,-29), new PointF(10,-36), new PointF(-9,-38) });
                g.FillRectangle(steel, 24,-43, 26,4);
                g.FillEllipse(steelDark, 47,-42, 9,17);
                g.FillEllipse(amber, 51,-38, 4,9);
                if (santaMuzzleFlash > 0)
                    g.FillPolygon(amber, new[] { new PointF(54,-38), new PointF(66,-48),
                        new PointF(64,-39), new PointF(79,-36), new PointF(65,-32),
                        new PointF(70,-24), new PointF(54,-30) });
            }
        }
    }
}
