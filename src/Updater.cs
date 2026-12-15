using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;

namespace WinSnow
{
    static class Updater
    {
        const string Releases = "https://github.com/retpecub/WinSnow/releases/";
        const string StagePrefix = ".winsnow-update-";
        const string ReadyPrefix = @"Local\WinSnowReady-";
        public static Version Current { get { return typeof(Updater).Assembly.GetName().Version; } }

        public sealed class Update
        {
            public string Folder, Hash;
            public Version Version;
        }

        public static Update Check(string target)
        {
            string[] lines;
            using (var buffer = new MemoryStream())
            {
                Download(Releases + "latest/download/WinSnow.update", buffer, 1024);
                lines = System.Text.Encoding.UTF8.GetString(buffer.ToArray()).Trim().Split('\n');
            }
            Version tag;
            if (lines.Length != 2 || !Version.TryParse(lines[0].Trim(), out tag)
                || tag.Build < 0 || tag.Revision != -1 || !ValidHash(lines[1].Trim()))
                throw new InvalidDataException("Invalid release manifest.");
            var version = new Version(tag.Major, tag.Minor, tag.Build, 0);
            if (version <= Current) return null;

            var update = new Update
            {
                Folder = Path.Combine(Path.GetDirectoryName(target), StagePrefix + Guid.NewGuid().ToString("N")),
                Hash = lines[1].Trim(), Version = version
            };
            Directory.CreateDirectory(update.Folder);
            try
            {
                string candidate = Path.Combine(update.Folder, "next.exe");
                using (var file = new FileStream(candidate, FileMode.CreateNew))
                    Download(Releases + "download/v" + tag.ToString(3) + "/WinSnow.exe", file, 16 * 1024 * 1024);
                Verify(candidate, update.Hash, version);
                return update;
            }
            catch { Clean(update.Folder); throw; }
        }

