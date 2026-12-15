using System;
using System.Collections.Generic;
using System.Drawing;

namespace WinSnow
{
    partial class Engine
    {
        readonly List<PointF> santaRoute = new List<PointF>();
        int santaWaypoint, santaDropWaypoint;
        PointF santaRoutePosition;
        Mon santaGiftTarget;

        static float CenterX(Mon m) { return m.B.Left + m.B.Width * 0.5f; }
        static float CenterY(Mon m) { return m.B.Top + m.B.Height * 0.5f; }

        void BeginSantaRoute(Mon giftTarget, bool low, bool reverse, float height)
        {
            var screens = new List<Mon>(mons);
            float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
            foreach (var m in screens)
            {
                float x = CenterX(m), y = CenterY(m);
                minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
            }
            bool horizontal = maxX - minX >= maxY - minY;
            screens.Sort((a, b) => horizontal ? CenterX(a).CompareTo(CenterX(b)) : CenterY(a).CompareTo(CenterY(b)));
            if (giftTarget != null)
            {
                float target = horizontal ? CenterX(giftTarget) : CenterY(giftTarget);
                float midpoint = horizontal ? (minX + maxX) * 0.5f : (minY + maxY) * 0.5f;
                reverse = target > midpoint;
            }
            if (reverse) screens.Reverse();

            var first = screens[0];
            var last = screens[screens.Count - 1];
            santaGiftTarget = giftTarget;
            santaS = first.S * 1.05f;
            float margin = 300 * santaS;
            santaDir = !horizontal || !reverse ? 1 : -1;
            santaRoute.Clear();
            santaDropWaypoint = -1;
            var start = SantaLane(first, horizontal, low, height);
            if (horizontal) start.X = reverse ? first.B.Right + margin : first.B.Left - margin;
            else start.Y = reverse ? first.B.Bottom + margin : first.B.Top - margin;
            santaRoute.Add(start);

            for (int i = 0; i < screens.Count; i++)
            {
                var m = screens[i];
                var lane = SantaLane(m, horizontal, low, height);
                if (i > 0) AddSantaSeam(screens[i - 1], m, horizontal, reverse, santaRoute[santaRoute.Count - 1], lane);
                if (m == giftTarget) santaDropWaypoint = santaRoute.Count;
                santaRoute.Add(lane);
            }

            var end = santaRoute[santaRoute.Count - 1];
            if (horizontal) end.X = reverse ? last.B.Left - margin : last.B.Right + margin;
            else end.Y = reverse ? last.B.Top - margin : last.B.Bottom + margin;
            santaRoute.Add(end);
            santaWaypoint = 1;
            santaRoutePosition = start;
            santaX = santaPrevX = start.X;
            santaY = santaPrevY = start.Y;
            santaSpeed = (giftTarget == null ? 300 : 375) * santaS;
            santaT = santaTilt = 0;
            santaFalling = false;
            santaAngry = false;
            santaOn = true;
            santaReturning = santaDropPending = giftTarget != null;
        }

        static PointF SantaLane(Mon m, bool horizontal, bool low, float height)
        {
            if (!horizontal) return new PointF(CenterX(m), CenterY(m));
            int bottom = m.Work.Height > 0 ? m.Work.Bottom : m.B.Bottom;
            float y = low ? bottom - 34 * m.S : m.B.Top + height * m.B.Height;
            return new PointF(CenterX(m), y);
        }

        void AddSantaSeam(Mon from, Mon to, bool horizontal, bool reverse, PointF a, PointF b)
        {
            // Steer through the overlap at a staggered shared edge rather than drawing over a gap.
            if (horizontal)
            {
                float left = reverse ? to.B.Right : from.B.Right;
                float right = reverse ? from.B.Left : to.B.Left;
                float top = Math.Max(from.B.Top, to.B.Top);
                float bottom = Math.Min(from.B.Bottom, to.B.Bottom);
                if (bottom <= top || Math.Abs(left - right) > 2) return;
                float y = ClampSantaLane((a.Y + b.Y) * 0.5f, top, bottom);
                santaRoute.Add(new PointF((left + right) * 0.5f, y));
            }
            else
            {
                float top = reverse ? to.B.Bottom : from.B.Bottom;
                float bottom = reverse ? from.B.Top : to.B.Top;
                float left = Math.Max(from.B.Left, to.B.Left);
                float right = Math.Min(from.B.Right, to.B.Right);
                if (right <= left || Math.Abs(top - bottom) > 2) return;
                float x = ClampSantaLane((a.X + b.X) * 0.5f, left, right);
                santaRoute.Add(new PointF(x, (top + bottom) * 0.5f));
            }
        }

        static float ClampSantaLane(float preferred, float start, float end)
        {
            float padding = Math.Min(75, (end - start) * 0.5f);
            return Math.Max(start + padding, Math.Min(end - padding, preferred));
        }

        void AdvanceSantaRoute(float dt)
        {
            float remaining = santaSpeed * dt;
            while (santaWaypoint < santaRoute.Count)
            {
                var goal = santaRoute[santaWaypoint];
                float dx = goal.X - santaRoutePosition.X, dy = goal.Y - santaRoutePosition.Y;
                float distance = (float)Math.Sqrt(dx * dx + dy * dy);
                if (distance > remaining)
                {
                    float fraction = remaining / distance;
                    santaRoutePosition.X += dx * fraction;
                    santaRoutePosition.Y += dy * fraction;
                    break;
                }
                santaRoutePosition = goal;
                remaining -= distance;
                santaWaypoint++;
            }
            santaX = santaRoutePosition.X;
            santaY = santaRoutePosition.Y + (float)Math.Sin(santaT * 1.6f) * 10 * santaS;
            if (santaWaypoint >= santaRoute.Count) santaOn = false;
        }

        bool SantaOnMonitor(Mon m)
        {
            if (!santaOn || m.Fullscreen) return false;
            float scale = santaS * (santaAngry ? 1.34f : 1);
            float left = santaX + (santaDir > 0 ? -68 : -210) * scale;
            float right = santaX + (santaDir > 0 ? 210 : 68) * scale;
            float top = santaY - 112 * scale, bottom = santaY + 12 * scale;
            if (santaFalling)
            {
                float reach = 218 * santaS;
                left = santaX - reach; right = santaX + reach;
                top = santaY - reach; bottom = santaY + reach;
            }
            return left < m.B.Right && right > m.B.Left && top < m.B.Bottom && bottom > m.B.Top;
        }
    }
}

