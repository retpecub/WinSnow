using System;
using System.IO;
using Microsoft.Win32;

namespace WinSnow
{
    enum Mode { Off = 0, Snow = 1, HeavySnow = 2, Rain = 3, Sakura = 4, Leaves = 5, Fireflies = 6, Starfall = 7 }

    static class Settings
    {
        const string Key = @"Software\WinSnow";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static volatile int ModeVal = (int)Mode.Snow;
        public static volatile int LastOnMode = (int)Mode.Snow;
        public static volatile bool Accumulate = true;
        public static volatile bool AutoPlow = true;
        public static volatile bool HideFullscreen = true;
        public static volatile bool CursorSweep = true;
        public static volatile bool IdleFrost = true;
        public static readonly int[] FrostTimes = { 30, 60, 120, 180, 300, 600 };
        public static volatile int FrostDelaySeconds = 60, FrostSpreadSeconds = 60;
        public static volatile bool AutoUpdate = true;
        public const int MinSnowPercent = 10, MaxSnowPercent = 200, SnowPercentStep = 10;
        public static volatile int SnowSpeed = 100;
        public static volatile int SnowAmount = 100;
        public static volatile int Fps = 60;
        public static volatile bool Snowballs = true;
        public static volatile bool Santa = true;
        public static volatile bool NewYearTree;
        public static volatile bool SantaRequested;
        public static volatile bool ClearBallsRequested;
        public static bool FirstRunDone;

        // one-shot commands from the tray to the render thread
        public static volatile bool PlowRequested;
        public static volatile bool ShakeRequested;

        public static Mode Mode { get { return (Mode)ModeVal; } }

        public static void Load()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(Key))
                {
                    if (k == null) return;
                    ModeVal = Get(k, "Mode", ModeVal);
                    LastOnMode = Get(k, "LastOnMode", LastOnMode);
                    Accumulate = Get(k, "Accumulate", 1) != 0;
                    AutoPlow = Get(k, "AutoPlow", 1) != 0;
                    HideFullscreen = Get(k, "HideFullscreen", 1) != 0;
                    CursorSweep = Get(k, "CursorSweep", 1) != 0;
                    IdleFrost = Get(k, "IdleFrost", 1) != 0;
                    FrostDelaySeconds = NormalizeFrostTime(Get(k, "FrostDelaySeconds", 60));
                    FrostSpreadSeconds = NormalizeFrostTime(Get(k, "FrostSpreadSeconds", 60));
                    AutoUpdate = Get(k, "AutoUpdate", 1) != 0;
                    SnowSpeed = NormalizeSnowPercent(Get(k, "SnowSpeed", 100));
                    SnowAmount = NormalizeSnowPercent(Get(k, "SnowAmount", 100));
                    Fps = Get(k, "Fps", 60) >= 50 ? 60 : 30;
                    FirstRunDone = Get(k, "FirstRunDone", 0) != 0;
                    Snowballs = Get(k, "Snowballs", 1) != 0;
                    Santa = Get(k, "Santa", 1) != 0;
                    NewYearTree = Get(k, "NewYearTree", 0) != 0;
                }
                if (ModeVal < 0 || ModeVal > 7) ModeVal = 1;
                if (LastOnMode < 1 || LastOnMode > 7) LastOnMode = 1;
            }
            catch { }
        }

        public static void Save()
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(Key))
                {
                    k.SetValue("Mode", ModeVal, RegistryValueKind.DWord);
                    k.SetValue("LastOnMode", LastOnMode, RegistryValueKind.DWord);
                    k.SetValue("Accumulate", Accumulate ? 1 : 0, RegistryValueKind.DWord);
                    k.SetValue("AutoPlow", AutoPlow ? 1 : 0, RegistryValueKind.DWord);
                    k.SetValue("HideFullscreen", HideFullscreen ? 1 : 0, RegistryValueKind.DWord);
                    k.SetValue("CursorSweep", CursorSweep ? 1 : 0, RegistryValueKind.DWord);
                    k.SetValue("IdleFrost", IdleFrost ? 1 : 0, RegistryValueKind.DWord);
                    k.SetValue("FrostDelaySeconds", FrostDelaySeconds, RegistryValueKind.DWord);
                    k.SetValue("FrostSpreadSeconds", FrostSpreadSeconds, RegistryValueKind.DWord);
                    k.SetValue("AutoUpdate", AutoUpdate ? 1 : 0, RegistryValueKind.DWord);
                    k.SetValue("SnowSpeed", SnowSpeed, RegistryValueKind.DWord);
                    k.SetValue("SnowAmount", SnowAmount, RegistryValueKind.DWord);
                    k.SetValue("Fps", Fps, RegistryValueKind.DWord);
                    k.SetValue("FirstRunDone", FirstRunDone ? 1 : 0, RegistryValueKind.DWord);
                    k.SetValue("Snowballs", Snowballs ? 1 : 0, RegistryValueKind.DWord);
                    k.SetValue("Santa", Santa ? 1 : 0, RegistryValueKind.DWord);
                    k.SetValue("NewYearTree", NewYearTree ? 1 : 0, RegistryValueKind.DWord);
                }
            }
            catch { }
        }

        static int NormalizeFrostTime(int value)
        {
            return Array.IndexOf(FrostTimes, value) >= 0 ? value : 60;
        }

        static int NormalizeSnowPercent(int value)
        {
            value = Math.Max(MinSnowPercent, Math.Min(MaxSnowPercent, value));
            return (value + SnowPercentStep / 2) / SnowPercentStep * SnowPercentStep;
        }

        static int Get(RegistryKey k, string name, int def)
        {
            object o = k.GetValue(name);
            return o is int ? (int)o : def;
        }

        public static bool Autostart
        {
            get
            {
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                        return k != null && k.GetValue("WinSnow") != null;
                }
                catch { return false; }
            }
            set
            {
                try
                {
                    using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                    {
                        if (value) k.SetValue("WinSnow", "\"" + System.Windows.Forms.Application.ExecutablePath + "\"");
                        else k.DeleteValue("WinSnow", false);
                    }
                }
                catch { }
            }
        }

        public static void Log(string s)
        {
            try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "WinSnow.log"), DateTime.Now.ToString("s") + " " + s + Environment.NewLine); }
            catch { }
        }
    }
}
