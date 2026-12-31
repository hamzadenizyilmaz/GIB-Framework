# GIB Framework 7.5.7 kurulum kılavuzu

## Gereksinimler

- Derleme için Windows x64, [.NET 10 SDK 10.0.302 veya daha yeni bir .NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) ve Node.js 24.
- SQL Server 2019 veya üzeri. Yerel örnek SQL Server Express ve Windows kimlik doğrulaması kullanır.
- Resmî GİB şemaları. `.\GIBFramework\Scripts\Install-GibOfficialSchemas.ps1` UBL-TR ve e-Arşiv rapor paketlerini GİB'den indirir, özetlerini doğrular ve kurar. Şema yoksa imza, rapor ve gönderim durur.
- SQL betiklerini çalıştırmak için SSMS veya `sqlcmd`. Birleşik betikleri doğrulamak için PowerShell 7.
- IIS/Plesk için [.NET 10 Hosting Bundle ve ASP.NET Core Module V2](https://learn.microsoft.com/aspnet/core/host-and-deploy/iis/hosting-bundle?view=aspnetcore-10.0).

Komutları deponun kökünde PowerShell ile çalıştırın.

## Yerel kurulum

1. SQL Server hizmetini başlatın. Express örneği için `Get-Service -Name 'MSSQL$SQLEXPRESS'` ile durumu kontrol edin.
2. Yerel veya uzak boş veritabanında tam kurulumu çalıştırın:

   ```powershell
   sqlcmd -S '.\SQLEXPRESS' -d 'GIBFramework' -E -C -b -f 65001 -i database/GIBFramework-Install-v7.5.5.sql
   ```

3. JWT anahtarını ve ilk yönetici bilgilerini yerel kullanıcı sırlarına ekleyin. Parola kullanıcı kodunu içermemeli ve uygulamanın parola kurallarını karşılamalıdır.

   ```powershell
   $project = 'GIBFramework/GIBFramework.csproj'
   $signingKey = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(48))
   dotnet user-secrets set 'Jwt:SigningKey' $signingKey --project $project
   dotnet user-secrets set 'Bootstrap:AdminUserCode' 'admin' --project $project
   $initialPassword = Read-Host 'İlk yönetici parolasını girin' -MaskInput
   dotnet user-secrets set 'Bootstrap:AdminPassword' $initialPassword --project $project
   Remove-Variable signingKey, initialPassword
   ```

   İlk yönetici boş veritabanında oluşturulur. Mevcut hesabın parolası bu ayarla değişmez. Yerel SQL örneğiniz farklıysa `ConnectionStrings:GibFramework` anahtarını da kullanıcı sırlarında ayarlayın.

4. Uygulamayı çalıştırın. MSBuild, npm kilit dosyası üzerinden paneli derler.

   ```powershell
   dotnet dev-certs https --trust
   dotnet run --project $project --launch-profile https
   ```

5. [Yerel paneli](https://localhost:7188/app/#/login) açın. `/health` canlılığı, `/health/ready` SQL bağlantısını ve şema hazırlığını gösterir.

### İsteğe bağlı demo ve panel geliştirme

Demo için bir deneme veritabanı kullanın. Şifreyi siz belirleyin.

```powershell
$demoPassword = Read-Host 'Yerel demo parolasını girin' -MaskInput
dotnet user-secrets set 'Demo:Enabled' 'true' --project $project
dotnet user-secrets set 'Demo:Password' $demoPassword --project $project
Remove-Variable demoPassword
```

Uygulama yeniden başlatıldığında eksik demo hesapları oluşturulur. Var olan hesapların parolaları korunur. Demo hesapları yalnızca `Development` ve `Demo` ortamlarında kullanılabilir.

Paneli anlık yenilemeyle geliştirmek için API 5097'de çalışırken ikinci terminalde `GIBFramework/ClientApp` dizininde `npm ci` ve `npm run dev` çalıştırın. Vite adresi `http://localhost:5173/app/` olur.

## SQL Server ve Plesk

| Hedef | Betik |
|---|---|
| Sıfırdan tam kurulum (Yerel / Plesk) | [GIBFramework-Install-v7.5.5.sql](database/GIBFramework-Install-v7.5.5.sql) |
| Mevcut veritabanını yükseltme (tüm eski sürümler) | [GIBFramework-Update-v7.5.5.sql](database/GIBFramework-Update-v7.5.5.sql) |

### Tarayıcıdan ilk yönetici kurulumu

SQL şemasını kurup bağlantı dizesini ayarladıktan sonra kurulum için rastgele bir anahtar üretin. `Install__TokenSha256` ortam değişkenine veya `appsettings.json` dosyasındaki `Install.TokenSha256` alanına anahtarın SHA-256 özetini girin. Kurulum ekranında anahtarın kendisini kullanın.

```powershell
$installKey = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
$installHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($installKey)))
```

Uygulamayı yeniden başlatın ve siteyi HTTPS üzerinden açın. SQL hazır ve kurulum anahtarı tanımlıysa ana adres `/install` sayfasına yönlendirir. Firma bilgilerini, platform yöneticisi hesabını ve firma sahibi hesabını girin. Web kurulumu boş bir uygulama veritabanı gerektirir. Bu yöntem için otomatik yönetici ve demo hesabı ayarlarını boş veya kapalı bırakın.

Firma, iki hesap ve kurulum kaydı tek SQL işleminde oluşturulur. İşlem tamamlandığında `/install` ve `/v3/api/install` kapanır. Kurulum kaydı veritabanında kalıcıdır ve uygulama yeniden başlatıldığında korunur. Ardından kurulum özeti ayarını kaldırın.

Plesk'te betiği çalıştırmadan önce bağlantının hedef veritabanını seçtiğini doğrulayın. Kurulum ve yükseltme hesabında `ALTER ANY SECURITY POLICY` ve betiklerin gerektirdiği DDL yetkileri bulunmalıdır. Uygulama için ayrı bir SQL hesabı veya IIS uygulama havuzu kimliği kullanın. Üretimde SQL sunucusunun TLS sertifikası doğrulanmalıdır.

### Uygulama hesabının yetkisi

Site hesabına `db_owner` vermeyin. Kurulum veya yükseltmeden sonra yetkili bir hesapla [GIBFramework-AppRole.sql](database/GIBFramework-AppRole.sql) betiğini çalıştırın ve hesabı oluşan role ekleyin.

```sql
ALTER ROLE gibframework_app ADD MEMBER [uygulama_kullanicisi];
ALTER ROLE db_owner DROP MEMBER [uygulama_kullanicisi];
```

- Şema yükseltmesini ve panelden güncellemeyi [ayrı bir hesapla](docs/guncelleme.md#veritabanı-yetkisi) yapın.
- Yedekten veritabanı geri yükleme sınırlı hesapla çalışmaz. Geri yükleme süresince yetkili bir bağlantı kullanın, sonra sınırlı hesaba dönün.
- Hesap gereğinden yetkiliyse **Ayarlar › Sistem durumu** ekranında uyarı görünür.

Kurulumu kontrol edin.

```sql
SELECT MAX(Version) AS SchemaVersion FROM dbo.SchemaInfo;
SELECT name, is_enabled FROM sys.security_policies WHERE name = N'TenantIsolation';
```

Kurulum ve yükseltme hedefi `12`, satır güvenliği durumu `is_enabled = 1`. Uygulama daha eski şemada açılmaz. Önce geri yüklenebilir yedek alın ve yükseltmeyi bir kopyada sınayın. Sürüm 10 dahil mevcut tesislerde güncel `database/GIBFramework-Update-v7.5.5.sql` betiğini çalıştırın. Aşağıdaki sorgu anahtarları sırasıyla OutboxEventId, Channel, Recipient, TemplateKey olarak döndürmelidir.

```sql
SELECT COL_NAME(c.object_id, c.column_id) AS KeyColumn
FROM sys.index_columns c JOIN sys.indexes i ON i.object_id=c.object_id AND i.index_id=c.index_id
WHERE i.object_id=OBJECT_ID(N'dbo.Messages') AND i.name=N'UX_Messages_Outbox' AND c.key_ordinal>0
ORDER BY c.key_ordinal;
```

## IIS/Plesk için manuel yayın

1. Yeni veya boş bir hedef dizine Windows x64 yayını hazırlayın.

   ```powershell
   dotnet publish GIBFramework/GIBFramework.csproj -c Release -r win-x64 --self-contained true -o ./publish/httpdocs
   ```

2. `publish/httpdocs/` içeriğini IIS/Plesk sitesi köküne aktarın. `GIBFramework.exe`, `web.config`, `wwwroot/app/`, `DAL/Seed/`, `database/` ve `Scripts/` yayın içinde yer alır. SQL betiklerini hedef veritabanına ayrı yönetici oturumundan uygulayın.
3. Uygulama havuzunu 64 bit ve tek işçi süreci ile çalıştırın. HTTPS sertifikasını siteye bağlayın ve aşağıdaki değerleri dağıtım ortamından sağlayın.

| Ortam değişkeni | Değer veya açıklama |
|---|---|
| `ASPNETCORE_ENVIRONMENT` | `Production` |
| `ConnectionStrings__GibFramework` | Üretim SQL bağlantı dizesi (`Encrypt=True;TrustServerCertificate=False` zorunludur) |
| `Jwt__Issuer` / `Jwt__SigningKey` | Ortama özel issuer ve en az 32 baytlık rastgele gizli anahtar |
| `Security__InvoiceLinkSigningKey` | Fatura paylaşım bağlantıları için `Jwt__SigningKey`'den bağımsız en az 32 baytlık rastgele gizli anahtar (üretimde zorunludur) |
| `Security__AllowPublicInvoiceLinksInOnlyLocal` | Salt yerel mod (`Only-Local`) açıkken müşteriye giden `/f/{token}` fatura bağlantılarının erişilebilir kalması için `true` (varsayılan) |
| `Bootstrap__AdminUserCode` / `Bootstrap__AdminPassword` | Yalnızca ilk kurulum için yönetici bilgileri |
| `App__PublicUrl` / `AllowedHosts` | Panelin HTTPS kök adresi ve noktalı virgülle ayrılmış izinli sunucu adları. Liste boşsa HTTPS kök adresinin alan adı kullanılır. |
| `Demo__Enabled` / `Demo__PublicLogin` / `Compliance__AllowUnapprovedRules` | `false` |
| `Compliance__SeedPath` | Onaylı kural ve vergi veri paketinin dizini |
| `Signing__Mode` / `Signing__Modules__0__Name` | `WindowsStore`. HSM modülleri için [e-imza kılavuzuna](docs/e-imza.md) bakın. Kamu SM kökleri uygulamayla gelir; başka kök için `Signing__TrustedRootSha256__0` ekleyin. |
| `Providers__Active` / `Providers__GibDirectEnabled` / `Providers__GibDirectEnvironment` | GİB doğrudan entegrasyon için `GibDirect` / `true` / `Production`. GİB onayı, tanımlı IP ve mali mühür gerekir. |
| `Providers__PortalOnly` | GİB doğrudan entegrasyon izniniz yoksa `true`. Belge gönderimi kapanır; resmî portalda düzenlenen belgeler içe aktarılır. |
| `EFatura__DirectoryPath` | GİB kayıtlı kullanıcı dizininin (`pk.xml` / `pk.json`) yolu |
| `Ubl__SchemaDirectory`, `Ubl__SchemaVersion`, `Ubl__SchemaSha256` | Onaylı UBL-TR XSD paketi ve sürüm özeti |
| `Ubl__SchematronPath`, `Ubl__SchematronSha256` | SVRL çıktısı üreten XSLT 1.0 şematronu ve dosya özeti |
| `EvidenceVault__RootPath` / `Security__DataProtectionKeysPath` | Kalıcı, yalnızca servis kimliğinin ve yetkili operatörlerin eriştiği dizinler |
| `ReverseProxy__KnownProxies__0` | TLS sonlandıran veya istemci IP’si aktaran güvenilen ters vekilin doğrudan bağlantı IP adresi. Vekil gelen `X-Forwarded-For` ve `X-Forwarded-Proto` değerlerini kendisi yazmalıdır. **Site bir ters vekilin arkasındaysa bu ayar veya `KnownNetworks` zorunludur.** Eksikse salt yerel mod dış ziyaretçileri reddeder ve **Sistem durumu** ekranında uyarı görünür. |
| `ReverseProxy__KnownNetworks__0` | Güvenilen ters vekillerin CIDR ağı. Diğer ağları ayrı dizi indekslerine ekleyin. |
| `ReverseProxy__ForwardLimit` | Güvenilen zincirde işlenecek vekil sayısı. Varsayılan 1. Birden fazla vekil varsa zincirdeki her güvenilir vekili ayrıca tanımlayın. |
| `ReverseProxy__ForwardedForHeaderName` | Varsayılan `X-Forwarded-For`. Cloudflare doğrudan uygulamaya bağlanıyorsa ve yalnızca Cloudflare vekilleri güvenilir olarak tanımlıysa `CF-Connecting-IP` ve `ForwardLimit=1` kullanılabilir. |

Ayar ayrıntıları ve XSD dizin özetinin hesaplanması [README.md](README.md#yapılandırma) bölümündedir. Depodaki örnek belge yönlendirme kuralları uzman incelemesi bekler. Üretime geçmeden önce kurumunuzca onaylanmış ve yürürlükte olan e-Fatura ve e-Arşiv kurallarını kullanın: ya onaylı kural paketini `Compliance__SeedPath` ile verin ya da kuralları **Mevzuat & uyum › Kurallar** ekranında iki farklı yetkiliye (Platform yöneticisi / Uyum sorumlusu) inceletip onaylatın. Panel onayları `App_Data/rule-reviews.json` dosyasında kuralın içerik parmak iziyle saklanır; kural içeriği değişirse onay geçersiz olur ve yeniden onay gerekir. GİB bağlantısı, imza, arşivlenen XML ve müşteri teslimatını kendi ortamınızda doğrulayın.

### e-Arşiv raporu

GİB doğrudan e-Arşiv bağlantısında faturalar tek tek gönderilmez; uygulama her gün için imzalı bir rapor hazırlar ve en geç izleyen günün sonuna kadar GİB'e gönderir. Şunlar gerekir:

1. **GİB bağlantısı:** `Providers__Active=GibDirect`, `Providers__GibDirectEnabled=true` ve **GİB Bağlantıları** ekranında varsayılan bir “GİB e-Arşiv doğrudan entegrasyon” profili. Canlı servis adresini GİB, başvurunuzu onaylayınca bildirir.
2. **Mali mühür:** Rapor, firmanın kendi mali mührüyle imzalanır. Rapor için sunucudan erişilen bir sertifika gerekir; yalnız USB kart kullanan firma raporu otomatik gönderemez.
3. **Zaman damgası:** **Ayarlar › Sistem ayarları › Zaman damgası** bölümüne hizmet adresini girip “Dene” ile sınayın. Deneme, ücretli hesapta bir kontör harcar.
4. **Genel HTTPS adresi:** `App__PublicUrl` internetten açılabilmelidir. Raporda her faturanın indirme adresi bulunur.
5. **Çıkış izinleri:** Sunucu GİB'e, zaman damgası hizmetine ve sertifikalarda yazan iptal listesi (CRL) adreslerine ulaşabilmelidir.
6. **İnternet satışı serisi:** İnternetten satış yapan firma için **Firma ayarları** ekranında ayrı bir seri tanımlayın.

Arka plan işçisi raporu kendisi oluşturur ve gönderir. Kapatmak için `Workers__EArchiveReportEnabled=false` kullanın; raporlar **Faturalar › e-Arşiv Raporları** ekranından elle de yürütülebilir. Reddedilen gün kendiliğinden yeniden gönderilmez.

### Yükseltme ve geri dönüş

7.5.5 kurulduktan sonraki sürümlerde program dosyaları ve veritabanı panelden birlikte güncellenebilir. Güncelleyicinin kurulumu, Plesk kısıtları ve kurtarma adımları [güncelleme kılavuzundadır](docs/guncelleme.md). Güncelleyicisi olmayan kurulumları aşağıdaki adımlarla yükseltin.

1. SQL veritabanını, kanıt kasasını, anahtar dizinini ve `App_Data` altındaki IP/güvenlik kurallarını yedekleyin. Mevcut JWT anahtarını, fatura bağlantı imzalama anahtarını, Data Protection anahtarlarını ve uygulama adını koruyun.
2. IIS uygulamasını durdurun. Mevcut veritabanında `database/GIBFramework-Update-v7.5.5.sql` yükseltme betiğini uygulayın (tüm eski sürümleri veri kaybı olmadan Şema 12 ve `dbo.CargoCarrierDefinitions` tablosuna yükseltir). Betik çalışırken uygulama ve bu veritabanına bağlı diğer programlar kapalı olmalıdır; açık bir bağlantı varsa betik son adımda (`READ_COMMITTED_SNAPSHOT`) o bağlantı kapanana kadar bekler. Yeni uygulama dosyalarını aktarın ve siteyi başlatın. Veritabanınız zaten şema 11 olsa da 7.5.1'e geçerken betiği bir kez daha çalıştırın: portal hesabı tablosu (`dbo.GibPortalCredentials`) firma satır güvenliğine bu betikle alınır.
3. HTTPS üzerinden `/health/ready`, yönetici girişi, IP Erişimi, fatura okuma ve örnek PDF indirmeyi kontrol edin. HTTP 503 alırsanız yetkili hesapla **Ayarlar → Sistem durumu** sayfasındaki nedeni inceleyin.
4. Geri dönüş gerekiyorsa önceki uygulama dosyalarını ve o sürümle uyumlu veri yedeğini birlikte kullanın.

## GitHub'a kaynak yükleme

Mevcut GitHub deposunun temiz bir klonunda çalışma dalı açın ve gözden geçirilmiş kaynak dosyalarını kopyalayın. `git status --short` ile değişiklikleri, `git diff --cached --name-only` ile eklenecek dosyaları doğrulayın. `database/` altına şema ve başlangıç verisi betiklerini alın. Üretim SQL yedeği, uygulama anahtarları, kanıtlar, günlükler, kişisel dosyalar, `publish/` ve `artifacts/` çalışma ortamına aittir.

Proje sürümü `7.5.7`. `v7.5.1` etiketi daha önceki bir commit'i gösterir; bu etiketi taşımayın ve farklı commit'ten üretilen paketi o yayına eklemeyin. Yeni yayın için yeni bir sürüm ve etiket belirleyin ([yayın hazırlama](docs/guncelleme.md#yayın-hazırlama)). Göndermeden önce çözümün Release derlemesini ve birim testlerini çalıştırın:

```powershell
dotnet build GIBFramework.sln -c Release
```
