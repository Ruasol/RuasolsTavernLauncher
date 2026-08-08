using System;
using System.IO;

namespace RuasolsTavernClient.Services
{
    /// <summary>
    /// Tek yerden yonetilen sabitler. Surum yukseltince (Phase 2 vb.) sadece
    /// buradaki surum sabitlerini degistirmen yeterli; kritik dosya listesi
    /// bunlardan turetilir.
    /// </summary>
    public static class ClientConfig
    {
        // ---- Modpack indirme ----
        public const string ModpackDownloadUrl =
            "https://ruasolcorporation.com/indir/Ruasol%202.rar";

        // Sunucudaki guncel surum numarasi (tek satir metin, ornek: 1.2.6)
        public const string RemoteVersionUrl =
            "https://ruasolcorporation.com/indir/surum.txt";

        // RAR dosyasinin SHA-256 ozeti. Sunucudaki dosya tek satirda 64 hex
        // karakter veya "HASH  DOSYA_ADI" biciminde olabilir.
        public const string ModpackSha256Url =
            "https://ruasolcorporation.com/indir/Ruasol%202.rar.sha256";

        // ---- Launcher (kendi) otomatik guncelleme ----
        // Bu numarayi her yeni launcher surumunde ELLE arttir (ornek: "6.0" -> "7.0").
        public const string LauncherVersion = "6.0";
        // Sunucuda tek satirlik guncel launcher surumu (ornek icerik: 7.0)
        public const string LauncherVersionUrl =
            "https://ruasolcorporation.com/indir/launcher_surum.txt";
        // Resmi launcher indirme sayfasi / indirme endpointi. Yeni surum bulununca
        // tarayicida acilir; launcher arka planda EXE indirip calistirmaz.
        public const string LauncherDownloadPageUrl =
            "https://ruasolcorporation.com/launcher/indir";

        // ---- Fark-bazli (manifest) modpack guncelleme ----
        // Bos birakilirsa klasik .rar akisi kullanilir (manifest opsiyoneldir).
        // Doldurulursa launcher once bu JSON manifesti dener; sadece degisen/eksik
        // dosyalari indirir, pakette olmayanlari siler.
        public const string ModpackManifestUrl =
            "";  // ornek: "https://ruasolcorporation.com/indir/manifest.json"

        // ---- Minecraft / Forge surumleri ----
        public const string VersionProfileName = "Ruasols Tavern";
        public const string McVersion = "1.16.5";
        public const string ForgeVersion = "36.2.39";
        // Mojang'in 1.16.5 client artifact zaman damgasi (client-extra/slim/srg icin)
        public const string McClientStamp = "1.16.5-20210115.111550";

        // ---- Sunucu ----
        public const string ServerAddress = "play.ruasolstavern.com";
        public const ushort ServerPort = 25565;

        // ---- Microsoft (premium) ----
        public const string AzureClientId = "e8496e96-c13f-4041-860e-b6147e4ba827";

        // ---- Oyun kok klasoru: %APPDATA%\.ruasols-tavern ----
        public static string GameRoot { get; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            ".ruasols-tavern");

        // ---- Launcher verisi: %LOCALAPPDATA%\RuasolsTavernClient ----
        public static string AppDataDir { get; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RuasolsTavernClient");

        public static string LauncherLogPath => Path.Combine(AppDataDir, "launcher.log");
        public static string SettingsPath => Path.Combine(AppDataDir, "settings.json");

        // ---- Oyun ici klasorler ----
        public static string ManifestPath => Path.Combine(GameRoot, "manifest.txt");
        public static string CrashReportsDir => Path.Combine(GameRoot, "crash-reports");
        public static string LatestLogPath => Path.Combine(GameRoot, "logs", "latest.log");
        public static string VersionProfileDir =>
            Path.Combine(GameRoot, "versions", VersionProfileName);
    }
}
