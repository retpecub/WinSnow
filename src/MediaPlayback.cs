using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.Media.Control;

namespace WinSnow
{
    sealed class MediaPlayback
    {
        Task<bool> check;
        double nextCheck;
        bool playing;
        volatile bool supported = true;
        object manager;

        public bool IsPlaying(double now)
        {
            if (check != null && check.IsCompleted)
            {
                playing = check.GetAwaiter().GetResult();
                check = null;
            }
            if (supported && check == null && now >= nextCheck)
            {
                nextCheck = now + 2;
                check = Task.Factory.StartNew<bool>(ReadPlaying);
            }
            return playing;
        }

        bool ReadPlaying()
        {
            try { return ReadWindowsSessions(); }
            catch (Exception ex)
            {
                manager = null;
                if (ex is TypeLoadException || ex is System.IO.FileNotFoundException ||
                    ex.HResult == unchecked((int)0x80040154)) supported = false;
                return false;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        bool ReadWindowsSessions()
        {
            var sessions = manager as GlobalSystemMediaTransportControlsSessionManager;
            if (sessions == null)
            {
                var request = GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                try
                {
                    for (int attempt = 0; attempt < 50 && (int)request.Status == 0; attempt++)
                        Thread.Sleep(20);
                    if ((int)request.Status == 0) { request.Cancel(); return false; }
                    sessions = request.GetResults();
                    manager = sessions;
                }
                finally { request.Close(); }
            }
            foreach (var session in sessions.GetSessions())
                if (session.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                    return true;
            return false;
        }
    }
}
