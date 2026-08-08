using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using SharpCompress.Archives;
using SharpCompress.Common;

namespace RuasolsTavernClient.Services
{
    /// <summary>
    /// Modpack indirme, guncelleme ve ONARIM. Sadece surum farkina degil,
    /// kritik dosya/klasor eksikligine ve yarim kalan kuruluma da bakar.
    /// Indirme/cikarma gecici klasorde yapilir; ancak dogrulama basarili olursa
    /// surum yazilir. Boylece oyuncu yarim kurulumla kalmaz.
    /// </summary>
    public sealed class ModpackUpdater
    {
        public sealed record Progress(double Percent, string Status);

        private const int MaxDownloadAttempts = 4;
        private const int MaxTextAttempts = 4;
        private const int DownloadBufferSize = 1024 * 1024;
        private const long MinimumArchiveSizeBytes = 5L * 1024L * 1024L;
        private static readonly TimeSpan NoProgressTimeout = TimeSpan.FromSeconds(75);
        private static readonly TimeSpan SmallRequestTimeout = TimeSpan.FromSeconds(60);

        private static string WorkRoot => Path.Combine(ClientConfig.GameRoot, "_rt_work");
        private static string InstallingMarker => Path.Combine(ClientConfig.GameRoot, ".installing");

        private readonly IProgress<Progress> _progress;

        public ModpackUpdater(IProgress<Progress> progress) => _progress = progress;

        private void Report(double pct, string status) => _progress.Report(new Progress(pct, status));

        // ---- Karar ----

        public enum UpdateReason
        {
            None,
            NoLocalVersion,
            VersionMismatch,
            MissingCriticalFiles,
            MissingDirectories,
            HalfFinishedInstall
        }

        /// <summary>Indirme/onarim gerekli mi, gerekiyorsa neden?</summary>
        public async Task<UpdateReason> DecideAsync(CancellationToken ct = default)
        {
            Directory.CreateDirectory(ClientConfig.GameRoot);
            Report(2, "Kurulum kontrol ediliyor...");

            if (File.Exists(InstallingMarker))
                return UpdateReason.HalfFinishedInstall;

            string? local = TryReadLocalVersion();
            if (string.IsNullOrWhiteSpace(local))
                return UpdateReason.NoLocalVersion;

            var validation = CriticalFileValidator.Validate();
            if (validation.MissingDirectories.Count > 0)
                return UpdateReason.MissingDirectories;
            if (validation.MissingFiles.Count > 0)
                return UpdateReason.MissingCriticalFiles;

            string? remote = await TryGetRemoteVersionAsync(ct).ConfigureAwait(false);
            if (remote is not null && !string.Equals(local, remote, StringComparison.OrdinalIgnoreCase))
                return UpdateReason.VersionMismatch;

            return UpdateReason.None;
        }

        /// <summary>
        /// Gerekliyse indirir/onarir; sonrasinda dogrular. Zaten hazirsa hicbir sey indirmez.
        /// </summary>
        public async Task EnsureReadyAsync(CancellationToken ct = default)
        {
            var reason = await DecideAsync(ct).ConfigureAwait(false);
            if (reason == UpdateReason.None)
            {
                Report(100, "Güncel. Başlatılıyor...");
                Log.Info("Modpack guncel; indirme yok.");
                return;
            }

            Log.Info("Indirme/onarim gerekli. Sebep: " + reason);
            Report(3, ReasonText(reason));
            string? remote = await TryGetRemoteVersionAsync(ct).ConfigureAwait(false);
            await DownloadAndApplyAsync(remote, cleanInstall: false, ct: ct).ConfigureAwait(false);
        }

        /// <summary>Zorla yeniden indir ve mevcut kurulumun uzerine uygula (onar).</summary>
        public async Task RepairAsync(CancellationToken ct = default)
        {
            Log.Info("Manuel onarim baslatildi.");
            string? remote = await TryGetRemoteVersionAsync(ct).ConfigureAwait(false);
            await DownloadAndApplyAsync(remote, cleanInstall: false, ct: ct).ConfigureAwait(false);
        }

