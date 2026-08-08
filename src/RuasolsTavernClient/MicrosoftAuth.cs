using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace RuasolsTavernClient.Services
{
    /// <summary>
    /// Premium (Microsoft hesabi) girisi — device-code akisi.
    /// Zincir: Microsoft OAuth -> Xbox Live -> XSTS -> Minecraft services -> profil.
    /// ClientConfig.AzureClientId bos ise premium giris devre disidir (cracked etkilenmez).
    /// </summary>
    public sealed class MicrosoftAuth
    {
        public sealed record DeviceCodePrompt(string UserCode, string VerificationUrl, string Message);
        public sealed record MinecraftAccount(string Username, string Uuid, string AccessToken);

        private const string Scope = "XboxLive.signin offline_access";
        private static readonly HttpClient Http = new();

        public async Task<MinecraftAccount> LoginAsync(
            Action<DeviceCodePrompt> onPrompt, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(ClientConfig.AzureClientId) ||
                ClientConfig.AzureClientId.StartsWith("BURAYA", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "Premium giris icin Azure Client ID ayarlanmamis. README'deki adimlari izle.");
            }

            var (deviceCode, interval) = await RequestDeviceCodeAsync(onPrompt, ct).ConfigureAwait(false);
            string msAccessToken = await PollForTokenAsync(deviceCode, interval, ct).ConfigureAwait(false);

            var (xblToken, _) = await XblAuthAsync(msAccessToken, ct).ConfigureAwait(false);
            var (xstsToken, userHash) = await XstsAuthAsync(xblToken, ct).ConfigureAwait(false);
            string mcToken = await MinecraftLoginAsync(userHash, xstsToken, ct).ConfigureAwait(false);
            var account = await GetProfileAsync(mcToken, ct).ConfigureAwait(false);

            Log.Info("Premium giris basarili: " + account.Username);
            return account;
        }

        private static async Task<(string deviceCode, int interval)> RequestDeviceCodeAsync(
            Action<DeviceCodePrompt> onPrompt, CancellationToken ct)
        {
            var body = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = ClientConfig.AzureClientId,
                ["scope"] = Scope
            });

            using var resp = await Http.PostAsync(
                "https://login.microsoftonline.com/consumers/oauth2/v2.0/devicecode", body, ct)
                .ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            var root = doc.RootElement;

            string deviceCode = root.GetProperty("device_code").GetString()!;
            string userCode = root.GetProperty("user_code").GetString()!;
            string verifyUrl = root.GetProperty("verification_uri").GetString()!;
            string message = root.TryGetProperty("message", out var m) ? m.GetString()! : "";
            int interval = root.TryGetProperty("interval", out var iv) ? iv.GetInt32() : 5;

            onPrompt(new DeviceCodePrompt(userCode, verifyUrl, message));
            return (deviceCode, interval);
        }

        private static async Task<string> PollForTokenAsync(string deviceCode, int interval, CancellationToken ct)
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, interval)), ct).ConfigureAwait(false);

                var body = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
                    ["client_id"] = ClientConfig.AzureClientId,
                    ["device_code"] = deviceCode
                });

                using var resp = await Http.PostAsync(
                    "https://login.microsoftonline.com/consumers/oauth2/v2.0/token", body, ct)
                    .ConfigureAwait(false);

                string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (resp.IsSuccessStatusCode)
                    return root.GetProperty("access_token").GetString()!;

                string error = root.TryGetProperty("error", out var e) ? e.GetString()! : "unknown";
                switch (error)
                {
                    case "authorization_pending": continue;
                    case "slow_down": interval += 5; continue;
                    case "authorization_declined":
                        throw new OperationCanceledException("Giris tarayicida reddedildi.");
                    case "expired_token":
                        throw new TimeoutException("Giris kodu suresi doldu. Tekrar dene.");
                    default:
                        throw new InvalidOperationException("Microsoft giris hatasi: " + error);
                }
            }
        }

        private static async Task<(string token, string uhs)> XblAuthAsync(string msAccessToken, CancellationToken ct)
        {
            var payload = new
            {
                Properties = new
                {
                    AuthMethod = "RPS",
                    SiteName = "user.auth.xboxlive.com",
                    RpsTicket = "d=" + msAccessToken
                },
                RelyingParty = "http://auth.xboxlive.com",
                TokenType = "JWT"
            };

            using var resp = await Http.PostAsJsonAsync(
                "https://user.auth.xboxlive.com/user/authenticate", payload, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            string token = doc.RootElement.GetProperty("Token").GetString()!;
            string uhs = doc.RootElement.GetProperty("DisplayClaims")
                .GetProperty("xui")[0].GetProperty("uhs").GetString()!;
            return (token, uhs);
        }

        private static async Task<(string token, string uhs)> XstsAuthAsync(string xblToken, CancellationToken ct)
        {
            var payload = new
            {
                Properties = new { SandboxId = "RETAIL", UserTokens = new[] { xblToken } },
                RelyingParty = "rp://api.minecraftservices.com/",
                TokenType = "JWT"
            };

            using var resp = await Http.PostAsJsonAsync(
                "https://xsts.auth.xboxlive.com/xsts/authorize", payload, ct).ConfigureAwait(false);

            if (!resp.IsSuccessStatusCode)
            {
                string err = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                throw new InvalidOperationException(
                    "Xbox dogrulamasi basarisiz. Hesabin Xbox/Minecraft profili olmayabilir.\n" + err);
            }

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            string token = doc.RootElement.GetProperty("Token").GetString()!;
            string uhs = doc.RootElement.GetProperty("DisplayClaims")
                .GetProperty("xui")[0].GetProperty("uhs").GetString()!;
            return (token, uhs);
        }

        private static async Task<string> MinecraftLoginAsync(string userHash, string xstsToken, CancellationToken ct)
        {
            var payload = new { identityToken = $"XBL3.0 x={userHash};{xstsToken}" };

            using var resp = await Http.PostAsJsonAsync(
                "https://api.minecraftservices.com/authentication/login_with_xbox", payload, ct)
                .ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            return doc.RootElement.GetProperty("access_token").GetString()!;
        }

        private static async Task<MinecraftAccount> GetProfileAsync(string mcToken, CancellationToken ct)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get,
                "https://api.minecraftservices.com/minecraft/profile");
            request.Headers.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", mcToken);

            using var resp = await Http.SendAsync(request, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                throw new InvalidOperationException(
                    "Bu hesap Minecraft (Java Edition) sahibi degil ya da profil olusturulmamis.");

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            string id = doc.RootElement.GetProperty("id").GetString()!;
            string name = doc.RootElement.GetProperty("name").GetString()!;
            return new MinecraftAccount(name, id, mcToken);
        }
    }
}
