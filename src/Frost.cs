using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace WinSnow
{
    partial class Engine
    {
        const int FrostSteps = 300, FrontSoftness = 28;
        readonly MediaPlayback frostMedia = new MediaPlayback();
        float frostAmount, frostOpacity;
        bool frostTracking, frostFullscreen;
        double lastFrostActivity;
        uint frostLastInput;

        void UpdateFrost(double now, float dt)
        {
            uint input;
            bool inputAvailable = GetFrostInput(out input);
            var mode = Settings.Mode;
            bool enabled = Settings.IdleFrost && (mode == Mode.Snow || mode == Mode.HeavySnow);
            TrackFrost(now, dt, enabled, input, !inputAvailable || (enabled && (frostMedia.IsPlaying(now) || frostFullscreen)));
        }

        [StructLayout(LayoutKind.Sequential)]
        struct LastInputInfo
        {
            public uint Size, Tick;
        }

        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInputInfo info);

        static bool GetFrostInput(out uint tick)
        {
            var info = new LastInputInfo { Size = 8 };
            bool available = GetLastInputInfo(ref info);
            tick = info.Tick;
            return available;
        }

        void TrackFrost(double now, float dt, bool enabled, uint input, bool busy)
        {
            if (!enabled)
            {
                frostTracking = false;
                frostAmount = frostOpacity = 0;
                return;
            }

            if (!frostTracking || input != frostLastInput || busy)
                lastFrostActivity = now;
            frostTracking = true;
            frostLastInput = input;
            float target = (float)Math.Min(1, Math.Max(0,
                (now - lastFrostActivity - Settings.FrostDelaySeconds) / Settings.FrostSpreadSeconds));
            if (target > 0)
            {
                frostAmount = target;
                frostOpacity = 1;
            }
            else
            {
                frostOpacity = Math.Max(0, frostOpacity - dt * 2.8f);
                if (frostOpacity == 0) frostAmount = 0;
            }
        }

        internal sealed class FrostSheet
        {
            public int Width, Height;
            public int[] Texture, Rim, Pixels, OutputColumns, OutputRow;
            public byte[] Arrival;
            public int Step = -1;
        }

        void RenderFrostLayer(Mon m)
        {
            int step = (int)(frostAmount * FrostSteps);
            byte alpha = (byte)Math.Min(255, (int)Math.Ceiling(frostOpacity * 8) * 32);
            if (step == 0 || alpha == 0 || m.Fullscreen)
            {
                HideOverlay(m.FrostLayer);
                return;
            }

            var layer = m.FrostLayer;
            if (layer != null && layer.Shown && m.FrostLayerStep == step && m.FrostLayerAlpha == alpha) return;
            if (layer == null)
            {
                layer = new Mon { B = m.B, S = m.S };
                CreateOverlay(layer, "WinSnow Frost");
                m.FrostLayer = layer;
            }
            if (m.FrostLayerStep != step)
            {
                if (m.FrostSheet == null) m.FrostSheet = BuildFrostSheet(m.B.Width, m.B.Height, m.S);
                RevealFrost(m.FrostSheet, step);
                CopyFrostPixels(m.FrostSheet, layer);
            }
            bool alreadyShown = layer.Shown;
            if (PresentOverlay(layer, alpha))
            {
                m.FrostLayerStep = step;
                m.FrostLayerAlpha = alpha;
                // Keep moving snow and reactions above the cached ice layer.
                if (!alreadyShown && m.Shown) RaiseOverlay(m);
            }
        }

        static void CopyFrostPixels(FrostSheet sheet, Mon layer)
        {
            int width = layer.B.Width, height = layer.B.Height;
            int lastRow = -1;
            for (int y = 0; y < height; y++)
            {
                int row = y * sheet.Height / height;
                if (row != lastRow)
                {
                    int offset = row * sheet.Width;
                    for (int x = 0; x < width; x++)
                        sheet.OutputRow[x] = sheet.Pixels[offset + sheet.OutputColumns[x]];
                    lastRow = row;
                }
                Marshal.Copy(sheet.OutputRow, 0, IntPtr.Add(layer.Bits, y * width * 4), width);
            }
        }

        static FrostSheet BuildFrostSheet(int screenWidth, int screenHeight, float scale)
        {
            double ratio = Math.Min(0.5, 1024.0 / Math.Max(screenWidth, screenHeight));
            int width = Math.Max(1, (int)Math.Ceiling(screenWidth * ratio));
            int height = Math.Max(1, (int)Math.Ceiling(screenHeight * ratio));
            var bounds = new Rectangle(0, 0, width, height);
            var sheet = new FrostSheet
            {
                Width = width, Height = height,
                Texture = new int[width * height],
                Rim = new int[width * height],
                Pixels = new int[width * height],
                Arrival = new byte[width * height],
                OutputColumns = new int[screenWidth],
                OutputRow = new int[screenWidth]
            };
            for (int x = 0; x < screenWidth; x++) sheet.OutputColumns[x] = x * width / screenWidth;
            using (var rim = BuildFrost(width, height, scale * (float)ratio))
                ReadPixels(rim, bounds, sheet.Rim);
            using (var texture = new Bitmap(width, height, PixelFormat.Format32bppPArgb))
            {
                var random = new Random(unchecked(screenWidth * 601 + screenHeight));
                using (var g = Graphics.FromImage(texture))
                using (var ice = new Pen(Color.FromArgb(103, 226, 244, 255), 0.8f))
                using (var core = new Pen(Color.FromArgb(112, 145, 198, 233), 1.1f))
                using (var spots = new SolidBrush(Color.FromArgb(145, 235, 250, 255)))
                {
                    g.Clear(Color.FromArgb(142, 149, 194, 228));
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    int clusters = Math.Max(20, width * height / 2900);
                    for (int i = 0; i < clusters; i++)
                    {
                        float x = random.Next(width), y = random.Next(height);
                        float radius = 23 + random.Next(52);
                        using (var path = new GraphicsPath())
                        {
                            path.AddEllipse(x - radius, y - radius, radius * 2, radius * 2);
                            using (var mist = new PathGradientBrush(path))
                            {
                                mist.CenterColor = Color.FromArgb(69, 221, 246, 255);
                                mist.SurroundColors = new[] { Color.FromArgb(0, 221, 246, 255) };
                                g.FillPath(mist, path);
                            }
                        }
                        double turn = random.NextDouble() * 6.28;
                        for (int arm = 0; arm < 6; arm++)
                        {
                            double angle = turn + arm * Math.PI / 3;
                            float dx = (float)Math.Cos(angle), dy = (float)Math.Sin(angle);
                            float reach = radius * (0.25f + (float)random.NextDouble() * 0.52f);
                            g.DrawLine(core, x, y, x + dx * reach, y + dy * reach);
                            for (int k = 1; k < 5; k++)
                            {
                                float t = k * 0.18f;
                                float px = x + dx * reach * t, py = y + dy * reach * t;
                                float feather = reach * (1 - t) * 0.33f;
                                g.DrawLine(ice, px, py, px + (dx - dy) * feather, py + (dy + dx) * feather);
                                g.DrawLine(ice, px, py, px + (dx + dy) * feather, py + (dy - dx) * feather);
                            }
                        }
                        g.FillEllipse(spots, x - 1, y - 1, 2, 2);
                    }
                }

                ReadPixels(texture, bounds, sheet.Texture);
            }
            float half = Math.Max(1, Math.Min(width, height) * 0.5f);
            var ripplesX = new float[width];
            var ripplesY = new float[height];
            for (int x = 0; x < width; x++)
                ripplesX[x] = (float)(Math.Sin(x * 0.029) * 0.67 + Math.Sin(x * 0.083) * 0.33);
            for (int y = 0; y < height; y++)
                ripplesY[y] = (float)(Math.Cos(y * 0.044) * 0.70 + Math.Sin(y * 0.111) * 0.30);
            for (int y = 0, index = 0; y < height; y++)
                for (int x = 0; x < width; x++, index++)
                {
                    int edge = Math.Min(Math.Min(x, width - x - 1), Math.Min(y, height - y - 1));
                    float distance = edge / half;
                    float ripple = (ripplesX[x] + ripplesY[y]) * 0.09f *
                        Math.Min(1, distance * 10) * Math.Min(1, (1 - distance) * 8);
                    sheet.Arrival[index] = (byte)(Math.Max(0, Math.Min(1, distance + ripple)) * (255 - FrontSoftness));
                }
            return sheet;
        }

        static void ReadPixels(Bitmap bitmap, Rectangle bounds, int[] pixels)
        {
            var data = bitmap.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try { Marshal.Copy(data.Scan0, pixels, 0, pixels.Length); }
            finally { bitmap.UnlockBits(data); }
        }

        static int ScalePixel(int pixel, int coverage)
        {
            int a = (int)((uint)pixel >> 24) * coverage / 256;
            int r = (pixel >> 16 & 255) * coverage / 256;
            int g = (pixel >> 8 & 255) * coverage / 256;
            int b = (pixel & 255) * coverage / 256;
            return a << 24 | r << 16 | g << 8 | b;
        }

        static void RevealFrost(FrostSheet sheet, int step)
        {
            if (sheet.Step == step) return;
            int front = step * 255 / FrostSteps;
            int rimCoverage = Math.Min(256, step * 9 * 256 / FrostSteps);
            for (int i = 0; i < sheet.Pixels.Length; i++)
            {
                int coverage = front - sheet.Arrival[i];
                int pixel = 0;
                if (coverage >= FrontSoftness) pixel = sheet.Texture[i];
                else if (coverage > 0) pixel = ScalePixel(sheet.Texture[i], coverage * 256 / FrontSoftness);
                int rim = sheet.Rim[i];
                if (rim != 0)
                {
                    if (rimCoverage < 256) rim = ScalePixel(rim, rimCoverage);
                    // Both layers use premultiplied alpha, so channel sums cannot overflow.
                    int visibleUnderRim = 256 - (int)((uint)rim >> 24);
                    pixel = rim + ScalePixel(pixel, visibleUnderRim);
                }
                sheet.Pixels[i] = pixel;
            }
            sheet.Step = step;
        }

        static Bitmap BuildFrost(int width, int height, float scale)
        {
            var frost = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(frost))
            using (var branch = new Pen(Color.FromArgb(123, 227, 247, 255), 0.85f * scale))
            using (var stem = new Pen(Color.FromArgb(155, 201, 232, 252), 1.15f * scale))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var random = new Random(unchecked(width * 397 + height));
                float depth = Math.Min(155 * scale, Math.Min(width, height) * 0.2f);
                for (int side = 0; side < 4; side++)
                {
                    bool horizontal = side % 2 == 0;
                    float length = horizontal ? width : height;
                    var state = g.Save();
                    if (side == 1) g.TranslateTransform(width, 0);
                    if (side == 2) g.TranslateTransform(width, height);
                    if (side == 3) g.TranslateTransform(0, height);
                    g.RotateTransform(side * 90);

                    g.SmoothingMode = SmoothingMode.None;
                    using (var haze = new SolidBrush(Color.Transparent))
                    {
                        for (int row = 0; row < depth; row++)
                        {
                            float warmth = 1 - row / depth;
                            int alpha = (int)(153 * warmth * warmth * warmth);
                            haze.Color = Color.FromArgb(alpha, 166 + (int)(39 * warmth),
                                205 + (int)(30 * warmth), 240 + (int)(12 * warmth));
                            g.FillRectangle(haze, 0, row, length, 1);
                        }
                    }
                    g.SmoothingMode = SmoothingMode.AntiAlias;

                    int count = Math.Max(12, (int)(length / (11 * scale)));
                    for (int i = 0; i < count; i++)
                    {
                        float x = length * (i + (float)random.NextDouble()) / count;
                        float corner = Math.Max(0, 1 - Math.Min(x, length - x) / (180 * scale));
                        float reach = depth * (0.12f + (float)random.NextDouble() * (0.46f + corner * 0.36f));
                        var root = new PointF(x, -2 * scale);
                        var tip = new PointF(x + (float)(random.NextDouble() - 0.5) * reach * 0.95f, reach);
                        g.DrawLine(stem, root, tip);
                        for (int j = 1; j <= 4; j++)
                        {
                            float t = j / 5f;
                            float px = root.X + (tip.X - root.X) * t;
                            float py = root.Y + (tip.Y - root.Y) * t;
                            float size = reach * (1.1f - t) * (0.2f + (float)random.NextDouble() * 0.12f);
                            for (int direction = -1; direction <= 1; direction += 2)
                            {
                                float ex = px + size * direction;
                                float ey = py + size * 0.65f;
                                g.DrawLine(branch, px, py, ex, ey);
                                g.DrawLine(branch, (px + ex) * 0.5f, (py + ey) * 0.5f, ex, ey + size * 0.5f);
                            }
                        }
                    }
                    g.Restore(state);
                }
            }
            return frost;
        }
    }
}