        /// <summary>Oyun klasorlerini silip tamamen sifirdan kur.</summary>
        public async Task FullCleanInstallAsync(CancellationToken ct = default)
        {
            Log.Info("Tam sifir kurulum baslatildi.");
            Report(1, "Kurulum paketi hazırlanıyor...");

            // Eski kurulum, yeni paket indirilip SHA-256 ile doğrulanmadan silinmez.
            // Böylece geçici bir ağ hatası oyuncuyu tamamen kurulumdan mahrum bırakmaz.
            string? remote = await TryGetRemoteVersionAsync(ct).ConfigureAwait(false);
            await DownloadAndApplyAsync(remote, cleanInstall: true, ct: ct).ConfigureAwait(false);
        }

        /// <summary>Sadece kontrol; indirme yapmaz.</summary>
        public CriticalFileValidator.Result CheckOnly() => CriticalFileValidator.Validate();

        // ---- Indir + uygula + dogrula ----

        private async Task DownloadAndApplyAsync(string? remoteVersion, bool cleanInstall, CancellationToken ct)
        {
            SafeDeleteDirectory(WorkRoot);
            Directory.CreateDirectory(WorkRoot);

            string rarPath = Path.Combine(WorkRoot, "Ruasol.rar");
            string stageDir = Path.Combine(WorkRoot, "stage");

            try
            {
                // 1) Önce küçük SHA-256 dosyasını al. Hosting geçici olarak cevap
                // vermiyorsa 800 MB arşivi boşuna indirmemiş oluruz.
                string expectedSha256 = await FetchRemoteSha256Async(ct).ConfigureAwait(false);

                // 2) Indir (gecici .download dosyasina, sonra tasi)
                await DownloadFileAsync(ClientConfig.ModpackDownloadUrl, rarPath, ct).ConfigureAwait(false);

                // 3) RAR biçimini ve yayımlanan SHA-256 özetini doğrula.
                Report(40, "Arşiv doğrulanıyor...");
                await Task.Run(() => ValidateArchiveFile(rarPath), ct).ConfigureAwait(false);
                await VerifyArchiveSha256Async(rarPath, expectedSha256, ct).ConfigureAwait(false);

                // 4) Önce geçici klasöre çıkar. Tam sıfır kurulumda bile mevcut
                // kurulum ancak yeni paket bütünüyle doğrulanıp açıldıktan sonra silinir.
                Report(42, "Dosyalar ayıklanıyor...");
                await ExtractArchiveAsync(rarPath, stageDir, ct).ConfigureAwait(false);

                if (cleanInstall)
                {
                    Report(69, "Eski kurulum temizleniyor...");
                    foreach (var dir in new[] { "mods", "config", "libraries", "versions" })
                        SafeDeleteDirectory(Path.Combine(ClientConfig.GameRoot, dir));
                    TryDelete(ClientConfig.ManifestPath);
                    TryDelete(InstallingMarker);
                }

                // 5) Yarim kurulum isareti koy
                Directory.CreateDirectory(ClientConfig.GameRoot);
                File.WriteAllText(InstallingMarker, DateTime.Now.ToString("O"));

                // 6) Hedefe uygula (degisenleri kopyala, kullanici dosyalarini koru)
                Report(70, "Dosyalar yerleştiriliyor...");
                await MergeCopyAsync(stageDir, ClientConfig.GameRoot, ct).ConfigureAwait(false);

                // 5b) Ayna esitleme: pakette ARTIK olmayan yonetilen dosyalari sil
                // ("ne silersem o silinsin"). Kullaniciya ait alanlara asla dokunulmaz.
                Report(94, "Eski dosyalar temizleniyor...");
                await PruneRemovedAsync(stageDir, ClientConfig.GameRoot, ct).ConfigureAwait(false);

                // 6) Uygulamadan SONRA tekrar dogrula
                Report(96, "Kurulum doğrulanıyor...");
                var validation = CriticalFileValidator.Validate();
                if (!validation.IsValid)
                {
                    // Isareti birak ki bir dahaki acilista tekrar onarilsin; surum YAZMA.
                    Log.Error("Uygulamadan sonra dogrulama basarisiz:\n" + validation.HumanReadableMessage);
                    throw new LauncherValidationException(validation);
                }

                // 7) Her sey tamamsa surumu yaz ve isareti kaldir.
                // Onemli: uzak surum (surum.txt) o an okunamamis olsa bile mutlaka bir
                // manifest yaz. Aksi halde surum kaydedilmez ve her acilista "ilk kurulum"
                // (NoLocalVersion) sanilip modpack bastan indirilir; bu da oyuncu
                // ayarlarinin (options/waypoint vb.) her seferinde sifirlanmasina yol acar.
                string versionToWrite = !string.IsNullOrWhiteSpace(remoteVersion)
                    ? remoteVersion!
                    : (TryReadLocalVersion() ?? (ClientConfig.McVersion + "-" + ClientConfig.ForgeVersion));
                File.WriteAllText(ClientConfig.ManifestPath, "version=" + versionToWrite);

                TryDelete(InstallingMarker);
                Report(100, "Kurulum tamam.");
                Log.Info("Modpack kurulumu/onarimi tamamlandi. Surum=" + (remoteVersion ?? "(bilinmiyor)"));
            }
            finally
            {
                SafeDeleteDirectory(WorkRoot);
            }
        }

