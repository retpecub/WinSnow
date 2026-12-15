using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace WinSnow
{
    partial class Engine
    {
        static readonly string[] SantaLines =
        {
            "Мля, я маслину поймал",
            "ууу сукабляя,\nэто было последний раз",
            "Ну готовься,\nда прибудет со мной сила"
        };

        bool santaSpeechOn;
        Rectangle santaSpeechScreen;
        PointF santaSpeechPoint;
        double santaSpeechEnd, santaSpeechRemaining;
        int santaSpeechLine;

        double ShowSantaSpeech(Mon m, float x, float y, double now, int hit)
        {
            double duration = hit == 3 ? 3.8 : 3.2;
            santaSpeechLine = hit - 1;
            santaSpeechScreen = m.B;
            santaSpeechPoint = new PointF(x, y);
            santaSpeechEnd = now + duration;
            santaSpeechRemaining = duration;
            santaSpeechOn = true;
            return duration;
        }

        void UpdateSantaSpeech(double now)
        {
            if (!santaSpeechOn) return;
            santaSpeechRemaining = santaSpeechEnd - now;
            if (santaSpeechRemaining <= 0) santaSpeechOn = false;
        }

        bool SantaSpeechOn(Mon m)
        {
            return santaSpeechOn && m.B == santaSpeechScreen && !m.Fullscreen;
        }

        void DrawSantaSpeech(Mon m, Graphics g)
        {
            float S = Math.Min(m.S, Math.Min(m.B.Width / 430f, m.B.Height / 180f));
            float width = 392 * S, height = 126 * S;
            float anchorX = santaSpeechPoint.X - m.B.Left, anchorY = santaSpeechPoint.Y - m.B.Top;
            float x = Math.Max(10 * S, Math.Min(m.B.Width - width - 10 * S, anchorX - width * 0.53f));
            float y = anchorY - height - 31 * S;
            bool below = y < 9 * S;
            if (below) y = Math.Min(m.B.Height - height - 16 * S, anchorY + 27 * S);
            float tailX = Math.Max(44, Math.Min(344, (anchorX - x) / S));
            int opacity = (int)(255 * Math.Min(1, santaSpeechRemaining / 0.33));
            var state = g.Save();
            g.TranslateTransform(x, y);
            g.ScaleTransform(S, S);

            var points = new PointF[]
            {
                new PointF(10, 48), new PointF(53, 38), new PointF(26, 17), new PointF(85, 24),
                new PointF(102, 5), new PointF(133, 18), new PointF(160, 4), new PointF(192, 16),
                new PointF(223, 4), new PointF(245, 19), new PointF(290, 5), new PointF(298, 26),
                new PointF(356, 16), new PointF(342, 40), new PointF(384, 44), new PointF(360, 62),
                new PointF(389, 77), new PointF(341, 82), new PointF(366, 106), new PointF(312, 103),
                new PointF(291, 124), new PointF(251, 111), new PointF(219, 122), new PointF(179, 110),
                new PointF(144, 121), new PointF(119, 108), new PointF(76, 120), new PointF(91, 98),
                new PointF(33, 108), new PointF(51, 84), new PointF(4, 76), new PointF(33, 61)
            };
            using (var ink = new SolidBrush(Color.FromArgb(opacity, 43, 26, 26)))
            using (var shadow = new SolidBrush(Color.FromArgb(opacity / 2, 34, 20, 15)))
            using (var outline = new Pen(Color.FromArgb(opacity, 50, 29, 27), 3f) { LineJoin = LineJoin.Round })
            using (var paper = new LinearGradientBrush(new RectangleF(0, 0, 392, 126),
                Color.FromArgb(opacity, 255, 246, 173), Color.FromArgb(opacity, 255, 205, 59), LinearGradientMode.Vertical))
            using (var font = new Font("Segoe UI", 22, FontStyle.Bold | FontStyle.Italic, GraphicsUnit.Pixel))
            using (var centered = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                float join = below ? 27 : 100;
                float tip = below ? -21 : 148;
                var tail = new[] { new PointF(tailX - 15, join), new PointF(tailX + 16, join), new PointF(tailX + 5, tip) };
                g.TranslateTransform(3, 5);
                g.FillPolygon(shadow, points);
                g.TranslateTransform(-3, -5);
                g.FillPolygon(paper, tail);
                g.DrawPolygon(outline, tail);
                g.FillPolygon(paper, points);
                g.DrawPolygon(outline, points);
                // Cover the short join so the pointer reads as part of the bubble.
                g.FillRectangle(paper, tailX - 14, join - 2, 29, 4);
                g.DrawString(SantaLines[santaSpeechLine], font, ink,
                    new RectangleF(29, 22, 334, 81), centered);
            }
            g.Restore(state);
        }
    }
}

