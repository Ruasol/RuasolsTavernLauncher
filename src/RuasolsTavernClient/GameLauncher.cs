using System;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using CmlLib.Core;
using CmlLib.Core.Auth;

namespace RuasolsTavernClient.Services
{
    /// <summary>
    /// Minecraft'i baslatan motor (CmlLib.Core). Baslatmadan ONCE kritik dosya
    /// dogrulamasi yapar; eksik varsa oyunu baslatmaz, LauncherValidationException
    /// firlatir. RAM/cozunurluk/Java ayarlari JVM args'a yansitilir.
    /// </summary>
    public sealed class GameLauncher
    {
        public sealed record Progress(double Percent, string Status);

        private readonly IProgress<Progress> _progress;

        public GameLauncher(IProgress<Progress> progress) => _progress = progress;

        public Task<Process> LaunchPremiumAsync(MicrosoftAuth.MinecraftAccount account, Settings settings)
        {
            var session = new MSession(account.Username, account.AccessToken, account.Uuid);
            return LaunchWithSessionAsync(session, settings, forceOfflineLegacy: false);
        }

        public Task<Process> LaunchOfflineAsync(string username, Settings settings)
        {
            if (string.IsNullOrWhiteSpace(username))
                throw new ArgumentException("Kullanıcı adı boş olamaz.", nameof(username));

            username = username.Trim();

            // CmlLib.Core 3.3.9: GetOfflineSession deprecated.
            // CreateOfflineSession produces the correct offline/cracked launch session
            // and prevents Minecraft from treating the account as a restricted Microsoft account.
            var session = MSession.CreateOfflineSession(username);
            return LaunchWithSessionAsync(session, settings, forceOfflineLegacy: true);
        }

        private async Task<Process> LaunchWithSessionAsync(MSession session, Settings settings, bool forceOfflineLegacy = false)
        {
            // 1) Baslatmadan once dogrula.
            _progress.Report(new Progress(0, "Kurulum doğrulanıyor..."));
            var validation = CriticalFileValidator.Validate();
            if (!validation.IsValid)
            {
                Log.Error("Baslatma engellendi (eksik dosya):\n" + validation.HumanReadableMessage);
                throw new LauncherValidationException(validation);
            }

            var path = new MinecraftPath(ClientConfig.GameRoot);
            var launcher = new CMLauncher(path);

            launcher.FileChanged += e =>
            {
                if (e.TotalFileCount > 0)
                {
                    double pct = (double)e.ProgressedFileCount / e.TotalFileCount * 100.0;
                    _progress.Report(new Progress(pct,
                        $"Oyun dosyaları hazırlanıyor ({e.FileKind})... {e.ProgressedFileCount}/{e.TotalFileCount}"));
                }
                else
                {
                    _progress.Report(new Progress(0, $"Oyun dosyaları hazırlanıyor ({e.FileKind})..."));
                }
            };

            launcher.ProgressChanged += (_, e) =>
                _progress.Report(new Progress(e.ProgressPercentage, $"İndiriliyor... %{e.ProgressPercentage}"));

            var option = new MLaunchOption
            {
                Session = session,
                MinimumRamMb = settings.MinRamMb,   // -Xms
                MaximumRamMb = settings.MaxRamMb,   // -Xmx
                FullScreen = settings.Fullscreen,
                ScreenWidth = settings.ResolutionWidth,
                ScreenHeight = settings.ResolutionHeight,
                // 1.16.5 offline/cracked oturumlarda Minecraft ana menudeki Multiplayer butonunu
                // Microsoft aile ayari gibi kilitleyebiliyor. Bu bilinen 1.16.5 offline hesap
                // probleminden kacmak icin client OYNA basinca sunucuya dogrudan baglanir.
                ServerIp = ClientConfig.ServerAddress,
                ServerPort = ClientConfig.ServerPort,
            };

            if (!string.IsNullOrWhiteSpace(settings.JavaPath))
                option.JavaPath = settings.JavaPath;

            // Argumanlarin tamamini LOGLAMA (accessToken icerir). Sadece ozet.
            Log.Info($"Launch ozeti: profil={ClientConfig.VersionProfileName}, oyuncu={session.Username}, " +
                     $"Xms={settings.MinRamMb}MB, Xmx={settings.MaxRamMb}MB, " +
                     $"tamekran={settings.Fullscreen}, cozunurluk={settings.ResolutionWidth}x{settings.ResolutionHeight}, " +
                     $"java={(string.IsNullOrWhiteSpace(settings.JavaPath) ? "otomatik" : settings.JavaPath)}, " +
                     $"sunucu={ClientConfig.ServerAddress}:{ClientConfig.ServerPort}");

            _progress.Report(new Progress(0, "Sürüm çözümleniyor..."));
            var process = await launcher
                .CreateProcessAsync(ClientConfig.VersionProfileName, option)
                .ConfigureAwait(false);

            // CmlLib.Core 3.3.9 bazı Forge 1.16.5 profillerinde ServerIp/ServerPort
            // değerlerini ProcessStartInfo argümanlarına eklemeyebiliyor. Bu yüzden
            // direkt bağlantıyı ve offline legacy oturumu process başlatılmadan önce
            // açıkça yamalıyoruz.
            PatchDirectConnectArguments(process);

            if (forceOfflineLegacy)
            {
                PatchOfflineLaunchArguments(process);
                PatchOfflineMinecraftApiHosts(process);
            }

            // Cikis kodunu logla.
            try
            {
                process.EnableRaisingEvents = true;
                process.Exited += (_, _) =>
                {
                    try { Log.Info($"Oyun kapandi. Cikis kodu: {process.ExitCode}"); }
                    catch { Log.Info("Oyun kapandi (cikis kodu okunamadi)."); }
                };
            }
            catch (Exception ex)
            {
                Log.Warn("Exited olayi baglanamadi: " + ex.GetBaseException().Message);
            }

            _progress.Report(new Progress(100, "Minecraft açılıyor..."));
            process.Start();
            Log.Info("Minecraft process baslatildi.");
            return process;
        }