        static void Download(string url, Stream target, int limit)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var uri = new Uri(url);
            for (int attempt = 0; attempt < 6; attempt++)
            {
                if (uri.Scheme != "https" || !uri.IsDefaultPort || uri.UserInfo.Length != 0 ||
                    (uri.Host != "github.com" && uri.Host != "release-assets.githubusercontent.com" &&
                     uri.Host != "objects.githubusercontent.com"))
                    throw new InvalidDataException("Unexpected release host.");
                var request = (HttpWebRequest)WebRequest.Create(uri);
                request.UserAgent = "WinSnow/" + Current;
                request.AllowAutoRedirect = false;
                request.Timeout = request.ReadWriteTimeout = 15000;
                request.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.BypassCache);
                using (var response = (HttpWebResponse)request.GetResponse())
                {
                    if ((int)response.StatusCode >= 300 && (int)response.StatusCode < 400 &&
                        !string.IsNullOrEmpty(response.Headers["Location"]))
                    {
                        uri = new Uri(uri, response.Headers["Location"]);
                        continue;
                    }
                    if (response.StatusCode != HttpStatusCode.OK || response.ContentLength > limit)
                        throw new InvalidDataException("Unexpected release response.");
                    using (var stream = response.GetResponseStream())
                    {
                        var buffer = new byte[16384];
                        int count;
                        while ((count = stream.Read(buffer, 0, buffer.Length)) != 0)
                        {
                            if (target.Length + count > limit) throw new InvalidDataException("Release asset is too large.");
                            target.Write(buffer, 0, count);
                        }
                    }
                    return;
                }
            }
            throw new InvalidDataException("Too many release redirects.");
        }

        static bool ValidHash(string hash)
        {
            if (hash.Length != 64) return false;
            foreach (char ch in hash) if (!Uri.IsHexDigit(ch)) return false;
            return true;
        }

        internal static void Verify(string path, string hash, Version wanted)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(path))
            {
                string actual = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
                if (!actual.Equals(hash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Update checksum mismatch.");
            }
            var name = AssemblyName.GetAssemblyName(path);
            if (name.Name != "WinSnow" || name.Version != wanted)
                throw new InvalidDataException("Wrong executable or version in update.");
        }

        public static void Start(Update update, string target)
        {
            string helper = Path.Combine(update.Folder, "helper.exe");
            File.Copy(target, helper);
            using (var process = Process.GetCurrentProcess())
            {
                string args = "--apply-update \"" + target + "\" " + process.Id + " " +
                    process.StartTime.ToUniversalTime().Ticks + " " + update.Version + " " + update.Hash;
                using (var child = Launch(helper, args))
                    if (child == null) throw new IOException("Could not start updater.");
            }
        }

        static Process Launch(string exe, string args)
        {
            return Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false });
        }

        public static void Apply(string[] args)
        {
            if (args.Length != 6) return;
            string target = Path.GetFullPath(args[1]);
            string folder = Path.GetDirectoryName(typeof(Updater).Assembly.Location);
            int pid;
            long started;
            Version wanted;
            if (!IsStage(folder, Path.GetDirectoryName(target)) || !int.TryParse(args[2], out pid) ||
                !long.TryParse(args[3], out started) || !Version.TryParse(args[4], out wanted)
                || wanted <= Current || !ValidHash(args[5])) return;

            string candidate = Path.Combine(folder, "next.exe");
            string backup = Path.Combine(folder, "previous.exe");
            bool replaced = false, exited = false;
            Process child = null;
            try
            {
                using (var parent = FindParent(pid, started))
                    if (parent != null && !parent.WaitForExit(20000)) throw new IOException("WinSnow did not exit.");
                exited = true;
                if (AssemblyName.GetAssemblyName(target).Version != Current)
                    throw new InvalidDataException("WinSnow changed while downloading.");
                Verify(candidate, args[5], wanted);
                string key = Guid.NewGuid().ToString("N");
                using (var ready = new EventWaitHandle(false, EventResetMode.ManualReset, ReadyPrefix + key))
                {
                    File.Replace(candidate, target, backup);
                    replaced = true;
                    child = Launch(target, "--update-ready " + key);
                    if (child == null || !ready.WaitOne(12000)) throw new IOException("Updated WinSnow did not start.");
                }
                Clean(folder);
            }
            catch (Exception ex)
            {
                Settings.Log("Update: " + ex.Message);
                try
                {
                    if (replaced)
                    {
                        if (child != null && !child.HasExited) { child.Kill(); child.WaitForExit(5000); }
                        File.Replace(backup, target, null);
                    }
                    if (exited) using (Launch(target, "--skip-update-once")) { }
                    Clean(folder);
                }
                catch (Exception error) { Settings.Log("Update recovery: " + error.Message); }
            }
            finally { if (child != null) child.Dispose(); }
        }

        static Process FindParent(int pid, long started)
        {
            try
            {
                var parent = Process.GetProcessById(pid);
                if (parent.StartTime.ToUniversalTime().Ticks == started) return parent;
                parent.Dispose();
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            return null;
        }

        public static void SignalReady(string key)
        {
            Guid parsed;
            if (!Guid.TryParseExact(key, "N", out parsed)) return;
            try { using (var ready = EventWaitHandle.OpenExisting(ReadyPrefix + key)) ready.Set(); }
            catch (WaitHandleCannotBeOpenedException) { }
        }

        static bool IsStage(string folder, string parent)
        {
            string name = Path.GetFileName(folder);
            Guid parsed;
            return string.Equals(Path.GetDirectoryName(folder), parent, StringComparison.OrdinalIgnoreCase)
                && name.StartsWith(StagePrefix, StringComparison.Ordinal)
                && Guid.TryParseExact(name.Substring(StagePrefix.Length), "N", out parsed);
        }

        public static void Clean(string folder)
        {
            try
            {
                File.Delete(Path.Combine(folder, "next.exe"));
                File.Delete(Path.Combine(folder, "previous.exe"));
                File.Delete(Path.Combine(folder, "helper.exe"));
                Directory.Delete(folder);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public static void CleanOldStages(string target)
        {
            string parent = Path.GetDirectoryName(target);
            try
            {
                foreach (string folder in Directory.EnumerateDirectories(parent, StagePrefix + "*"))
                    if (IsStage(folder, parent) && Directory.GetCreationTimeUtc(folder) < DateTime.UtcNow.AddDays(-1)
                        && !File.Exists(Path.Combine(folder, "previous.exe"))
                        && (File.GetAttributes(folder) & FileAttributes.ReparsePoint) == 0)
                        Clean(folder);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
