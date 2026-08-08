using System;
using System.IO;
using System.Text.Json;

namespace RuasolsTavernClient.Services
{
    /// <summary>
    /// Kalici kullanici ayarlari.
    /// %LOCALAPPDATA%\RuasolsTavernClient\settings.json
    /// Sifre/token saklanmaz.
    /// </summary>
    public sealed class Settings
    {
        public string LastNick { get; set; } = "";

        public int MinRamMb { get; set; } = 10240;
        public int MaxRamMb { get; set; } = 10240;

        // Bos = CmlLib otomatik Java yonetsin
        public string JavaPath { get; set; } = "";

        public bool Fullscreen { get; set; } = false;
        public int ResolutionWidth { get; set; } = 1280;
        public int ResolutionHeight { get; set; } = 720;

        public bool HideLauncherOnGameStart { get; set; } = true;
        public bool DebugMode { get; set; } = false;

        /// <summary>Tutarsiz degerleri makul sinirlara cek.</summary>
        public void Normalize()
        {
            // Bu modpack ağır olduğu için RAM profilleri şöyle sabitlenir:
            // 8 GB = minimum, 10 GB = önerilen/varsayılan, 12 GB = yüksek.
            // Eski settings.json içinde 4/6 GB kalmışsa 10 GB'a yükselt.
            if (MaxRamMb < 8192)
            {
                MinRamMb = 10240;
                MaxRamMb = 10240;
            }

            if (MinRamMb < 8192) MinRamMb = MaxRamMb;
            if (MaxRamMb < MinRamMb) MaxRamMb = MinRamMb;
            if (MaxRamMb > 32768) MaxRamMb = 32768;
            if (MinRamMb > MaxRamMb) MinRamMb = MaxRamMb;
            if (ResolutionWidth < 640) ResolutionWidth = 640;
            if (ResolutionHeight < 480) ResolutionHeight = 480;
        }
    }

    public static class SettingsService
    {
        private static readonly object Sync = new();

        public static Settings Load()
        {
            try
            {
                if (File.Exists(ClientConfig.SettingsPath))
                {
                    string json = File.ReadAllText(ClientConfig.SettingsPath);
                    var s = JsonSerializer.Deserialize<Settings>(json) ?? new Settings();
                    s.Normalize();
                    return s;
                }
            }
            catch (Exception ex)
            {
                Log.Error("Ayarlar okunamadi, varsayilanlara donuluyor.", ex);
            }

            var def = new Settings();
            def.Normalize();
            return def;
        }

        public static void Save(Settings settings)
        {
            try
            {
                settings.Normalize();
                Directory.CreateDirectory(ClientConfig.AppDataDir);
                lock (Sync)
                {
                    File.WriteAllText(
                        ClientConfig.SettingsPath,
                        JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
                }
                Log.Info("Ayarlar kaydedildi.");
            }
            catch (Exception ex)
            {
                Log.Error("Ayarlar yazilamadi.", ex);
            }
        }
    }
}
