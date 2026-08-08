using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace RuasolsTavernClient.Services
{
    /// <summary>
    /// Oyun baslamadan once, oyunun acilip hemen kapanmasina yol acan kritik
    /// dosya/klasorlerin var olup olmadigini kontrol eder. Tum yollar
    /// ClientConfig.GameRoot'a goredir ve surum sabitlerinden turetilir.
    /// </summary>
    public static class CriticalFileValidator
    {
        public sealed class Result
        {
            public bool IsValid => MissingFiles.Count == 0 && MissingDirectories.Count == 0;
            public List<string> MissingFiles { get; } = new();
            public List<string> MissingDirectories { get; } = new();

            public string HumanReadableMessage
            {
                get
                {
                    if (IsValid)
                        return "Kurulum eksiksiz görünüyor.";

                    var sb = new StringBuilder();
                    sb.AppendLine("Kurulum eksik. Onarım gerekiyor.");

                    if (MissingDirectories.Count > 0)
                    {
                        sb.AppendLine();
                        sb.AppendLine("Eksik klasörler:");
                        foreach (var d in MissingDirectories)
                            sb.AppendLine("  • " + d);
                    }

                    if (MissingFiles.Count > 0)
                    {
                        sb.AppendLine();
                        sb.AppendLine("Eksik dosyalar:");
                        foreach (var f in MissingFiles)
                            sb.AppendLine("  • " + f);
                    }

                    return sb.ToString().TrimEnd();
                }
            }
        }

        // Kontrol edilecek klasorler (GameRoot'a gore)
        private static readonly string[] RequiredDirectories =
        {
            "mods",
            "config",
            "libraries",
            "versions"
        };

        /// <summary>Kontrol edilecek kritik dosyalar (GameRoot'a gore).</summary>
        private static IEnumerable<string> RequiredFiles()
        {
            string profile = ClientConfig.VersionProfileName;
            string forge = $"{ClientConfig.McVersion}-{ClientConfig.ForgeVersion}"; // 1.16.5-36.2.39
            string stamp = ClientConfig.McClientStamp;                              // 1.16.5-20210115.111550

            yield return Path.Combine("versions", profile, profile + ".json");

            // Forge jar'lari
            yield return Path.Combine("libraries", "net", "minecraftforge", "forge", forge, $"forge-{forge}-client.jar");
            yield return Path.Combine("libraries", "net", "minecraftforge", "forge", forge, $"forge-{forge}.jar");
            yield return Path.Combine("libraries", "net", "minecraftforge", "forge", forge, $"forge-{forge}-universal.jar");

            // Mojang client artifact'lari
            yield return Path.Combine("libraries", "net", "minecraft", "client", stamp, $"client-{stamp}-extra.jar");
            yield return Path.Combine("libraries", "net", "minecraft", "client", stamp, $"client-{stamp}-slim.jar");
            yield return Path.Combine("libraries", "net", "minecraft", "client", stamp, $"client-{stamp}-srg.jar");

            // Forge'un ihtiyac duydugu ek kutuphane (NoClassDefFoundError: net/jodah/typetools)
            yield return Path.Combine("libraries", "net", "jodah", "typetools", "0.8.3", "typetools-0.8.3.jar");
        }

        public static Result Validate()
        {
            var result = new Result();
            string root = ClientConfig.GameRoot;

            foreach (var rel in RequiredDirectories)
            {
                string full = Path.Combine(root, rel);
                if (!Directory.Exists(full))
                    result.MissingDirectories.Add(rel);
            }

            foreach (var rel in RequiredFiles())
            {
                string full = Path.Combine(root, rel);
                // Dosya var ama 0 byte ise yarim indirilmis kabul et.
                bool ok = File.Exists(full) && new FileInfo(full).Length > 0;
                if (!ok)
                    result.MissingFiles.Add(rel.Replace('\\', '/'));
            }

            Log.Info($"Dogrulama: gecerli={result.IsValid}, " +
                     $"eksikDosya={result.MissingFiles.Count}, eksikKlasor={result.MissingDirectories.Count}");

            if (!result.IsValid && result.MissingFiles.Count > 0)
                Log.Warn("Eksik dosyalar: " + string.Join(", ", result.MissingFiles.Take(12)));

            return result;
        }
    }

    /// <summary>
    /// Kritik dosyalar eksikken oyun baslatilmaya calisildiginda firlatilir;
    /// UI eksik listeyi bu istisnadan okur.
    /// </summary>
    public sealed class LauncherValidationException : Exception
    {
        public CriticalFileValidator.Result ValidationResult { get; }

        public LauncherValidationException(CriticalFileValidator.Result result)
            : base("Kurulum eksik. Onarım gerekiyor.")
        {
            ValidationResult = result;
        }
    }
}
