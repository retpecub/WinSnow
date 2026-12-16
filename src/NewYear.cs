using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace WinSnow
{
    partial class Engine
    {
        const int CardWidth = 212, CardHeight = 228;
        Bitmap newYearCard;
        long cardSecond = -1;
        float cardScale;

        static string CountdownText(DateTime now)
        {
            if (now.Month == 1 && now.Day == 1) return "С Новым годом!";
            var midnight = new DateTime(now.Year + 1, 1, 1, 0, 0, 0, DateTimeKind.Local);
            long seconds = (long)Math.Ceiling((midnight.ToUniversalTime() - now.ToUniversalTime()).TotalSeconds);
            var remaining = TimeSpan.FromSeconds(Math.Max(0, seconds));
            return string.Format("{0} д · {1:00}:{2:00}:{3:00}",
                remaining.Days, remaining.Hours, remaining.Minutes, remaining.Seconds);
        }

        void DrawNewYear(Mon m, Graphics g)
        {
            var now = DateTime.Now;
            long second = now.Ticks / TimeSpan.TicksPerSecond;
            float S = Math.Min(m.S, Math.Min(m.B.Width / 260f, m.B.Height / 300f));
            if (newYearCard == null || second != cardSecond || S != cardScale)
            {
                if (newYearCard != null && S != cardScale)
                {
                    newYearCard.Dispose();
                    newYearCard = null;
                }
                if (newYearCard == null)
                    newYearCard = new Bitmap((int)Math.Ceiling(CardWidth * S),
                        (int)Math.Ceiling(CardHeight * S), PixelFormat.Format32bppPArgb);
                DrawNewYearCard(newYearCard, S, CountdownText(now), second);
                cardScale = S;
                cardSecond = second;
            }

            // Keep the card above the taskbar and inside the monitor work area.
            int right = m.Work.Right, bottom = m.Work.Bottom;
            foreach (var pile in pileList)
                if (pile.Taskbar && pile.R.Bottom >= m.B.Bottom - 2 && pile.R.Top >= m.B.Top
                    && pile.R.Left < m.B.Right && pile.R.Right > m.B.Left)
                    bottom = Math.Min(bottom, pile.R.Top);
            int x = Math.Max(0, right - m.B.Left - newYearCard.Width - (int)(18 * S));
            int y = Math.Max(0, bottom - m.B.Top - newYearCard.Height - (int)(20 * S));
            var cardBounds = new RectangleF(m.B.Left + x, m.B.Top + y, newYearCard.Width, newYearCard.Height);
            var state = g.Save();
            try
            {
                foreach (var window in occ)
                {
                    if (!window.IntersectsWith(cardBounds)) continue;
                    if (window.Contains(cardBounds)) return;
                    g.ExcludeClip(new Rectangle((int)window.X - m.B.Left, (int)window.Y - m.B.Top,
                        (int)window.Width, (int)window.Height));
                }
                g.DrawImageUnscaled(newYearCard, x, y);
            }
            finally { g.Restore(state); }
        }

        static void DrawNewYearCard(Bitmap bitmap, float scale, string countdown, long second)
        {
            using (var g = Graphics.FromImage(bitmap))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.ScaleTransform(scale, scale);

                using (var trunk = new SolidBrush(Color.FromArgb(129, 83, 55)))
                    g.FillRectangle(trunk, 99, 145, 14, 21);
                for (int i = 0; i < 3; i++)
                {
                    float y = 81 - 23 * i;
                    float half = 58 - 12 * i;
                    using (var branch = new LinearGradientBrush(new RectangleF(106 - half, y, half * 2, 67),
                        Color.FromArgb(24, 132, 95), Color.FromArgb(8, 63, 53), LinearGradientMode.Vertical))
                    using (var path = new GraphicsPath())
                    {
                        path.StartFigure();
                        path.AddBezier(106, y, 101, y + 24, 70 + 7 * i, y + 49, 106 - half, y + 59);
                        path.AddBezier(106 - half, y + 59, 75, y + 68, 137, y + 68, 106 + half, y + 59);
                        path.AddBezier(106 + half, y + 59, 142 - 7 * i, y + 49, 111, y + 24, 106, y);
                        path.CloseFigure();
                        g.FillPath(branch, path);
                    }
                }

                using (var garland = new Pen(Color.FromArgb(180, 246, 202, 111), 1.4f))
                {
                    g.DrawBezier(garland, 94, 60, 101, 69, 112, 78, 123, 80);
                    g.DrawBezier(garland, 79, 91, 87, 100, 116, 113, 141, 112);
                    g.DrawBezier(garland, 66, 122, 91, 134, 122, 144, 151, 139);
                }
                PointF[] lights = { new PointF(96, 62), new PointF(108, 72), new PointF(121, 79),
                    new PointF(81, 93), new PointF(98, 103), new PointF(119, 111), new PointF(138, 112),
                    new PointF(69, 124), new PointF(90, 132), new PointF(111, 139), new PointF(135, 142), new PointF(150, 139) };
                Color[] colors = { Color.FromArgb(255, 213, 120), Color.FromArgb(255, 111, 119), Color.FromArgb(124, 219, 255) };
                for (int i = 0; i < lights.Length; i++)
                {
                    var p = lights[i];
                    using (var light = new SolidBrush(Color.FromArgb((second + i) % 4 == 0 ? 150 : 255, colors[i % colors.Length])))
                        g.FillEllipse(light, p.X - 2.8f, p.Y - 2.8f, 5.6f, 5.6f);
                }

                var star = new PointF[10];
                for (int i = 0; i < star.Length; i++)
                {
                    double angle = (i * 36 - 90) * Math.PI / 180;
                    float radius = i % 2 == 0 ? 14 : 6;
                    star[i] = new PointF(106 + (float)Math.Cos(angle) * radius, 29 + (float)Math.Sin(angle) * radius);
                }
                using (var gold = new SolidBrush(Color.FromArgb(255, 224, 146))) g.FillPolygon(gold, star);

                using (var panel = new GraphicsPath())
                using (var fill = new SolidBrush(Color.FromArgb(233, 17, 38, 42)))
                using (var ink = new SolidBrush(Color.FromArgb(248, 249, 246)))
                using (var border = new Pen(Color.FromArgb(156, 138, 203, 174), 1))
                using (var label = new Font("Segoe UI", 13, FontStyle.Regular, GraphicsUnit.Pixel))
                using (var digits = new Font("Segoe UI Semibold", 21, FontStyle.Regular, GraphicsUnit.Pixel))
                using (var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    const int x = 9, y = 164, width = 194, height = 55, corner = 24;
                    panel.AddArc(x, y, corner, corner, 180, 90);
                    panel.AddArc(x + width - corner, y, corner, corner, 270, 90);
                    panel.AddArc(x + width - corner, y + height - corner, corner, corner, 0, 90);
                    panel.AddArc(x, y + height - corner, corner, corner, 90, 90);
                    panel.CloseFigure();
                    g.FillPath(fill, panel);
                    g.DrawPath(border, panel);
                    if (countdown == "С Новым годом!")
                        g.DrawString(countdown, digits, ink, new RectangleF(x, y, width, height), center);
                    else
                    {
                        g.DrawString("До Нового года", label, ink, new RectangleF(x, y + 3, width, 19), center);
                        g.DrawString(countdown, digits, ink, new RectangleF(x, y + 20, width, 30), center);
                    }
                }
            }
        }
    }
}

