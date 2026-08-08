using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using RuasolsTavernClient.Services;

namespace RuasolsTavernClient
{
    public partial class MainWindow : Window
    {
        private Settings _settings = new();
        private MicrosoftAuth.MinecraftAccount? _premiumAccount;
        private MicrosoftAuth.DeviceCodePrompt? _lastPrompt;
        private bool _busy;
        private bool _loaded;

        private readonly IProgress<double> _pctSink;

        public MainWindow()
        {
            InitializeComponent();
            _pctSink = new Progress<double>(p => ProgressBar.Value = Math.Clamp(p, 0, 100));
            Loaded += MainWindow_Loaded;
        }

        private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            TryLoadLogo();

            _settings = SettingsService.Load();
            ApplySettingsToUi();
            _loaded = true;

            ShowPage(PageHome);
            VersionText.Text = "Modpack sürümü: " + (ReadLocalVersion() ?? "hazırlanmadı");

            // Açılışta hafif doğrulama (indirme yapmadan) — eksik varsa uyar.
            try
            {
                var result = CriticalFileValidator.Validate();
                if (!result.IsValid && Directory.Exists(ClientConfig.VersionProfileDir))
                    ShowMissing(result);
            }
            catch (Exception vex)
            {
                Log.Error("Açılış doğrulaması hatası.", vex);
            }

            // Açılış doğrulaması bittikten sonra launcher güncellemesini kontrol et.
            // Güvenlik için arka planda EXE indirilip çalıştırılmaz; resmi indirme
            // sayfası kullanıcının onayıyla tarayıcıda açılır.
            try
            {
                string? remoteVersion = await LauncherUpdater.CheckForUpdateAsync();
                if (!string.IsNullOrWhiteSpace(remoteVersion))
                {
                    var answer = MessageBox.Show(
                        $"Yeni launcher sürümü var (v{ClientConfig.LauncherVersion} → v{remoteVersion}).\n" +
                        "Resmi indirme sayfası açılsın mı?",
                        "Ruasol's Tavern", MessageBoxButton.YesNo, MessageBoxImage.Information);

                    if (answer == MessageBoxResult.Yes)
                    {
                        OpenUrl(ClientConfig.LauncherDownloadPageUrl);
                        SetStatus("Yeni launcher sürümü tarayıcıda açıldı.");
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn("Launcher güncelleme kontrolü atlandı: " + ex.GetBaseException().Message);
            }
        }

        // Logo varsa göster, yoksa fallback (⚔) ile devam et — crash yok.
        private void TryLoadLogo()
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = new Uri("pack://application:,,,/minecraft_title.png", UriKind.Absolute);
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.EndInit();

                LogoImage.Source = bmp;
                LogoImage.Visibility = Visibility.Visible;
                LogoFallback.Visibility = Visibility.Collapsed;
            }
            catch (Exception ex)
            {
                Log.Warn("Logo yüklenemedi, fallback gösteriliyor: " + ex.GetBaseException().Message);
            }
        }

        // ================= NAV =================

        private void ShowPage(UIElement page)
        {
            PageHome.Visibility = Visibility.Collapsed;
            PageSettings.Visibility = Visibility.Collapsed;
            PageRepair.Visibility = Visibility.Collapsed;
            PageLogs.Visibility = Visibility.Collapsed;
            page.Visibility = Visibility.Visible;
        }

        private void NavHome_Click(object sender, RoutedEventArgs e) => ShowPage(PageHome);
        private void NavSettings_Click(object sender, RoutedEventArgs e) => ShowPage(PageSettings);
        private void NavRepair_Click(object sender, RoutedEventArgs e) => ShowPage(PageRepair);

        private void NavLogs_Click(object sender, RoutedEventArgs e)
        {
            ShowPage(PageLogs);
            LoadLogIntoView();
        }

        // ================= ANA SAYFA: OYNA =================

        private async void PlayButton_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;

