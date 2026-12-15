using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace WinSnow
{
    partial class Engine
    {
        const int SnowmanStyleCount = 6;

        static void DrawSnowmanHead(Graphics g, float x, float y, float r, int style)
        {
            if (style == 0)
            {
                DrawScarf(g, x, y, r);
                DrawFace(g, x, y, r);
                DrawHat(g, x, y, r);
                return;
            }

            DrawFace(g, x, y, r);
            var state = g.Save();
            g.TranslateTransform(x, y);
            g.ScaleTransform(r, r);

            using (var dark = new SolidBrush(Color.FromArgb(31, 33, 45)))
            using (var pale = new SolidBrush(Color.FromArgb(251, 252, 255)))
            using (var accent = new SolidBrush(Color.FromArgb(245, 180, 51)))
            using (var pink = new SolidBrush(Color.FromArgb(255, 136, 176)))
            using (var pen = new Pen(Color.FromArgb(38, 42, 66), 0.08f))
            {
                switch (style)
                {
                    case 1: // Pirate
                        g.FillPolygon(dark, new[] { new PointF(-1.07f, -0.75f), new PointF(-0.75f, -1.36f),
                            new PointF(-0.37f, -1.18f), new PointF(0, -1.52f), new PointF(0.38f, -1.18f),
                            new PointF(0.75f, -1.36f), new PointF(1.05f, -0.75f), new PointF(0, -0.6f) });
                        g.FillEllipse(pale, -0.17f, -1.20f, 0.34f, 0.26f);
                        g.FillRectangle(pale, -0.11f, -1.05f, 0.22f, 0.16f);
                        g.FillEllipse(dark, -0.11f, -1.13f, 0.08f, 0.08f);
                        g.FillEllipse(dark, 0.03f, -1.13f, 0.08f, 0.08f);
                        g.DrawLine(pen, 0.03f, -0.46f, 0.79f, 0.02f);
                        g.FillEllipse(dark, 0.02f, -0.39f, 0.43f, 0.34f);
                        g.FillEllipse(accent, -0.94f, 0.08f, 0.20f, 0.22f);
                        break;
                    case 2: // Professor
                        g.DrawEllipse(pen, -0.65f, -0.47f, 0.52f, 0.47f);
                        g.DrawEllipse(pen, -0.04f, -0.47f, 0.52f, 0.47f);
                        g.DrawLine(pen, -0.14f, -0.28f, -0.04f, -0.28f);
                        DrawSnowmanBow(g, Color.FromArgb(98, 68, 172));
                        g.FillRectangle(pale, -0.12f, 0.32f, 0.17f, 0.18f);
                        break;
                    case 3: // DJ
                        using (var band = new Pen(Color.FromArgb(56, 44, 104), 0.16f))
                            g.DrawArc(band, -0.91f, -1.04f, 1.82f, 1.64f, 178, 184);
                        using (var cyan = new SolidBrush(Color.FromArgb(45, 202, 217)))
                        {
                            g.FillEllipse(cyan, -1.10f, -0.26f, 0.33f, 0.60f);
                            g.FillEllipse(cyan, 0.77f, -0.26f, 0.33f, 0.60f);
                            g.FillEllipse(cyan, 1.21f, -0.53f, 0.22f, 0.14f);
                            g.FillPolygon(cyan, new[] { new PointF(1.36f, -0.47f), new PointF(1.36f, -0.88f),
                                new PointF(1.68f, -0.94f), new PointF(1.68f, -0.81f), new PointF(1.45f, -0.77f),
                                new PointF(1.45f, -0.47f) });
                        }
                        g.FillRectangle(dark, -0.69f, -0.39f, 1.22f, 0.28f);
                        using (var gleam = new Pen(Color.FromArgb(151, 233, 255), 0.035f))
                            g.DrawLine(gleam, -0.53f, -0.19f, -0.37f, -0.34f);
                        break;
                    case 4: // Rabbit
                        g.FillEllipse(pale, -0.56f, -1.80f, 0.38f, 1.03f);
                        g.FillEllipse(pale, 0.20f, -1.70f, 0.38f, 0.92f);
                        g.FillEllipse(pink, -0.46f, -1.68f, 0.17f, 0.73f);
                        g.FillEllipse(pink, 0.30f, -1.58f, 0.17f, 0.65f);
                        g.FillEllipse(pink, -0.66f, 0.03f, 0.24f, 0.17f);
                        g.FillEllipse(pink, 0.22f, 0.11f, 0.24f, 0.17f);
                        g.FillRectangle(pale, -0.19f, 0.36f, 0.14f, 0.17f);
                        g.FillRectangle(pale, -0.02f, 0.36f, 0.14f, 0.17f);
                        break;
                    case 5: // Alien
                        using (var green = new SolidBrush(Color.FromArgb(149, 226, 85)))
                        using (var stalks = new Pen(Color.FromArgb(101, 173, 68), 0.11f))
                        {
                            g.DrawLine(stalks, -0.40f, -0.83f, -0.65f, -1.42f);
                            g.DrawLine(stalks, 0.38f, -0.84f, 0.64f, -1.53f);
                            g.FillEllipse(green, -0.80f, -1.56f, 0.29f, 0.29f);
                            g.FillEllipse(green, 0.48f, -1.68f, 0.31f, 0.31f);
                            g.FillEllipse(green, -0.26f, -0.78f, 0.49f, 0.38f);
                        }
                        g.FillEllipse(pale, -0.19f, -0.72f, 0.33f, 0.26f);
                        g.FillEllipse(dark, -0.05f, -0.68f, 0.11f, 0.18f);
                        break;
                }
            }
            g.Restore(state);
        }

        static void DrawSnowmanBow(Graphics g, Color color)
        {
            using (var bow = new SolidBrush(color))
            {
                g.FillPolygon(bow, new[] { new PointF(-0.48f, 0.68f), new PointF(0, 0.86f),
                    new PointF(0.48f, 0.68f), new PointF(0.48f, 1.04f), new PointF(0, 0.89f), new PointF(-0.48f, 1.04f) });
                g.FillEllipse(bow, -0.12f, 0.74f, 0.24f, 0.24f);
            }
        }
    }
}

