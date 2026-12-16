using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace WinSnow
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            if (args.Length != 0 && args[0] == "--apply-update")
            {
                Updater.Apply(args);
                return;
            }
            bool created;
            using (var mutex = new Mutex(true, "WinSnow_SingleInstance_b5a3", out created))
            {
                if (!created) return;
                N.MakeDpiAware();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += (s, e) => Settings.Log("ui: " + e.Exception);
                Settings.Load();
                var engine = new Engine();
                engine.Start();
                if (args.Length == 2 && args[0] == "--update-ready")
                {
                    EventHandler ready = null;
                    ready = (sender, e) =>
                    {
                        Application.Idle -= ready;
                        Updater.SignalReady(args[1]);
                    };
                    Application.Idle += ready;
                }
                Application.Run(new TrayApp(args.Length != 0 && args[0] == "--skip-update-once"));
                engine.Stop();
            }
        }
    }

    class TrayApp : ApplicationContext
    {
        readonly NotifyIcon ni;
        readonly ContextMenuStrip menu;
        readonly Dictionary<Mode, ToolStripMenuItem> modeItems = new Dictionary<Mode, ToolStripMenuItem>();
        ToolStripMenuItem accum, autoPlow, sweep, frost, balls, santa, newYearTree, hideFs, autostart, fps30, fps60;
        readonly ToolStripMenuItem snowSpeed, snowAmount;
        readonly ToolStripMenuItem frostDelay, frostSpread;
        readonly Icon icon;
        readonly System.Windows.Forms.Timer updateTimer;
        readonly ToolStripMenuItem automaticUpdates, checkUpdates;
        Task<Updater.Update> updateTask;
        DateTime nextUpdate;
        bool showUpdateResult;

        public TrayApp(bool skipEarlyUpdate)
        {
            menu = new ContextMenuStrip();
            menu.ShowImageMargin = true;

            var title = new ToolStripMenuItem("WinSnow") { Enabled = false };
            title.Font = new Font(menu.Font, FontStyle.Bold);
            menu.Items.Add(title);
            menu.Items.Add(new ToolStripSeparator());

            AddMode(Mode.Snow, "Снег");
            AddMode(Mode.HeavySnow, "Сильный снег");
            AddMode(Mode.Rain, "Дождь");
            AddMode(Mode.Sakura, "Сакура");
            AddMode(Mode.Leaves, "Листопад");
            AddMode(Mode.Fireflies, "Светлячки");
            AddMode(Mode.Starfall, "Звездопад");
            AddMode(Mode.Off, "Выключить");
            snowSpeed = SnowPercentMenu(value => Settings.SnowSpeed = value);
            snowAmount = SnowPercentMenu(value => Settings.SnowAmount = value);
            menu.Items.Add(snowSpeed);
            menu.Items.Add(snowAmount);
            menu.Items.Add(new ToolStripSeparator());

            menu.Items.Add(new ToolStripMenuItem("Отправить снегоуборщик", Glyph(8), (s, e) => Settings.PlowRequested = true));
            menu.Items.Add(new ToolStripMenuItem("Позвать Санту", Glyph(9), (s, e) => Settings.SantaRequested = true));
            menu.Items.Add(new ToolStripMenuItem("Стряхнуть снег", null, (s, e) => Settings.ShakeRequested = true));
            menu.Items.Add(new ToolStripMenuItem("Убрать снежки и снеговиков", null, (s, e) => Settings.ClearBallsRequested = true));
            menu.Items.Add(new ToolStripSeparator());

            var opts = new ToolStripMenuItem("Настройки");
            accum = Toggle(opts, "Снег копится на окнах и панели задач", () => Settings.Accumulate, v => Settings.Accumulate = v);
            autoPlow = Toggle(opts, "Снегоуборщик приезжает сам", () => Settings.AutoPlow, v => Settings.AutoPlow = v);
            sweep = Toggle(opts, "Сметать снег курсором", () => Settings.CursorSweep, v => Settings.CursorSweep = v);
            var frostMenu = new ToolStripMenuItem("Замерзание экрана");
            frost = Toggle(frostMenu, "Включено", () => Settings.IdleFrost, v => Settings.IdleFrost = v);
            frostDelay = FrostTimeMenu(value => Settings.FrostDelaySeconds = value);
            frostSpread = FrostTimeMenu(value => Settings.FrostSpreadSeconds = value);
            frostMenu.DropDownItems.Add(frostDelay);
            frostMenu.DropDownItems.Add(frostSpread);
            opts.DropDownItems.Add(frostMenu);
            balls = Toggle(opts, "Лепить снежки (зажать ЛКМ на сугробе)", () => Settings.Snowballs, v => Settings.Snowballs = v);
            santa = Toggle(opts, "Санта иногда пролетает", () => Settings.Santa, v => Settings.Santa = v);
            newYearTree = Toggle(opts, "Ёлка с отсчётом до Нового года", () => Settings.NewYearTree, v => Settings.NewYearTree = v);
            hideFs = Toggle(opts, "Скрывать в играх и полноэкранных окнах", () => Settings.HideFullscreen, v => Settings.HideFullscreen = v);
            opts.DropDownItems.Add(new ToolStripSeparator());
            fps30 = new ToolStripMenuItem("30 FPS — экономнее", null, (s, e) => SetFps(30));
            fps60 = new ToolStripMenuItem("60 FPS — плавнее", null, (s, e) => SetFps(60));
            opts.DropDownItems.Add(fps30);
            opts.DropDownItems.Add(fps60);
            opts.DropDownItems.Add(new ToolStripSeparator());
            autostart = new ToolStripMenuItem("Запускать вместе с Windows", null, (s, e) =>
            {
                Settings.Autostart = !Settings.Autostart;
                Refresh();
            });
            opts.DropDownItems.Add(autostart);
            automaticUpdates = Toggle(opts, "Устанавливать обновления автоматически",
                () => Settings.AutoUpdate, v => Settings.AutoUpdate = v);
            menu.Items.Add(opts);

            menu.Items.Add(new ToolStripSeparator());
            checkUpdates = new ToolStripMenuItem("Проверить обновления", null, (s, e) => CheckUpdates(true));
            menu.Items.Add(checkUpdates);
            menu.Items.Add(new ToolStripMenuItem("Выход", null, (s, e) => Quit()));
            menu.Opening += (s, e) => Refresh();

            icon = MakeIcon(SystemInformation.SmallIconSize.Width);
            ni = new NotifyIcon();
            ni.Icon = icon;
            ni.Text = "WinSnow — снег на рабочем столе";
            ni.ContextMenuStrip = menu;
            ni.MouseClick += (s, e) =>
            {
                if (e.Button == MouseButtons.Left) ToggleOnOff();
            };
            ni.Visible = true;
            Refresh();
            nextUpdate = skipEarlyUpdate ? DateTime.UtcNow.AddHours(6) : DateTime.UtcNow.AddSeconds(15);
            updateTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            updateTimer.Tick += UpdateTick;
            updateTimer.Start();
            Task.Factory.StartNew(() => Updater.CleanOldStages(Application.ExecutablePath));

            if (!Settings.FirstRunDone)
            {
                Settings.FirstRunDone = true;
                Settings.Save();
                ni.ShowBalloonTip(5000, "WinSnow запущен ❄",
                    "Левый клик по значку — вкл/выкл, правый — меню. Зажми ЛКМ на сугробе, чтобы слепить снежок; перетащи его на другой сверху — получится снеговик.", ToolTipIcon.None);
            }
        }

        ToolStripMenuItem SnowPercentMenu(Action<int> set)
        {
            var item = new ToolStripMenuItem();
            for (int value = Settings.MinSnowPercent; value <= Settings.MaxSnowPercent; value += Settings.SnowPercentStep)
            {
                var choice = new ToolStripMenuItem(value + "%") { Tag = value };
                choice.Click += (sender, e) =>
                {
                    set((int)choice.Tag);
                    Settings.Save();
                    Refresh();
                };
                item.DropDownItems.Add(choice);
            }
            return item;
        }

        static void RefreshSnowPercent(ToolStripMenuItem item, string label, int value)
        {
            item.Text = label + " — " + value + "%";
            foreach (ToolStripMenuItem choice in item.DropDownItems)
                choice.Checked = (int)choice.Tag == value;
        }

        ToolStripMenuItem FrostTimeMenu(Action<int> set)
        {
            var item = new ToolStripMenuItem();
            foreach (int seconds in Settings.FrostTimes)
            {
                var choice = new ToolStripMenuItem(FrostTimeText(seconds)) { Tag = seconds };
                choice.Click += (sender, e) =>
                {
                    set((int)choice.Tag);
                    Settings.Save();
                    Refresh();
                };
                item.DropDownItems.Add(choice);
            }
            return item;
        }

        static string FrostTimeText(int seconds)
        {
            return seconds < 60 ? seconds + " сек" : (seconds / 60) + " мин";
        }

        static void RefreshFrostTime(ToolStripMenuItem item, string label, int seconds)
        {
            item.Text = label + " — " + FrostTimeText(seconds);
            foreach (ToolStripMenuItem choice in item.DropDownItems)
                choice.Checked = (int)choice.Tag == seconds;
        }

        void CheckUpdates(bool interactive)
        {
            showUpdateResult |= interactive;
            if (updateTask != null) return;
            string target = Application.ExecutablePath;
            checkUpdates.Enabled = false;
            checkUpdates.Text = "Проверка обновлений…";
            updateTask = Task.Factory.StartNew(() => Updater.Check(target));
        }

        void UpdateTick(object sender, EventArgs e)
        {
            if (updateTask == null)
            {
                if (Settings.AutoUpdate && DateTime.UtcNow >= nextUpdate) CheckUpdates(false);
                return;
            }
            if (!updateTask.IsCompleted) return;
            var finished = updateTask;
            updateTask = null;
            bool interactive = showUpdateResult;
            showUpdateResult = false;
            checkUpdates.Enabled = true;
            checkUpdates.Text = "Проверить обновления";
            nextUpdate = DateTime.UtcNow.AddHours(6);
            Updater.Update update = null;
            try
            {
                update = finished.GetAwaiter().GetResult();
                if (update != null && (Settings.AutoUpdate || interactive))
                {
                    Updater.Start(update, Application.ExecutablePath);
                    Quit();
                    return;
                }
                if (update != null) Updater.Clean(update.Folder);
                else if (interactive) ni.ShowBalloonTip(4000, "WinSnow", "Установлена последняя версия.", ToolTipIcon.Info);
            }
            catch (Exception error)
            {
                if (update != null) Updater.Clean(update.Folder);
                Settings.Log("Update check: " + error.Message);
                if (interactive) ni.ShowBalloonTip(5000, "WinSnow", "Не удалось обновить приложение.", ToolTipIcon.Warning);
            }
        }

        void AddMode(Mode m, string text)
        {
            var it = new ToolStripMenuItem(text, Glyph((int)m), (s, e) => SetMode(m));
            modeItems[m] = it;
            menu.Items.Add(it);
        }

        ToolStripMenuItem Toggle(ToolStripMenuItem parent, string text, Func<bool> get, Action<bool> set)
        {
            var it = new ToolStripMenuItem(text);
            it.Click += (s, e) => { set(!get()); Settings.Save(); Refresh(); };
            it.Tag = get;
            parent.DropDownItems.Add(it);
            return it;
        }

        void SetMode(Mode m)
        {
            Settings.ModeVal = (int)m;
            if (m != Mode.Off) Settings.LastOnMode = (int)m;
            Settings.Save();
            Refresh();
        }

        void ToggleOnOff()
        {
            SetMode(Settings.Mode == Mode.Off ? (Mode)Settings.LastOnMode : Mode.Off);
        }

        void SetFps(int f)
        {
            Settings.Fps = f;
            Settings.Save();
            Refresh();
        }

        void Refresh()
        {
            foreach (var kv in modeItems) kv.Value.Checked = kv.Key == Settings.Mode;
            foreach (var it in new[] { accum, autoPlow, sweep, frost, balls, santa, newYearTree, hideFs })
                it.Checked = ((Func<bool>)it.Tag)();
            RefreshSnowPercent(snowSpeed, "Скорость снега", Settings.SnowSpeed);
            RefreshSnowPercent(snowAmount, "Количество снега", Settings.SnowAmount);
            RefreshFrostTime(frostDelay, "Начать после простоя", Settings.FrostDelaySeconds);
            RefreshFrostTime(frostSpread, "Время до полного замерзания", Settings.FrostSpreadSeconds);
            fps30.Checked = Settings.Fps < 50;
            fps60.Checked = Settings.Fps >= 50;
            autostart.Checked = Settings.Autostart;
            automaticUpdates.Checked = Settings.AutoUpdate;
        }

        void Quit()
        {
            updateTimer.Stop();
            updateTimer.Dispose();
            ni.Visible = false;
            ni.Dispose();
            ExitThread();
        }

        // --- icons ---------------------------------------------------------

        internal static void DrawFlake(Graphics g, float cx, float cy, float R, Pen pen)
        {
            for (int k = 0; k < 6; k++)
            {
                double a = k * Math.PI / 3 - Math.PI / 2;
                float ex = cx + (float)Math.Cos(a) * R, ey = cy + (float)Math.Sin(a) * R;
                g.DrawLine(pen, cx, cy, ex, ey);
                float bx = cx + (float)Math.Cos(a) * R * 0.55f, by = cy + (float)Math.Sin(a) * R * 0.55f;
                foreach (double s in new[] { -0.75, 0.75 })
                {
                    double b = a + s;
                    g.DrawLine(pen, bx, by, bx + (float)Math.Cos(b) * R * 0.32f, by + (float)Math.Sin(b) * R * 0.32f);
                }
            }
        }

        static Icon MakeIcon(int size)
        {
            if (size < 16) size = 16;
            using (var bmp = new Bitmap(size, size))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    float r = size * 0.22f;
                    using (var path = new GraphicsPath())
                    {
                        float d = r * 2, w = size - 1;
                        path.AddArc(0, 0, d, d, 180, 90);
                        path.AddArc(w - d, 0, d, d, 270, 90);
                        path.AddArc(w - d, w - d, d, d, 0, 90);
                        path.AddArc(0, w - d, d, d, 90, 90);
                        path.CloseFigure();
                        using (var br = new LinearGradientBrush(new RectangleF(0, 0, size, size), Color.FromArgb(70, 130, 235), Color.FromArgb(25, 45, 120), LinearGradientMode.Vertical))
                            g.FillPath(br, path);
                    }
                    using (var pen = new Pen(Color.White, Math.Max(1.4f, size / 11f)))
                    {
                        pen.StartCap = pen.EndCap = LineCap.Round;
                        DrawFlake(g, size / 2f, size / 2f, size * 0.36f, pen);
                    }
                }
                IntPtr h = bmp.GetHicon();
                var tmp = Icon.FromHandle(h);
                var ico = (Icon)tmp.Clone();
                tmp.Dispose();
                N.DestroyIcon(h);
                return ico;
            }
        }

        static Bitmap Glyph(int kind)
        {
            int s = 16;
            var bmp = new Bitmap(s, s);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                switch (kind)
                {
                    case 1:
                    case 2:
                        using (var pen = new Pen(Color.FromArgb(60, 140, 230), kind == 2 ? 1.8f : 1.3f))
                            DrawFlake(g, 8, 8, kind == 2 ? 7 : 5.5f, pen);
                        break;
                    case 3:
                        using (var br = new SolidBrush(Color.FromArgb(70, 140, 230)))
                        using (var p = new GraphicsPath())
                        {
                            p.AddBezier(8, 1, 8, 1, 3, 8, 3, 10);
                            p.AddArc(3, 6, 10, 9, 180, -180);
                            p.AddBezier(13, 10, 13, 8, 8, 1, 8, 1);
                            g.FillPath(br, p);
                        }
                        break;
                    case 4:
                        using (var br = new SolidBrush(Color.FromArgb(245, 150, 180)))
                            for (int k = 0; k < 5; k++)
                            {
                                double a = k * Math.PI * 2 / 5 - Math.PI / 2;
                                g.FillEllipse(br, 8 + (float)Math.Cos(a) * 3.6f - 3, 8 + (float)Math.Sin(a) * 3.6f - 3, 6, 6);
                            }
                        using (var br = new SolidBrush(Color.FromArgb(255, 220, 120))) g.FillEllipse(br, 6.5f, 6.5f, 3, 3);
                        break;
                    case 5:
                        g.TranslateTransform(8, 8); g.RotateTransform(-40);
                        using (var br = new SolidBrush(Color.FromArgb(225, 110, 30))) g.FillEllipse(br, -7, -3.5f, 14, 7);
                        using (var pen = new Pen(Color.FromArgb(150, 60, 20), 1)) g.DrawLine(pen, -7, 0, 6, 0);
                        break;
                    case 6:
                        using (var br = new SolidBrush(Color.FromArgb(90, 210, 255, 90))) g.FillEllipse(br, 1, 1, 14, 14);
                        using (var br = new SolidBrush(Color.FromArgb(200, 240, 80))) g.FillEllipse(br, 5, 5, 6, 6);
                        break;
                    case 7:
                        using (var pen = new Pen(Color.FromArgb(140, 170, 220), 1.6f)) g.DrawLine(pen, 1, 3, 9, 9);
                        using (var br = new SolidBrush(Color.FromArgb(245, 200, 40)))
                        {
                            var pts = new PointF[10];
                            for (int k = 0; k < 10; k++)
                            {
                                double a = k * Math.PI / 5 - Math.PI / 2;
                                float rr = k % 2 == 0 ? 5.5f : 2.3f;
                                pts[k] = new PointF(10.5f + (float)Math.Cos(a) * rr, 10.5f + (float)Math.Sin(a) * rr);
                            }
                            g.FillPolygon(br, pts);
                        }
                        break;
                    case 8:
                        using (var br = new SolidBrush(Color.FromArgb(245, 185, 20))) g.FillRectangle(br, 5, 6, 10, 5);
                        using (var br = new SolidBrush(Color.FromArgb(245, 185, 20))) g.FillRectangle(br, 9, 2, 5, 5);
                        using (var br = new SolidBrush(Color.FromArgb(140, 145, 155))) g.FillRectangle(br, 1, 5, 3, 7);
                        using (var br = new SolidBrush(Color.FromArgb(40, 40, 45))) { g.FillEllipse(br, 5, 10, 5, 5); g.FillEllipse(br, 11, 10, 5, 5); }
                        break;
                    case 9:
                        using (var br = new SolidBrush(Color.FromArgb(210, 30, 40))) g.FillPolygon(br, new[] { new PointF(2, 13), new PointF(8, 1), new PointF(14, 13) });
                        using (var br = new SolidBrush(Color.White)) { g.FillRectangle(br, 1, 12, 14, 3); g.FillEllipse(br, 6, -1, 4, 4); }
                        break;
                    default:
                        using (var pen = new Pen(Color.Gray, 1.5f)) { g.DrawEllipse(pen, 3, 3, 10, 10); g.DrawLine(pen, 5, 11, 11, 5); }
                        break;
                }
            }
            return bmp;
        }
    }
}