        private static void PatchDirectConnectArguments(Process process)
        {
            try
            {
                var startInfo = process.StartInfo;

                if (startInfo.ArgumentList.Count > 0)
                {
                    ReplaceArgumentListValue(startInfo.ArgumentList, "--server", ClientConfig.ServerAddress);
                    ReplaceArgumentListValue(startInfo.ArgumentList, "--port", ClientConfig.ServerPort.ToString());
                }

                string args = startInfo.Arguments ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(args))
                {
                    args = ReplaceArgumentValue(args, "--server", ClientConfig.ServerAddress);
                    args = ReplaceArgumentValue(args, "--port", ClientConfig.ServerPort.ToString());
                    startInfo.Arguments = args;
                }
                else if (startInfo.ArgumentList.Count == 0)
                {
                    // Çok eski/garip ProcessStartInfo akışları için fallback.
                    startInfo.Arguments = "--server " + ClientConfig.ServerAddress + " --port " + ClientConfig.ServerPort;
                }

                Log.Info("Direkt sunucu bağlantı argümanları eklendi: " +
                         ClientConfig.ServerAddress + ":" + ClientConfig.ServerPort);
            }
            catch (Exception ex)
            {
                Log.Warn("Direkt sunucu bağlantı argümanları eklenemedi: " + ex.GetBaseException().Message);
            }
        }

        private static void PatchOfflineLaunchArguments(Process process)
        {
            try
            {
                var startInfo = process.StartInfo;

                // CmlLib bazı sürümlerde ProcessStartInfo.Arguments, bazı akışlarda
                // ArgumentList kullanabiliyor. İkisini de legacy offline oturum için
                // yamalıyoruz. Böylece Minecraft hesabı Microsoft parental-control
                // kontrolüne sokulmaz ve cracked/offline girişte multiplayer menüsü
                // yanlışlıkla kilitlenmez.
                if (startInfo.ArgumentList.Count > 0)
                {
                    ReplaceArgumentListValue(startInfo.ArgumentList, "--userType", "legacy");
                    ReplaceArgumentListValue(startInfo.ArgumentList, "--accessToken", "0");
                }

                string args = startInfo.Arguments ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(args))
                {
                    args = ReplaceArgumentValue(args, "--userType", "legacy");
                    args = ReplaceArgumentValue(args, "--accessToken", "0");
                    startInfo.Arguments = args;
                }

                Log.Info("Offline launch legacy userType ile hazırlandı.");
            }
            catch (Exception ex)
            {
                Log.Warn("Offline launch argümanları yamalanamadı: " + ex.GetBaseException().Message);
            }
        }


        private static void PatchOfflineMinecraftApiHosts(Process process)
        {
            try
            {
                var startInfo = process.StartInfo;

                // Minecraft 1.16.x offline/legacy hesaplarda Mojang/Microsoft service
                // endpointlerine ulasip "allowsMultiplayer=false" sonucuna duserek
                // Multiplayer butonunu parental-control kilidi gibi kapatabiliyor.
                // Offline launch icin bu endpointleri gecersiz hostlara aliyoruz. Boylece
                // vanilla 1.16.5 offline hesap kilidi tetiklenmez. Premium login icin
                // uygulanmaz.
                string[] jvmArgs = new[]
                {
                    "-Dminecraft.api.auth.host=https://nope.invalid",
                    "-Dminecraft.api.account.host=https://nope.invalid",
                    "-Dminecraft.api.session.host=https://nope.invalid",
                    "-Dminecraft.api.services.host=https://nope.invalid"
                };

                if (startInfo.ArgumentList.Count > 0)
                {
                    for (int i = jvmArgs.Length - 1; i >= 0; i--)
                    {
                        if (!startInfo.ArgumentList.Contains(jvmArgs[i]))
                            startInfo.ArgumentList.Insert(0, jvmArgs[i]);
                    }
                }

                string args = startInfo.Arguments ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(args))
                {
                    for (int i = jvmArgs.Length - 1; i >= 0; i--)
                    {
                        if (!args.Contains(jvmArgs[i], StringComparison.OrdinalIgnoreCase))
                            args = jvmArgs[i] + " " + args;
                    }
                    startInfo.Arguments = args;
                }

                Log.Info("Offline Minecraft API host bypass JVM argümanları eklendi.");
            }
            catch (Exception ex)
            {
                Log.Warn("Offline Minecraft API host bypass eklenemedi: " + ex.GetBaseException().Message);
            }
        }

        private static void ReplaceArgumentListValue(
            System.Collections.ObjectModel.Collection<string> args,
            string key,
            string value)
        {
            for (int i = 0; i < args.Count; i++)
            {
                if (!string.Equals(args[i], key, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (i + 1 < args.Count)
                    args[i + 1] = value;
                else
                    args.Add(value);
                return;
            }

            args.Add(key);
            args.Add(value);
        }

        private static string ReplaceArgumentValue(string args, string key, string value)
        {
            string escapedKey = Regex.Escape(key);
            string pattern = @"(" + escapedKey + @"\s+)(?:""[^""]*""|\S+)";

            if (Regex.IsMatch(args, pattern, RegexOptions.IgnoreCase))
                return Regex.Replace(args, pattern, "${1}" + value, RegexOptions.IgnoreCase);

            return args + " " + key + " " + value;
        }
    }
}
