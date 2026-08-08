# Kaynak inceleme özeti

İlk yüklenen proje paketi üzerinde yapılan statik incelemede:

- Kaynak kod içine gömülü parola, private key, webhook veya client secret bulunmadı.
- Microsoft Azure Client ID bulundu; masaüstü OAuth uygulamalarında client ID gizli anahtar değildir.
- `bin/` ve `obj/` klasörleri kaynak paketinden çıkarıldı.
- Eski updater geçici klasöre EXE indiriyor ve gizli `cmd.exe` betiğiyle çalışan EXE'yi değiştiriyordu.
  Bu davranış hem yanlış pozitif riskini artırıyor hem de indirilen EXE'yi kriptografik olarak doğrulamıyordu.
  Public sürümde bu davranış kaldırıldı; güncelleme resmi indirme sayfasını açar.
- Modpack arşivi daha önce yalnız boyut ve RAR başlığıyla kontrol ediliyordu. SHA-256 doğrulaması eklendi.
- Yerel dosya karşılaştırmasında SHA-1 yerine SHA-256 kullanıldı.
- Sıkıştırılmış single-file yayın kapatıldı; sıkıştırılmış/packer benzeri EXE davranışını azaltır.

Bu inceleme statik kaynak incelemesidir; Windows üzerinde gerçek derleme, Defender taraması ve oyun açılış testi ayrıca yapılmalıdır.
