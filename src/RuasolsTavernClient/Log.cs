using System;
using System.IO;

namespace RuasolsTavernClient.Services
{
    /// <summary>
    /// Basit, thread-safe dosya loglayici.
    /// %LOCALAPPDATA%\RuasolsTavernClient\launcher.log
    /// </summary>
    public static class Log
    {
        private static readonly object Sync = new();

        public static string FilePath => ClientConfig.LauncherLogPath;

        public static void Info(string message) => Write("INFO ", message);
        public static void Warn(string message) => Write("WARN ", message);
        public static void Error(string message) => Write("ERROR", message);

        public static void Error(string context, Exception ex)
            => Write("ERROR", context + Environment.NewLine + ex);

        private static void Write(string level, string message)
        {
            try
            {
                Directory.CreateDirectory(ClientConfig.AppDataDir);
                lock (Sync)
                {
                    File.AppendAllText(
                        FilePath,
                        $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{level}] {message}{Environment.NewLine}");
                }
            }
            catch
            {
                // Log yazilamazsa uygulamayi dusurme.
            }
        }

        /// <summary>Log dosyasi cok buyurse (5 MB) basit rotasyon.</summary>
        public static void RotateIfNeeded()
        {
            try
            {
                var info = new FileInfo(FilePath);
                if (info.Exists && info.Length > 5L * 1024 * 1024)
                {
                    string old = FilePath + ".1";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(FilePath, old);
                }
            }
            catch { /* yut */ }
        }
    }
}
