# GitHub ve SignPath kurulumu — adım adım

## A. GitHub'a ilk yükleme

1. GitHub hesabında iki aşamalı doğrulamayı aç.
2. GitHub'da **New repository** seç.
3. Repository adı: `RuasolsTavernLauncher`
4. Görünürlük: **Public**
5. README, `.gitignore` veya lisans ekleme; bu pakette hazırlar.
6. **Create repository** seç.
7. GitHub Desktop kur ve hesabınla giriş yap.
8. **File → Add local repository** seçip bu klasörü göster.
9. Bulamazsa **create a repository here** seçeneğini kullanma; klasördeki dosyaları
   GitHub'ın boş repository'sine sürükleyerek web arayüzünden de yükleyebilirsin.
10. İlk commit mesajı: `Initial public launcher source`
11. **Publish repository / Push origin** seç.
12. GitHub'da **Actions** sekmesini aç. `Build unsigned launcher` işinin yeşil olması gerekir.
13. İşin içine girip `RuasolsTavernLauncher-unsigned-win-x64` artifact'ını indir ve test et.

## B. İlk public release

SignPath başvurusundan önce launcher'ın imzasız biçimde yayımlanmış olması gerekir.

1. GitHub repository sayfasında sağdaki **Releases → Create a new release** seç.
2. Tag: `v6.0.0`
3. Release title: `Ruasol's Tavern Launcher 6.0.0`
4. Actions artifact'ından çıkan `RuasolsTavern.exe` ve `.sha256` dosyasını ekle.
5. Açıklamada bunun henüz imzasız ilk açık kaynak sürüm olduğunu açıkça yaz.
6. **Publish release** seç.
7. Web sitendeki indirme sayfasına repository ve release bağlantısını ekle.

## C. SignPath Foundation başvurusu

Başvuruda şu bilgiler kullanılabilir:

- Project name: `Ruasol's Tavern Launcher`
- Repository: public GitHub repository adresi
- Homepage/download page: resmi Ruasol's Tavern indirme sayfası
- License: `GNU GPL v3.0`
- Build system: `GitHub Actions, windows-latest, GitHub-hosted runner`
- Artifact: `RuasolsTavern.exe`
- Purpose: `Open-source launcher for installing, repairing and starting the Ruasol's Tavern Minecraft client.`

Başvurudan önce:

- `CODE_SIGNING_POLICY.md` içindeki rol bağlantılarını gerçek GitHub profilinle değiştir.
- README ve indirme sayfasında **Code signing policy** bağlantısı bulunsun.
- Repository en az bir çalışan public release içersin.
- GitHub ve SignPath hesaplarında iki aşamalı doğrulama açık olsun.
- Kullanıcı verisi davranışı `PRIVACY.md` içinde güncel olsun.

## D. Kabulden sonra workflow'a eklenecek blok

SignPath sana `organization-id`, `project-slug`, `signing-policy-slug` ve API token verir.
API token GitHub'da **Settings → Secrets and variables → Actions → New repository secret**
altında `SIGNPATH_API_TOKEN` adıyla eklenir; kaynak koda yazılmaz.

`build.yml` içindeki upload adımından sonra SignPath'ın sana verdiği değerlerle şu blok eklenir:

```yaml
- name: Submit SignPath signing request
  uses: signpath/github-action-submit-signing-request@v2
  with:
    api-token: '${{ secrets.SIGNPATH_API_TOKEN }}'
    organization-id: '<organization id>'
    project-slug: '<project slug>'
    signing-policy-slug: '<signing policy slug>'
    github-artifact-id: '${{ steps.upload-unsigned-artifact.outputs.artifact-id }}'
    wait-for-completion: true
    output-artifact-directory: artifacts/signed
```

SignPath panelindeki artifact configuration'a göre `artifact-configuration-slug` alanı da
istenebilir. Bu değerleri başvuru kabul edilmeden tahmin ederek doldurma.
