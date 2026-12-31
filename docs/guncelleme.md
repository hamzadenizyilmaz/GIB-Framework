# Güncelleme kılavuzu

Sunucu, yeni sürümü [GitHub Releases](https://github.com/hamzadenizyilmaz/GIB-Framework/releases) üzerinden denetler. Paket hem program dosyalarını hem veritabanı betiğini içerir; ikisi aynı işlemde güncellenir. Paketi indirip doğrulamak ve kurmak platform yöneticisinin işidir. Yönetici isterse doğrulanmış yamaları bakım penceresinde otomatik kurdurabilir.

Bu özellik ilk kez **elle dağıtımla** gelir. Güncelleyicisi olmayan eski kurulumlar kendiliğinden güncellenmez.

## Parçalar

| Parça | Görevi |
|---|---|
| Sunucu | Yayını denetler, paketi indirip doğrular, kurulum isteğini yazar. Kendi dosyalarını değiştirmez. |
| `GIBFramework.exe updater` | Aynı uygulamanın web kökü dışındaki kopyasıdır ve ayrı hesapla çalışır; çalışan web süreci kendi dosyalarını değiştiremez. Paketi kendi anahtarlarıyla yeniden doğrular, dosyaları değiştirir, sonucu denetler, gerekirse geri alır. |
| Ortak dizin (`gibframework-updates`) | İstek, işlem kaydı, paket ve yedekler. Web kökünün yanındadır, içinde olamaz. |

## Kurulum biçimleri

**Ayarlar › Sistem ayarları › Güncelleme** bölümünden seçilir.

| Seçenek | Davranış |
|---|---|
| Kapalı | GitHub denetlenmez. |
| Yalnız bildir | Yeni sürüm gösterilir, panelden indirilmez. |
| Onayla kur (varsayılan) | Yönetici indirir, doğrular ve şifresiyle onaylar. |
| Yamaları otomatik kur | Aynı ana ve alt sürümdeki yamalar (7.5.7 → 7.5.8) bakım penceresinde kurulur. Veritabanını değiştiren sürüm yine yönetici onayı bekler. |

Kararlı kanal yalnız GitHub'da son kararlı yayın olarak işaretlenen sürümü görür. "Pre-release" işaretli yayınlar için **Kanal** ayarını “Ön sürümler dahil” yapın.

## Yardımcı uygulamayı kurma

1. Yönetici olmayan ayrı bir yerel Windows hesabı açın (ör. `gib-updater`) ve hesaba “Toplu iş olarak oturum aç” hakkı verin.
2. Sunucu paketini (`GIBFramework-v…-win-x64.zip`) geçici bir dizine açın, `Install-GibUpdater.ps1` dosyasını paketteki `Scripts` klasöründen alın.
3. Yükseltilmiş PowerShell'de çalıştırın:

   ```powershell
   .\Install-GibUpdater.ps1 -PackageRoot 'C:\gecici\GIBFramework-v7.5.7-win-x64' -SiteRoot 'C:\inetpub\vhosts\example.com\httpdocs' -HealthUrl 'https://panel.example.com' -AppPoolAccount 'IIS AppPool\panel' -TaskAccount 'SUNUCU\gib-updater'
   ```

Betik program dosyalarını `Program Files` altına kopyalar (panel ve ayar dosyaları hariç), dizin yetkilerini sınırlar ve dakikada bir çalışan görevi oluşturur. Sonda kurulum yetkisi, veritabanı yetkisi ve sağlık denetimi `tamam` görünmelidir. Aynı denetimi sonra da yapabilirsiniz:

```powershell
& 'C:\Program Files\GIB Framework Updater\GIBFramework.exe' updater check
```

`/health/ready` 200 dönmüyorsa kurulum başlamaz. Önce panelin gösterdiği hazırlık sorununu giderin.

### Ayarlar

Sunucuda (`appsettings.json` veya ortam değişkeni):

```json
{
  "Updates": {
    "Enabled": true,
    "WorkRoot": "",
    "TrustedKeys": [{ "KeyId": "gib-2027", "PublicKeyPem": "-----BEGIN PUBLIC KEY-----\n…\n-----END PUBLIC KEY-----" }]
  }
}
```

`WorkRoot` boşsa web kökünün yanındaki `gibframework-updates` dizini kullanılır. Yardımcı uygulamanın ayarı `updater.json` dosyasındadır; örneği `GIBFramework/Services/Updates/Installer/updater.example.json`. İki tarafın `WorkRoot` değeri aynı dizini göstermelidir. `preserve` listesine, paketin üzerine yazmasını istemediğiniz ek yolları ekleyin.

### Veritabanı yetkisi

Güncelleme için ayrı bir SQL hesabı açın, hesaba bu veritabanında `db_owner` rolünü verin ve bağlantısını `updater.json` içindeki `databaseConnection` alanına yazın. Dosyayı yalnız yöneticiler ve görev hesabı okuyabilir.

**Sitenin kendi hesabına `db_owner` vermeyin.** Bu yetki, firmaları ayıran satır güvenliğini ve denetim izini koruyan tetikleyicileri kapatabilir. Site hesabı için [sınırlı rolü](../install.md#uygulama-hesabının-yetkisi) kullanın.

- `databaseConnection` boşsa yardımcı uygulama, sitenin `ConnectionStrings:GibFramework` bağlantısını `appsettings.json`, `appsettings.Production.json` ve `web.config` ortam değişkenlerinden okur. Sınırlı hesap şemayı değiştiremeyeceği için kurulum bu durumda başlamaz.
- Yedek, SQL Server'ın varsayılan yedek dizinine `GIBFramework-<sürüm>-<işlem>.bak` adıyla yazılır. Başka bir dizin için `databaseBackupDirectory` kullanın; dizine SQL Server hizmet hesabı yazabilmelidir. Yedekler kendiliğinden silinmez.

### Plesk

Barındırma sağlayıcınız ayrı görev hesabına veya web kökünün yanındaki dizine izin vermiyorsa yardımcı uygulamayı kurmayın. Panel yeni sürümü bildirmeyi ve paketi doğrulamayı sürdürür, kurulum düğmeleri kapalı kalır. Bu durumda [elle dağıtımı](#elle-dağıtım) kullanın.

## Kurulum sırasında ne olur

1. Sürüm, uygulamanın hazır olduğu, disk alanı, imza, şema ve veritabanı yetkisi denetlenir.
2. Yeni yazma işlemleri `503 MAINTENANCE_MODE` ile durur. Başlamış fatura gönderimi, SMS onayı, imza, e-Arşiv raporu, kuyruk ve yedekleme tamamlanır. Süre dolarsa hiçbir dosya değişmeden **ertelenir**.
3. `app_offline.htm` ile uygulama kapatılır.
4. Paketteki `database/GIBFramework-Update.sql` kurulu betikten farklıysa veritabanı yedeklenir, betik çalıştırılır ve yeni şema sürümü doğrulanır. Betik aynıysa bu adım atlanır.
5. Eski program dosyaları yedeğe taşınır, yenileri kopyalanır.
6. Uygulama açılır; `/health`, `/health/ready` ve çalışan sunucu ile panel sürümü doğrulanır.
7. Doğrulama başarısızsa önceki sürüm geri yüklenir ve yeniden doğrulanır. Açılmayan paket otomatik olarak yeniden denenmez.

Veritabanı betiği yeniden çalıştırılabilir ve önceki sürümle uyumlu kalacak biçimde yazılır. Kurulum geri alınırsa program dosyaları eski haline döner, yükseltilmiş şema kalır; önceki sürüm bu şemayla çalıştığı doğrulanmadan açılmaz. Çalışan veritabanının üzerine hiçbir durumda otomatik yedek yüklenmez.

Şunlara dokunulmaz: `appsettings*.json`, `web.config`, `App_Data`, `keys`, `evidence`, `logs`, `efatura-directory`, `DAL/Gib`, `tools/chrome` ve pakette olmayan kullanıcı dosyaları. Yeni sürüm `web.config` değişikliği gerektiriyorsa sürüm notunda yazar; dosyayı elle güncelleyin.

## Kurtarma

İşlemin son durumu **Sistem durumu** ekranında ve ortak dizindeki `jobs\<kimlik>\status.json` dosyasındadır. Günlük `logs\updater-YYYYAA.log`.

| Durum | Yapılacak |
|---|---|
| Kurulum ertelendi | Süren işi tamamlayıp yeniden isteyin. |
| `UPDATE_DATABASE_ACCESS` | Uygulama kapanmadı. Yazan yetkiyi verin veya `databaseConnection` tanımlayın. |
| `UPDATE_DATABASE_BACKUP` | Veritabanı değişmedi. Yedek dizinini ve boş alanı denetleyin. |
| `UPDATE_DATABASE_FAILED` | Önceki sürüm çalışıyor. Günlükteki SQL hatasını giderip yeniden kurun; betik kaldığı yerden tamamlanır. |
| Kurulum geri alındı | Sistem önceki sürümle çalışıyor. Hata koduna göre nedeni giderin. |
| Sunucu kurulum sırasında kapandı | Görev bir dakika içinde kaldığı aşamadan doğrular veya geri alır. Beklemek istemiyorsanız `updater run-once` komutunu elle çalıştırın. |
| `UPDATE_ROLLBACK_FAILED` | Yeni işler bilerek durdurulmuştur. Aşağıdaki adımları izleyin. |

`UPDATE_ROLLBACK_FAILED` için:

1. “GIB Framework Updater” görevini devre dışı bırakın.
2. Web köküne içeriği herhangi bir metin olan `app_offline.htm` koyun.
3. Ortak dizindeki `backups\<kimlik>\files` içeriğini web köküne kopyalayın. `plan.json` içindeki `added` listesinde yazan dosyaları web kökünden silin.
4. `app_offline.htm` dosyasını silip `/health/ready` yanıtını denetleyin. 503 dönüyorsa neden çoğunlukla SQL bağlantısı veya yapılandırmadır; dosyaları yeniden kopyalamak çözmez.
5. Uygulama hazırsa ortak dizindeki `maintenance.json` dosyasını silin. Yazma işlemleri birkaç saniyede açılır.
6. Görevi yeniden etkinleştirin.

Panelden dönüş, son güncelleme şema sürümünü yükselttiyse kapalıdır. Önceki sürüme dönmek için veritabanı yedeğini ayrı bir veritabanına yükleyip o sürümle deneyin, sonra elle dağıtın. Uygulamayı geri almak SQL değişikliğini geri almaz. Çalışan veritabanının üzerine yedek yüklemeyin; önce ayrı bir kopyada deneyin.

## Elle dağıtım

1. Yayındaki `SHA256SUMS.txt` ile ZIP dosyasının özetini karşılaştırın: `Get-FileHash .\GIBFramework-v…-win-x64.zip`.
2. Veritabanını, `keys`, `evidence` ve `App_Data` dizinlerini, `appsettings.json` ile `web.config` dosyalarını yedekleyin.
3. Web köküne `app_offline.htm` koyun ve paketteki `database/GIBFramework-Update.sql` betiğini çalıştırın.
4. Eski program dosyalarını başka bir dizine taşıyın, ZIP içeriğini açın. Kendi `appsettings.json` ve `web.config` dosyanızı koruyun.
5. `app_offline.htm` dosyasını silin; `/health/ready`, yönetici girişi ve bir PDF indirmeyi denetleyin.

## Yayın hazırlama

### İmza anahtarı

Anahtarı bir kez, depo klasörünün dışında üretin. Mali mühür veya e-imza anahtarını kullanmayın.

```powershell
.\GIBFramework\Scripts\New-GibRelease.ps1 -CreateKey -KeyId gib-2027 -PrivateKeyFile D:\Anahtarlar\gib-update.pem
```

- Betik özel anahtarı verdiğiniz dosyaya yazar ve açık yarısını `GIBFramework/Services/Updates/trusted-keys.json` dosyasına ekler. Bu dosya boş olduğu sürece uygulama yalnız sürüm bildirir.
- Özel anahtarı depoya koymayın ve çevrimdışı bir kopyasını saklayın. Kaybolursa sunuculara yeni açık anahtar elle dağıtılmalıdır.
- Anahtar değiştirirken önce iki açık anahtarı birlikte dağıtın, sonraki sürümü yeni anahtarla imzalayın.

### Paket

1. `Directory.Build.props` sürümünü, `npm version <sürüm> --no-git-tag-version` ile panel sürümünü ve etiketi aynı değere getirin. Kurulu sunucular yalnız kendilerinden büyük sürümü kurar.
2. Değişikliği gönderip yeni etiketi oluşturun. Var olan etiketi taşımayın.
3. İmzalı dosyaları üretin. Betik kaynağı etiketten klonlar, derler, paketi imzalar ve etiketteki açık anahtarla doğrular:

   ```powershell
   .\GIBFramework\Scripts\New-GibRelease.ps1 -Tag vX.Y.Z -KeyId gib-2027 -PrivateKeyFile D:\Anahtarlar\gib-update.pem
   ```

4. `publish/yayin-vX.Y.Z` dizinindeki dosyaları aynı etiketin yayınına ekleyin ve yayını kararlı olarak işaretleyin. Sunucu yalnız şu üç dosyayı arar:
   - `GIBFramework-vX.Y.Z-win-x64.zip`
   - `update-manifest.json`
   - `update-manifest.json.sig`

Masaüstü kurulum dosyası aynı yayında bulunabilir; sunucu onu seçmez.