            string nick = NickBox.Text.Trim();
            bool premium = _premiumAccount is not null;
            if (!premium && string.IsNullOrWhiteSpace(nick))
            {
                MessageBox.Show("Diyar kapısını açmak için önce bir oyuncu adı yaz.",
                    "Ruasol's Tavern", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // Ayarlar ekranında seçilen RAM/Java/çözünürlük değerleri kaydedilmemiş olsa bile
            // OYNA'ya basınca güncel UI değerlerini launch'a yansıt.
            ApplySettingsControlsToModel();
            SettingsService.Save(_settings);

            SetBusy(true);
            MissingPanel.Visibility = Visibility.Collapsed;

            try
            {
                var updater = new ModpackUpdater(new Progress<ModpackUpdater.Progress>(OnUpdaterProgress));
                await updater.EnsureReadyAsync();

                var launcher = new GameLauncher(new Progress<GameLauncher.Progress>(OnLauncherProgress));
                Process process = premium
                    ? await launcher.LaunchPremiumAsync(_premiumAccount!, _settings)
                    : await launcher.LaunchOfflineAsync(nick, _settings);

                _settings.LastNick = premium ? _premiumAccount!.Username : nick;
                SettingsService.Save(_settings);

                VersionText.Text = "Modpack sürümü: " + (ReadLocalVersion() ?? "-");
                SetStatus("Diyar kapısı açıldı. Oyun başlatılıyor.");
                ProgressBar.Value = 100;

                if (_settings.HideLauncherOnGameStart)
                {
                    // Launcher'i tamamen gizle (gorev cubugundan da kalkar).
                    Hide();

                    // Oyun kapaninca launcher'i geri getir.
                    try
                    {
                        process.EnableRaisingEvents = true;
                        process.Exited += (_, _) => Dispatcher.Invoke(() =>
                        {
                            Show();
                            WindowState = WindowState.Normal;
                            Activate();
                        });
                    }
                    catch (Exception hookEx)
                    {
                        Log.Warn("Oyun kapanis olayi baglanamadi: " + hookEx.GetBaseException().Message);
                    }
                }
            }
            catch (LauncherValidationException vex)
            {
                ShowMissing(vex.ValidationResult);
                SetStatus("Kurulum bütünlüğü sağlanamadı. Onarım masası gerekli.");
            }
            catch (OperationCanceledException)
            {
                SetStatus("Başlatma akışı iptal edildi.");
            }
            catch (Exception ex)
            {
                Log.Error("OYNA sırasında hata.", ex);
                SetStatus("Başlatma engellendi: " + ex.GetBaseException().Message);
                MessageBox.Show(ex.GetBaseException().Message + "\n\nLog: " + Log.FilePath,
                    "Ruasol's Tavern - Hata", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                SetBusy(false);
            }
        }

        private void ShowMissing(CriticalFileValidator.Result result)
        {
            MissingList.Text = result.HumanReadableMessage;
            MissingPanel.Visibility = Visibility.Visible;
            NavHome.IsChecked = true;
            ShowPage(PageHome);
        }

        private async void RepairFromHomeButton_Click(object sender, RoutedEventArgs e)
            => await RunRepairAsync();

        // ================= PREMIUM =================

        private async void PremiumButton_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;

            SetBusy(true);
            SetStatus("Microsoft kimliği doğrulaması başlatılıyor...");
            try
            {
                var auth = new MicrosoftAuth();
                using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(10));

                var account = await auth.LoginAsync(prompt => Dispatcher.Invoke(() =>
                {
                    _lastPrompt = prompt;
                    DeviceVerifyText.Text = prompt.VerificationUrl;
                    DeviceCodeText.Text = prompt.UserCode;
                    DeviceCodePanel.Visibility = Visibility.Visible;
                    SetStatus("Tarayıcıda verilen kodu onayla; kimlik doğrulaması burada tamamlanacak.");
                    TryCopyAndOpen(prompt);
                }), cts.Token);

                _premiumAccount = account;
                NickBox.Text = account.Username;
                NickBox.IsEnabled = false;
                AccountStatusText.Text = "Microsoft hesabı bağlandı: " + account.Username;
                DeviceCodePanel.Visibility = Visibility.Collapsed;
                SetStatus("Microsoft kimliği doğrulandı. Diyar kapısı hazır.");
            }
            catch (OperationCanceledException)
            {
                SetStatus("Microsoft doğrulaması iptal edildi veya zaman aşımına uğradı.");
                DeviceCodePanel.Visibility = Visibility.Collapsed;
            }
            catch (Exception ex)
            {
                Log.Error("Premium giriş hatası.", ex);
                SetStatus("Microsoft doğrulaması tamamlanamadı: " + ex.GetBaseException().Message);
                MessageBox.Show(ex.GetBaseException().Message, "Microsoft Hesabı",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                DeviceCodePanel.Visibility = Visibility.Collapsed;
            }
            finally
            {
                SetBusy(false);
            }
        }

        private void CopyCodeButton_Click(object sender, RoutedEventArgs e)
        {
            if (_lastPrompt is not null) TryCopyAndOpen(_lastPrompt);
        }

        private void TryCopyAndOpen(MicrosoftAuth.DeviceCodePrompt prompt)
        {
            try { Clipboard.SetText(prompt.UserCode); } catch { /* yut */ }
            OpenUrl(prompt.VerificationUrl);
        }

        // ================= AYARLAR =================

        private void ApplySettingsToUi()
        {
            NickBox.Text = _settings.LastNick;
            MinRamBox.Text = _settings.MinRamMb.ToString();
            MaxRamBox.Text = _settings.MaxRamMb.ToString();
            JavaPathBox.Text = _settings.JavaPath;
            ResWidthBox.Text = _settings.ResolutionWidth.ToString();
            ResHeightBox.Text = _settings.ResolutionHeight.ToString();
            FullscreenCheck.IsChecked = _settings.Fullscreen;
            HideLauncherCheck.IsChecked = _settings.HideLauncherOnGameStart;
            DebugCheck.IsChecked = _settings.DebugMode;

            RamPresetCombo.SelectedIndex = _settings.MaxRamMb switch
            {
                8192 => 0,
                10240 => 1,
                12288 => 2,
                _ => 3
            };
            UpdateRamBoxesEnabled();
        }

        private void RamPresetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_loaded) return;