        // ---- Uzak/yerel surum ----

        private static async Task<string?> TryGetRemoteVersionAsync(CancellationToken ct)
        {
            try
            {
                string text = await GetTextWithRetryAsync(
                    ClientConfig.RemoteVersionUrl,
                    purpose: "Uzak sürüm",
                    attempts: 3,
                    timeout: TimeSpan.FromSeconds(35),
                    cacheBypass: true,
                    ct: ct).ConfigureAwait(false);
                return text.Trim();
            }
            catch (Exception ex)
            {
                Log.Warn("Uzak surum okunamadi: " + ex.GetBaseException().Message);
                return null;
            }
        }

        private static string? TryReadLocalVersion()
        {
            try
            {
                if (!File.Exists(ClientConfig.ManifestPath)) return null;
                string content = File.ReadAllText(ClientConfig.ManifestPath).Trim();
                int eq = content.IndexOf('=');
                return eq >= 0 ? content[(eq + 1)..].Trim() : content;
            }
            catch { return null; }
        }

        // ---- Indirme ----

        private async Task DownloadFileAsync(string url, string destinationPath, CancellationToken ct)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
            string tempPath = destinationPath + ".download";
            TryDelete(tempPath);
            TryDelete(destinationPath);

            Exception? last = null;
            Log.Info("Indirme basladi.");

            for (int attempt = 1; attempt <= MaxDownloadAttempts; attempt++)
            {
                try
                {
                    Report(5, $"Modpack indiriliyor... (deneme {attempt}/{MaxDownloadAttempts})");
                    await DownloadSingleAttemptAsync(url, tempPath, ct).ConfigureAwait(false);
                    ValidateArchiveFile(tempPath);

                    if (File.Exists(destinationPath)) File.Delete(destinationPath);
                    File.Move(tempPath, destinationPath);
                    Log.Info("Indirme bitti.");
                    return;
                }
                catch (Exception ex)
                {
                    last = ex;
                    Log.Warn($"Indirme denemesi {attempt} basarisiz: {ex.GetBaseException().Message}");
                    TryDelete(tempPath);
                    if (attempt < MaxDownloadAttempts)
                        await Task.Delay(TimeSpan.FromSeconds(Math.Min(12, 2 * attempt)), ct).ConfigureAwait(false);
                }
            }

            throw new InvalidOperationException(
                "Modpack indirilemedi. Baglanti kesilmis, sunucu yanit vermemis ya da " +
                "antivirus dosyayi engellemis olabilir.", last);
        }

