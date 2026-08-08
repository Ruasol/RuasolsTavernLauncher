# Sürüm yayımlama kontrol listesi

1. `ClientConfig.LauncherVersion` değerini güncelle.
2. `.csproj` içindeki `Version`, `AssemblyVersion` ve `FileVersion` değerlerini aynı sürüme getir.
3. `CHANGELOG.md` dosyasını güncelle.
4. Modpack değiştiyse yeni RAR oluştur.
5. `tools/New-ModpackHash.ps1` ile yeni `.sha256` üret.
6. RAR ve `.sha256` dosyasını sunucuya birlikte yükle.
7. `surum.txt` ve `launcher_surum.txt` değerlerini yalnız dosyalar tamamen yüklendikten sonra güncelle.
8. GitHub Actions build'inin yeşil olduğunu doğrula.
9. Artifact içindeki EXE'nin SHA-256 dosyasını doğrula.
10. İmzalama etkinse SignPath sonucunda dijital imzanın `Valid` olduğunu kontrol et.
11. Temiz bir Windows kullanıcı hesabında indir, kur/aç, modpack indir, onar ve oyunu başlat testlerini yap.
12. Yalnız GitHub Actions/SignPath çıktısını resmi indirme sayfasında yayımla.

Kaynak pakete asla `bin/`, `obj/`, kullanıcı verileri, loglar, tokenlar veya sertifika anahtarları ekleme.
