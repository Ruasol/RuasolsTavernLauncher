using System;
using System.Net.Http;
using System.Linq;
using System.Threading.Tasks;

namespace RuasolsTavernClient.Services
{
    /// <summary>
    /// Checks whether a newer launcher version exists.
    ///
    /// Security note: this class deliberately does not download an EXE to a
    /// temporary folder or replace the running process. Silent self-replacement
    /// is a common false-positive trigger and executing an unverified update is
    /// unsafe. The UI sends the user to the official download page instead.
    /// </summary>
    public static class LauncherUpdater
    {
        /// <summary>
        /// Returns the newer remote version, or null when no update is available.
        /// Network failures do not prevent the launcher from opening.
        /// </summary>
        public static async Task<string?> CheckForUpdateAsync()
        {
            try
            {
                string? remote = await FetchRemoteVersionAsync().ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(remote))
                    return null;

                remote = remote.Trim();
                return IsNewer(remote, ClientConfig.LauncherVersion) ? remote : null;
            }
            catch (Exception ex)
            {
                Log.Warn("Launcher guncelleme kontrolu atlandi: " + ex.GetBaseException().Message);
                return null;
            }
        }

        private static async Task<string?> FetchRemoteVersionAsync()
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            http.DefaultRequestHeaders.CacheControl =
                new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true, NoStore = true };

            using var response = await http.GetAsync(ClientConfig.LauncherVersionUrl)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return null;

            return (await response.Content.ReadAsStringAsync().ConfigureAwait(false)).Trim();
        }

        /// <summary>Numeric comparison: 7.0 > 6.0 and 1.2.10 > 1.2.9.</summary>
        private static bool IsNewer(string remote, string local)
        {
            try
            {
                int[] r = ParseParts(remote);
                int[] l = ParseParts(local);
                int n = Math.Max(r.Length, l.Length);

                for (int i = 0; i < n; i++)
                {
                    int rv = i < r.Length ? r[i] : 0;
                    int lv = i < l.Length ? l[i] : 0;
                    if (rv != lv) return rv > lv;
                }

                return false;
            }
            catch
            {
                return string.Compare(remote, local, StringComparison.OrdinalIgnoreCase) > 0;
            }
        }

        private static int[] ParseParts(string version)
        {
            string[] raw = version.Split('.', StringSplitOptions.RemoveEmptyEntries);
            var parts = new int[raw.Length];

            for (int i = 0; i < raw.Length; i++)
            {
                string digits = new(raw[i].Where(char.IsDigit).ToArray());
                parts[i] = string.IsNullOrEmpty(digits) ? 0 : int.Parse(digits);
            }

            return parts;
        }
    }
}