            switch (RamPresetCombo.SelectedIndex)
            {
                case 0: MinRamBox.Text = "8192"; MaxRamBox.Text = "8192"; break;
                case 1: MinRamBox.Text = "10240"; MaxRamBox.Text = "10240"; break;
                case 2: MinRamBox.Text = "12288"; MaxRamBox.Text = "12288"; break;
            }
            UpdateRamBoxesEnabled();
        }

        private void UpdateRamBoxesEnabled()
        {
            bool custom = RamPresetCombo.SelectedIndex == 3;
            MinRamBox.IsEnabled = custom;
            MaxRamBox.IsEnabled = custom;
        }

        private void BrowseJava_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "javaw.exe seç",
                Filter = "Java (javaw.exe;java.exe)|javaw.exe;java.exe|Tüm dosyalar (*.*)|*.*"
            };
            if (dlg.ShowDialog() == true)
                JavaPathBox.Text = dlg.FileName;
        }

        private void ClearJava_Click(object sender, RoutedEventArgs e) => JavaPathBox.Text = "";

        private void ApplySettingsControlsToModel()
        {
            _settings.MinRamMb = ParseInt(MinRamBox.Text, _settings.MinRamMb);
            _settings.MaxRamMb = ParseInt(MaxRamBox.Text, _settings.MaxRamMb);
            _settings.JavaPath = JavaPathBox.Text.Trim();
            _settings.ResolutionWidth = ParseInt(ResWidthBox.Text, _settings.ResolutionWidth);
            _settings.ResolutionHeight = ParseInt(ResHeightBox.Text, _settings.ResolutionHeight);
            _settings.Fullscreen = FullscreenCheck.IsChecked == true;
            _settings.HideLauncherOnGameStart = HideLauncherCheck.IsChecked == true;
            _settings.DebugMode = DebugCheck.IsChecked == true;
            _settings.Normalize();
        }

        private void SaveSettings_Click(object sender, RoutedEventArgs e)
        {
            ApplySettingsControlsToModel();
            SettingsService.Save(_settings);
            ApplySettingsToUi(); // normalize edilmiş değerleri geri yansıt
            SettingsSavedText.Text = "Ayarlar kaydedildi. (Başlangıç " + _settings.MinRamMb +
                                     " MB / Max " + _settings.MaxRamMb + " MB)";
        }

        private void ResetSettings_Click(object sender, RoutedEventArgs e)
        {
            var def = new Settings { MinRamMb = 10240, MaxRamMb = 10240 };
            MinRamBox.Text = def.MinRamMb.ToString();
            MaxRamBox.Text = def.MaxRamMb.ToString();
            JavaPathBox.Text = def.JavaPath;
            ResWidthBox.Text = def.ResolutionWidth.ToString();
            ResHeightBox.Text = def.ResolutionHeight.ToString();
            FullscreenCheck.IsChecked = def.Fullscreen;
            HideLauncherCheck.IsChecked = def.HideLauncherOnGameStart;
            DebugCheck.IsChecked = def.DebugMode;
            RamPresetCombo.SelectedIndex = 1; // 10 GB (Önerilen)
            UpdateRamBoxesEnabled();
            SettingsSavedText.Text = "Varsayılan değerler hazırlandı. Kalıcı yapmak için Ayarları Kaydet.";
        }

        // ================= ONARIM =================

        private void CheckFiles_Click(object sender, RoutedEventArgs e)
        {
            var result = CriticalFileValidator.Validate();
            RepairOutput.Text = result.HumanReadableMessage;
            if (!result.IsValid) ShowMissing(result);
        }

        private async void Repair_Click(object sender, RoutedEventArgs e) => await RunRepairAsync();

        private async Task RunRepairAsync()
        {
            if (_busy) return;
            SetBusy(true);
            MissingPanel.Visibility = Visibility.Collapsed;
            RepairOutput.Text = "Onarım masası çalışıyor. Modpack bütünlüğü yeniden hazırlanıyor...";
            try
            {
                var updater = new ModpackUpdater(new Progress<ModpackUpdater.Progress>(OnUpdaterProgress));
                await updater.RepairAsync();
                RepairOutput.Text = "Onarım tamamlandı. Kurulum bütünlüğü doğrulandı.";
                VersionText.Text = "Modpack sürümü: " + (ReadLocalVersion() ?? "-");
            }
            catch (LauncherValidationException vex)
            {
                RepairOutput.Text = "Onarım sonrası hâlâ eksik dosya algılandı:\n\n" + vex.ValidationResult.HumanReadableMessage;
                ShowMissing(vex.ValidationResult);
            }
            catch (Exception ex)
            {
                Log.Error("Onarım hatası.", ex);
                RepairOutput.Text = "Onarım tamamlanamadı: " + ex.GetBaseException().Message;
            }
            finally
            {
                SetBusy(false);
            }
        }

        private async void CleanInstall_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;

            var confirm = MessageBox.Show(
                "Tüm modpack dosyaları silinip sıfırdan indirilecek. Devam edilsin mi?",
                "Tam Sıfır Kurulum", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes) return;

            SetBusy(true);
            MissingPanel.Visibility = Visibility.Collapsed;
            RepairOutput.Text = "Temiz kurulum başlatıldı. Eski istemci dosyaları yeniden hazırlanıyor...";
            try
            {
                var updater = new ModpackUpdater(new Progress<ModpackUpdater.Progress>(OnUpdaterProgress));
                await updater.FullCleanInstallAsync();
                RepairOutput.Text = "Temiz kurulum tamamlandı ve doğrulandı.";
                VersionText.Text = "Modpack sürümü: " + (ReadLocalVersion() ?? "-");
            }
            catch (LauncherValidationException vex)
            {
                RepairOutput.Text = "Temiz kurulum sonrası hâlâ eksik dosya algılandı:\n\n" + vex.ValidationResult.HumanReadableMessage;
                ShowMissing(vex.ValidationResult);
            }
            catch (Exception ex)
            {
                Log.Error("Sıfır kurulum hatası.", ex);
                RepairOutput.Text = "Temiz kurulum tamamlanamadı: " + ex.GetBaseException().Message;
            }
            finally
            {
                SetBusy(false);
            }
        }

        private void OpenInstallFolder_Click(object sender, RoutedEventArgs e)
        {
            Directory.CreateDirectory(ClientConfig.GameRoot);
            OpenFolder(ClientConfig.GameRoot);
        }

        private void OpenLogFolder_Click(object sender, RoutedEventArgs e)
        {
            Directory.CreateDirectory(ClientConfig.AppDataDir);
            OpenFolder(ClientConfig.AppDataDir);
        }

        private void OpenCrashReports_Click(object sender, RoutedEventArgs e)
        {
            Directory.CreateDirectory(ClientConfig.CrashReportsDir);
            OpenFolder(ClientConfig.CrashReportsDir);
        }

        // ================= LOGLAR =================

        private void LoadLogIntoView()
        {
            try
            {
                if (File.Exists(Log.FilePath))
                {
                    using var fs = new FileStream(Log.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    using var sr = new StreamReader(fs);
                    LogTextBox.Text = sr.ReadToEnd();
                }
                else
                {
                    LogTextBox.Text = "Henüz log yok.";
                }
                LogTextBox.ScrollToEnd();
            }
            catch (Exception ex)
            {
                LogTextBox.Text = "Log okunamadı: " + ex.GetBaseException().Message;
            }
        }

        private void RefreshLog_Click(object sender, RoutedEventArgs e) => LoadLogIntoView();

        private void OpenLatestLog_Click(object sender, RoutedEventArgs e)
        {
            if (File.Exists(ClientConfig.LatestLogPath))
                OpenPath(ClientConfig.LatestLogPath);
            else
                MessageBox.Show("latest.log bulunamadı (oyun henüz bir kez çalışmamış olabilir).",
                    "Loglar", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void CopyLog_Click(object sender, RoutedEventArgs e)
        {
            try { Clipboard.SetText(LogTextBox.Text ?? ""); SetStatus("Kayıt defteri panoya kopyalandı."); }
            catch (Exception ex) { Log.Error("Log kopyalanamadı.", ex); }
        }

        // ================= Yardımcılar =================

        private void OnUpdaterProgress(ModpackUpdater.Progress p) { _pctSink.Report(p.Percent); SetStatus(p.Status); }
        private void OnLauncherProgress(GameLauncher.Progress p) { _pctSink.Report(p.Percent); SetStatus(p.Status); }

        private void SetBusy(bool busy)
        {
            _busy = busy;
            PlayButton.IsEnabled = !busy;
            PremiumButton.IsEnabled = !busy;
            System.Windows.Input.Mouse.OverrideCursor =
                busy ? System.Windows.Input.Cursors.AppStarting : null;
        }

        private void SetStatus(string text) => StatusText.Text = text;

        private static int ParseInt(string s, int fallback)
            => int.TryParse(s?.Trim(), out int v) ? v : fallback;

        private static string? ReadLocalVersion()
        {
            try
            {
                if (!File.Exists(ClientConfig.ManifestPath)) return null;
                string c = File.ReadAllText(ClientConfig.ManifestPath).Trim();
                int eq = c.IndexOf('=');
                return eq >= 0 ? c[(eq + 1)..].Trim() : c;
            }
            catch { return null; }
        }

        private static void OpenFolder(string path) => OpenPath(path);

        private static void OpenPath(string path)
        {
            try { Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true }); }
            catch (Exception ex) { Log.Error("Açılamadı: " + path, ex); }
        }

        private static void OpenUrl(string url)
        {
            try { Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true }); }
            catch (Exception ex) { Log.Error("Bağlantı açılamadı: " + url, ex); }
        }
    }
}