        private async Task DownloadSingleAttemptAsync(string url, string tempPath, CancellationToken ct)
        {
            using var handler = new SocketsHttpHandler
            {
                AutomaticDecompression = DecompressionMethods.None,
                ConnectTimeout = TimeSpan.FromSeconds(25),
                PooledConnectionLifetime = TimeSpan.FromMinutes(5)
            };
            using var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("RuasolsTavernClient/2.0");
            client.DefaultRequestHeaders.CacheControl =
                new CacheControlHeaderValue { NoCache = true, NoStore = true, MustRevalidate = true };

            using var request = new HttpRequestMessage(HttpMethod.Get, BuildCacheBypassUrl(url));
            using var response = await client
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            long? total = response.Content.Headers.ContentLength;
            if (total.HasValue && total.Value < MinimumArchiveSizeBytes)
                throw new IOException("Sunucu beklenenden cok kucuk bir dosya dondurdu.");

            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write,
                FileShare.Read, DownloadBufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);

            byte[] buffer = new byte[DownloadBufferSize];
            long read = 0;

            while (true)
            {
                int n;
                using (var readTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    readTimeout.CancelAfter(NoProgressTimeout);
                    try
                    {
                        n = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), readTimeout.Token)
                            .ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        throw new TimeoutException("Sunucudan uzun sure veri gelmedi. Indirme donmus kabul edildi.");
                    }
                }

                if (n == 0) break;
                await fs.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
                read += n;

                double pct = total.HasValue && total.Value > 0 ? 5 + (double)read / total.Value * 35 : 20;
                Report(pct, total.HasValue
                    ? $"Modpack indiriliyor... {Bytes(read)} / {Bytes(total.Value)}"
                    : $"Modpack indiriliyor... {Bytes(read)}");
            }

            await fs.FlushAsync(ct).ConfigureAwait(false);

            if (read == 0)
                throw new IOException("Indirilen dosya 0 byte. Sunucu bos yanit dondu.");
            if (total.HasValue && read != total.Value)
                throw new IOException($"Indirilen dosya eksik. Beklenen {Bytes(total.Value)}, gelen {Bytes(read)}.");
            if (read < MinimumArchiveSizeBytes)
                throw new IOException("Indirilen dosya beklenenden cok kucuk.");
        }

        // ---- Cikarma (gecici klasore) ----

        private async Task ExtractArchiveAsync(string archivePath, string stageDir, CancellationToken ct)
        {
            SafeDeleteDirectory(stageDir);
            Directory.CreateDirectory(stageDir);

            try
            {
                await Task.Run(() =>
                {
                    using var archive = ArchiveFactory.OpenArchive(archivePath);
                    var entries = archive.Entries.Where(e => !e.IsDirectory).ToList();
                    if (entries.Count == 0)
                        throw new InvalidDataException("Arsivin icinde cikarilacak dosya bulunamadi.");

                    Log.Info($"Extract basladi. Dosya sayisi: {entries.Count}");
                    int total = entries.Count, done = 0;

                    foreach (var entry in entries)
                    {
                        ct.ThrowIfCancellationRequested();
                        ValidateEntryPath(stageDir, entry.Key);

                        entry.WriteToDirectory(stageDir, new ExtractionOptions
                        {
                            ExtractFullPath = true,
                            Overwrite = true,
                            PreserveFileTime = true
                        });

                        done++;
                        double pct = 42 + (double)done / total * 28; // 42 -> 70
                        Report(Math.Min(pct, 70), $"Dosyalar ayıklanıyor... {done}/{total}");
                    }

                    Log.Info("Extract bitti.");
                }, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.Error("Extract hatasi.", ex);
                throw new InvalidDataException(
                    "Arsiv cikarilamadi. Dosya bozuk olabilir ya da disk/izin sorunu olabilir.\n" +
                    ex.GetBaseException().Message, ex);
            }
        }

        // ---- Gecici klasorden hedefe kopyala ----

        private async Task MergeCopyAsync(string sourceDir, string targetDir, CancellationToken ct)
        {
            await Task.Run(() =>
            {
                Directory.CreateDirectory(targetDir);
                var files = Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories);
                int total = Math.Max(files.Length, 1), done = 0;
                var failures = new List<string>();

                foreach (var file in files)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        string rel = Path.GetRelativePath(sourceDir, file);
                        string dest = Path.Combine(targetDir, rel);
                        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);

                        CopyPolicy policy = ClassifyCopy(rel);

                        if (policy == CopyPolicy.SeedOnce)
                        {
                            // Kullaniciya ait dosya: yalnizca yoksa olustur, varsa DOKUNMA.
                            // (waypoint'ler, saves, screenshots, options-shader vb.)
                            if (!File.Exists(dest))
                                File.Copy(file, dest, overwrite: false);
                        }
                        else if (policy == CopyPolicy.MergeOptions)
                        {
                            // options.txt / optionsof.txt: ilk kurulumda oldugu gibi kopyala;
                            // varsa satir bazinda birlestir (yeni ayar/tus eklenir, mevcut degerler korunur).
                            if (!File.Exists(dest))
                                File.Copy(file, dest, overwrite: false);
                            else
                                MergeOptionsFile(file, dest);
                        }
                        else
                        {
                            // Paket kaynagi (mods, config, libraries, versions ...):
                            // yalnizca farkliysa kopyala -> degismeyen dosyayi bosuna yeniden yazmaz.
                            if (!File.Exists(dest) || !SameContent(file, dest))
                            {
                                if (File.Exists(dest)) File.SetAttributes(dest, FileAttributes.Normal);
                                File.Copy(file, dest, overwrite: true);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        failures.Add(Path.GetFileName(file) + ": " + ex.GetBaseException().Message);
                        Log.Error("Kopyalanamadi: " + file, ex);
                    }

                    done++;
                    if (done % 25 == 0 || done == total)
                    {
                        double pct = 70 + (double)done / total * 25; // 70 -> 95
                        Report(Math.Min(pct, 95), $"Dosyalar yerleştiriliyor... {done}/{total}");
                    }
                }

                if (failures.Count > 0)
                    throw new IOException(
                        $"Bazi dosyalar yerlestirlemedi ({failures.Count} adet). " +
                        "Minecraft/antivirus dosyayi kilitliyor olabilir.\n" +
                        string.Join(Environment.NewLine, failures.Take(8)));
            }, ct).ConfigureAwait(false);
        }

        // ---- Dosya koruma politikasi ----

        private enum CopyPolicy { Overwrite, SeedOnce, MergeOptions }

        /// <summary>
        /// Bir dosyanin guncellemede nasil ele alinacagini belirler.
        /// Overwrite  = paket kaynagi, her zaman guncel tutulur (mods/config/versions...).
        /// SeedOnce   = kullaniciya ait; yoksa olusturulur, varsa asla ezilmez (waypoint/saves...).
        /// MergeOptions = options dosyalari; satir bazinda birlestirilir.
        /// </summary>
        private static CopyPolicy ClassifyCopy(string rel)
        {
            string p = rel.Replace('\\', '/').ToLowerInvariant().TrimStart('/');

            // Ayar dosyalari: yeni tus atamalari/ayarlar eklenir, mevcut degerler korunur.
            if (p == "options.txt" || p == "optionsof.txt" || p == "optionsshaders.txt")
                return CopyPolicy.MergeOptions;

            // Tamamen kullaniciya ait alanlar: bir kez tohumlanir, sonra asla ezilmez.
            if (p == "servers.dat"
                || p.StartsWith("saves/")
                || p.StartsWith("screenshots/")
                || p.StartsWith("journeymap/")     // waypoint'ler ve harita verisi
                || p.StartsWith("shaderpacks/")
                || p.StartsWith("resourcepacks/")
                || p.StartsWith("logs/")
                || p.StartsWith("crash-reports/"))
                return CopyPolicy.SeedOnce;

            return CopyPolicy.Overwrite;
        }

        /// <summary>
        /// options.txt / optionsof.txt icin: oyuncunun mevcut satirlarina hic dokunmadan,
        /// pakette olup oyuncuda olmayan ayar anahtarlarini ekler. Boylece yeni tus atamalarini
        /// dagitabilirsin ama oyuncunun kendi ayarlari (ve mevcut tuslari) korunur.
        /// </summary>
        private static void MergeOptionsFile(string sourceFile, string destFile)
        {
            try
            {
                var destLines = File.ReadAllLines(destFile).ToList();
                var have = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var line in destLines)
                {
                    int c = line.IndexOf(':');
                    if (c > 0) have.Add(line.Substring(0, c));
                }

                bool changed = false;
                foreach (var line in File.ReadAllLines(sourceFile))
                {
                    int c = line.IndexOf(':');
                    if (c <= 0) continue;
                    string key = line.Substring(0, c);
                    if (!have.Contains(key))
                    {
                        destLines.Add(line);   // pakette olan yeni ayar/tus -> ekle
                        have.Add(key);
                        changed = true;
                    }
                }

                if (changed)
                    File.WriteAllLines(destFile, destLines);
            }
            catch (Exception ex)
            {
                // Birlestirme basarisiz olursa oyuncunun dosyasina dokunma.
                Log.Warn("options birlestirilemedi (" + Path.GetFileName(destFile) + "): "
                         + ex.GetBaseException().Message);
            }
        }

        /// <summary>
        /// Ayna esitleme: hedefte olup pakette (stage) ARTIK bulunmayan yonetilen
        /// dosyalari siler. Yalnizca paketin fiilen yonettigi kok klasorlere dokunur;
        /// kullaniciya ait alanlar (saves/journeymap/options...) ve kok seviyesindeki
        /// gevsek dosyalar korunur.
        /// </summary>
        private async Task PruneRemovedAsync(string stageDir, string targetDir, CancellationToken ct)
        {
            await Task.Run(() =>
            {
                if (!Directory.Exists(stageDir) || !Directory.Exists(targetDir)) return;

                var stageFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var stageRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var f in Directory.GetFiles(stageDir, "*", SearchOption.AllDirectories))
                {
                    string rel = Norm(Path.GetRelativePath(stageDir, f));
                    stageFiles.Add(rel);
                    int s = rel.IndexOf('/');
                    if (s > 0) stageRoots.Add(rel.Substring(0, s));
                }

                int removed = 0;
                foreach (var f in Directory.GetFiles(targetDir, "*", SearchOption.AllDirectories))
                {
                    ct.ThrowIfCancellationRequested();
                    string rel = Norm(Path.GetRelativePath(targetDir, f));

                    if (rel.StartsWith("_rt_work/")) continue;          // launcher calisma alani
                    int slash = rel.IndexOf('/');
                    if (slash <= 0) continue;                           // kok seviye dosya -> dokunma
                    string root = rel.Substring(0, slash);

                    if (ClassifyCopy(rel) != CopyPolicy.Overwrite) continue; // kullanici dosyasi -> koru
                    if (!stageRoots.Contains(root)) continue;           // paket bu koku yonetmiyor
                    if (stageFiles.Contains(rel)) continue;             // hala pakette var

                    try
                    {
                        File.SetAttributes(f, FileAttributes.Normal);
                        File.Delete(f);
                        removed++;
                    }
                    catch (Exception ex)
                    {
                        Log.Warn("Silinemedi: " + rel + " (" + ex.GetBaseException().Message + ")");
                    }
                }

                foreach (var root in stageRoots)
                    TryRemoveEmptyDirs(Path.Combine(targetDir, root));

                if (removed > 0) Log.Info("Ayna esitleme: " + removed + " eski dosya silindi.");
            }, ct).ConfigureAwait(false);
        }

        private static string Norm(string rel) =>
            rel.Replace('\\', '/').ToLowerInvariant().TrimStart('/');

        private static void TryRemoveEmptyDirs(string dir)
        {
            try
            {
                if (!Directory.Exists(dir)) return;
                foreach (var sub in Directory.GetDirectories(dir))
                    TryRemoveEmptyDirs(sub);
                if (Directory.GetFileSystemEntries(dir).Length == 0)
                    Directory.Delete(dir);
            }
            catch { }
        }

        // Iki dosya ayni mi? (once boyut, sonra SHA-256)
        private static bool SameContent(string a, string b)
        {
            try
            {
                var fa = new FileInfo(a);
                var fb = new FileInfo(b);
                if (!fb.Exists || fa.Length != fb.Length) return false;
                return Sha256(a) == Sha256(b);
            }
            catch { return false; }
        }

        private static string Sha256(string path)
        {
            using var sha = SHA256.Create();
            using var fs = File.OpenRead(path);
            return Convert.ToHexString(sha.ComputeHash(fs));
        }

        private async Task<string> FetchRemoteSha256Async(CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(ClientConfig.ModpackSha256Url))
                throw new InvalidOperationException("Modpack SHA-256 adresi yapılandırılmamış.");

            Report(4, "Paket bütünlüğü kontrol ediliyor...");
            Log.Info("Modpack SHA-256 adresi: " + ClientConfig.ModpackSha256Url);

            string text = await GetTextWithRetryAsync(
                ClientConfig.ModpackSha256Url,
                purpose: "Modpack SHA-256",
                attempts: MaxTextAttempts,
                timeout: SmallRequestTimeout,
                cacheBypass: false,
                ct: ct).ConfigureAwait(false);

            Match match = Regex.Match(text, @"(?i)\b[0-9a-f]{64}\b");
            if (!match.Success)
                throw new InvalidDataException("Sunucudaki modpack SHA-256 dosyası geçersiz.");

            return match.Value.ToUpperInvariant();
        }

        private async Task VerifyArchiveSha256Async(
            string archivePath, string expectedHex, CancellationToken ct)
        {
            Report(41, "SHA-256 bütünlüğü doğrulanıyor...");

            byte[] expected = Convert.FromHexString(expectedHex);
            using var sha = SHA256.Create();
            await using var stream = new FileStream(
                archivePath, FileMode.Open, FileAccess.Read, FileShare.Read,
                DownloadBufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
            byte[] actual = await sha.ComputeHashAsync(stream, ct).ConfigureAwait(false);

            if (!CryptographicOperations.FixedTimeEquals(expected, actual))
                throw new InvalidDataException(
                    "Modpack SHA-256 doğrulaması başarısız. Dosya eksik, bozuk veya değiştirilmiş olabilir.");

            Log.Info("Modpack SHA-256 dogrulamasi basarili: " + Convert.ToHexString(actual));
        }


        private static async Task<string> GetTextWithRetryAsync(
            string url,
            string purpose,
            int attempts,
            TimeSpan timeout,
            bool cacheBypass,
            CancellationToken ct)
        {
            Exception? last = null;

            for (int attempt = 1; attempt <= attempts; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                string requestUrl = cacheBypass ? BuildCacheBypassUrl(url) : url;

                try
                {
                    using var handler = new SocketsHttpHandler
                    {
                        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
                        ConnectTimeout = TimeSpan.FromSeconds(30),
                        PooledConnectionLifetime = TimeSpan.FromMinutes(2)
                    };
                    using var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("RuasolsTavernClient/6.1");
                    http.DefaultRequestHeaders.CacheControl =
                        new CacheControlHeaderValue { NoCache = true, NoStore = true, MustRevalidate = true };

                    using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    attemptCts.CancelAfter(timeout);
                    using var request = new HttpRequestMessage(HttpMethod.Get, requestUrl);
                    using var response = await http.SendAsync(
                        request, HttpCompletionOption.ResponseHeadersRead, attemptCts.Token)
                        .ConfigureAwait(false);
                    response.EnsureSuccessStatusCode();

                    string body = await response.Content.ReadAsStringAsync(attemptCts.Token)
                        .ConfigureAwait(false);
                    if (string.IsNullOrWhiteSpace(body))
                        throw new InvalidDataException(purpose + " sunucudan boş döndü.");

                    if (attempt > 1)
                        Log.Info($"{purpose} {attempt}. denemede alindi.");
                    return body;
                }
                catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
                {
                    last = new TimeoutException($"{purpose} isteği {timeout.TotalSeconds:0} saniyede yanıt vermedi.", ex);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    last = ex;
                }

                Log.Warn($"{purpose} denemesi {attempt}/{attempts} basarisiz: " +
                         last!.GetBaseException().Message);
                if (attempt < attempts)
                    await Task.Delay(TimeSpan.FromSeconds(Math.Min(12, 2 * attempt)), ct)
                        .ConfigureAwait(false);
            }

            throw new HttpRequestException(
                $"{purpose} {attempts} denemeden sonra alınamadı. Sunucu bağlantısı geçici olarak yavaş veya erişilemez olabilir.",
                last);
        }

        // ---- Dogrulama / yardimcilar ----

        private static void ValidateArchiveFile(string archivePath)
        {
            if (!File.Exists(archivePath))
                throw new FileNotFoundException("Indirilen RAR bulunamadi.", archivePath);

            var info = new FileInfo(archivePath);
            if (info.Length == 0)
                throw new InvalidDataException("Indirilen dosya 0 byte.");
            if (info.Length < MinimumArchiveSizeBytes)
                throw new InvalidDataException($"Indirilen dosya cok kucuk: {Bytes(info.Length)}.");

            byte[] header = new byte[8];
            using (var fs = new FileStream(archivePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (fs.Read(header, 0, header.Length) < 7)
                    throw new InvalidDataException("RAR basligi okunamadi.");
            }

            if (header[0] == (byte)'<' || header[0] == 0xEF)
                throw new InvalidDataException("Sunucu RAR yerine HTML/metin dondurmus gibi gorunuyor.");

            bool rar4 = header[0] == 0x52 && header[1] == 0x61 && header[2] == 0x72 && header[3] == 0x21
                        && header[4] == 0x1A && header[5] == 0x07 && header[6] == 0x00;
            bool rar5 = header[0] == 0x52 && header[1] == 0x61 && header[2] == 0x72 && header[3] == 0x21
                        && header[4] == 0x1A && header[5] == 0x07 && header[6] == 0x01 && header[7] == 0x00;
            if (!rar4 && !rar5)
                throw new InvalidDataException("RAR imzasi gecersiz. Dosya bozuk ya da yanlis formatta.");
        }

        private static void ValidateEntryPath(string targetFolder, string? entryKey)
        {
            if (string.IsNullOrWhiteSpace(entryKey))
                throw new InvalidDataException("Arsiv icinde gecersiz dosya yolu bulundu.");

            string normalizedTarget = Path.GetFullPath(targetFolder)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string dest = Path.GetFullPath(
                Path.Combine(targetFolder, entryKey.Replace('/', Path.DirectorySeparatorChar)));

            if (!dest.StartsWith(normalizedTarget, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Arsiv guvenli olmayan bir dosya yolu iceriyor: " + entryKey);
        }

        private static string ReasonText(UpdateReason r) => r switch
        {
            UpdateReason.NoLocalVersion => "İlk kurulum yapılıyor...",
            UpdateReason.VersionMismatch => "Yeni sürüm bulundu, güncelleniyor...",
            UpdateReason.MissingCriticalFiles => "Eksik dosyalar onarılıyor...",
            UpdateReason.MissingDirectories => "Eksik klasörler onarılıyor...",
            UpdateReason.HalfFinishedInstall => "Yarım kalan kurulum tamamlanıyor...",
            _ => "Hazırlanıyor..."
        };

        private static string BuildCacheBypassUrl(string url)
        {
            string sep = url.Contains('?') ? "&" : "?";
            string token = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + "_" + Guid.NewGuid().ToString("N");
            return url + sep + "rt_cache_bypass=" + Uri.EscapeDataString(token);
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) { File.SetAttributes(path, FileAttributes.Normal); File.Delete(path); } }
            catch { /* yut */ }
        }

        private static void SafeDeleteDirectory(string path)
        {
            try { if (Directory.Exists(path)) Directory.Delete(path, true); }
            catch (Exception ex) { Log.Warn("Silinemedi: " + path + " - " + ex.GetBaseException().Message); }
        }

        private static string Bytes(double b)
        {
            string[] u = { "B", "KB", "MB", "GB", "TB" };
            int i = 0;
            while (b >= 1024 && i < u.Length - 1) { b /= 1024; i++; }
            return $"{b:0.##} {u[i]}";
        }
    }
}
