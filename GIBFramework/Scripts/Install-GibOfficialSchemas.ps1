#Requires -Version 5.1
<#
.SYNOPSIS
    Resmî GİB UBL-TR 1.2.1 ve e-Arşiv 1.21 XSD ve Schematron paketlerini ebelge.gib.gov.tr adresinden indirir,
    bütünlüğünü doğrular, atomik olarak GIBFramework/DAL/Gib dizinine kurar ve Ubl:SchemaSha256
    manifest özetini üretir. Ağ hatası veya yarım indirme mevcut çalışan paketi bozmaz.

    GİB bu paketler için sağlama toplamı yayımlamaz. Aşağıdaki SHA-256 değerleri, paketlerin 2026-12-25 tarihinde
    indirilip incelenen kopyalarına aittir. GİB paketi değiştirirse betik durur ve farkı gösterir; yeni kurallar
    incelendikten sonra -AcceptChangedPackage ile bilinçli olarak alınır.
.PARAMETER CheckOnly
    Yalnız GİB'deki paketlerin incelenen sürümle aynı olup olmadığını denetler; hiçbir dosya değiştirmez.
#>
param(
    [string]$TargetDir = (Join-Path (Split-Path -Parent $PSScriptRoot) "DAL\Gib"),
    [string]$UblPackageUrl = "https://ebelge.gib.gov.tr/dosyalar/kilavuzlar/UBL-TR1.2.1_Paketi.zip",
    [string]$EFaturaPackageUrl = "https://ebelge.gib.gov.tr/dosyalar/kilavuzlar/e-FaturaPaketi.zip",
    [string]$EArsivPackageUrl = "https://ebelge.gib.gov.tr/dosyalar/kilavuzlar/earsiv_paket_v1.21.zip",
    [string]$ExpectedEArsivSha256 = "81831BD768F49B7EE47D4133F15D8C22902EC230005DECEE00C5FF315CF76829",
    [string]$ExpectedUblSha256 = "8D770F47D21601DF6275277793518A98EFF8E3423623EAE44120D7DD304858A4",
    [string]$ExpectedEFaturaSha256 = "0DE6CDC5565FB06A6051D34DD6875C485DC138207842F5CBFB8179A3240124F1",
    [switch]$AcceptChangedPackage,
    [switch]$CheckOnly
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.IO.Compression.FileSystem

$stage = Join-Path ([System.IO.Path]::GetTempPath()) ("gib-schema-stage-" + [Guid]::NewGuid().ToString("N").Substring(0, 10))
New-Item -ItemType Directory -Path $stage -Force | Out-Null

function Get-OfficialPackage([string]$Url, [string]$OutFile, [string]$ExpectedSha256) {
    $uri = [Uri]$Url
    if ($uri.Scheme -ne "https" -or $uri.Host -ne "ebelge.gib.gov.tr") { throw "Yalnız https://ebelge.gib.gov.tr adresinden indirme yapılır: $Url" }
    Write-Host "İndiriliyor: $Url"
    $maxBytes = 50MB
    $request = [System.Net.HttpWebRequest]::Create($uri)
    $request.Timeout = 60000
    $request.ReadWriteTimeout = 60000
    $request.AllowAutoRedirect = $false
    $request.UserAgent = "Mozilla/5.0 (compatible; schema-installer)"
    $response = $request.GetResponse()
    try {
        if ([int]$response.StatusCode -ne 200) { throw "Beklenmeyen HTTP durumu $([int]$response.StatusCode): $Url" }
        if ($response.ContentType -match "text/|html|json") { throw "ZIP yerine '$($response.ContentType)' içeriği geldi: $Url" }
        if ($response.ContentLength -gt $maxBytes) { throw "Paket 50 MB sınırını aşıyor: $Url" }
        $source = $response.GetResponseStream()
        $target = [System.IO.File]::Create($OutFile)
        try {
            $buffer = New-Object byte[] 81920
            [long]$total = 0
            while (($read = $source.Read($buffer, 0, $buffer.Length)) -gt 0) {
                $total += $read
                if ($total -gt $maxBytes) { throw "Paket 50 MB sınırını aşıyor: $Url" }
                $target.Write($buffer, 0, $read)
            }
        } finally { $target.Dispose(); $source.Dispose() }
        if ($response.ContentLength -ge 0 -and $total -ne $response.ContentLength) { throw "İndirme yarım kaldı ($total / $($response.ContentLength) bayt): $Url" }
    } finally { $response.Dispose() }

    $head = [System.IO.File]::ReadAllBytes($OutFile)[0..3]
    if (($head -join ",") -ne "80,75,3,4") { throw "İndirilen dosya ZIP biçiminde değil: $Url" }
    $hash = (Get-FileHash $OutFile -Algorithm SHA256).Hash
    if ($hash -ne $ExpectedSha256) {
        $message = "GİB paketi incelenen sürümden farklı: $Url`n  beklenen $ExpectedSha256`n  gelen    $hash"
        if (-not $AcceptChangedPackage) { throw "$message`nMevcut kurallar korunuyor. Değişikliği inceledikten sonra -AcceptChangedPackage ile yeniden çalıştırın." }
        Write-Warning $message
    }
    return $hash
}

function Safe-ExtractZip([string]$ZipPath, [string]$DestDir) {
    $fullDest = [System.IO.Path]::GetFullPath($DestDir).TrimEnd('\') + '\'
    New-Item -ItemType Directory -Path $fullDest -Force | Out-Null
    $zip = [System.IO.Compression.ZipFile]::OpenRead($ZipPath)
    try {
        if ($zip.Entries.Count -gt 5000) { throw "ZIP dosya sayısı sınırı (5000) aşıldı." }
        [long]$totalBytes = 0
        foreach ($entry in $zip.Entries) {
            if ([string]::IsNullOrEmpty($entry.Name)) { continue }
            $outPath = [System.IO.Path]::GetFullPath((Join-Path $fullDest $entry.FullName))
            if (-not $outPath.StartsWith($fullDest, [StringComparison]::OrdinalIgnoreCase)) {
                throw "ZIP yol dışına çıkma (path traversal) engellendi: $($entry.FullName)"
            }
            $totalBytes += $entry.Length
            if ($totalBytes -gt 200MB) { throw "ZIP açılım boyutu 200 MB sınırını aştı." }
            $parent = Split-Path -Parent $outPath
            if (-not (Test-Path $parent)) { New-Item -ItemType Directory -Path $parent -Force | Out-Null }
            [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $outPath, $true)
        }
    } finally {
        $zip.Dispose()
    }
}

try {
    $ublZip = Join-Path $stage "UBL-TR1.2.1_Paketi.zip"
    $efZip  = Join-Path $stage "e-FaturaPaketi.zip"
    $eaZip  = Join-Path $stage "earsiv_paket.zip"
    $outStage = Join-Path $stage "extracted"
    New-Item -ItemType Directory -Path $outStage -Force | Out-Null

    $ublZipHash = Get-OfficialPackage -Url $UblPackageUrl -OutFile $ublZip -ExpectedSha256 $ExpectedUblSha256
    $efZipHash = Get-OfficialPackage -Url $EFaturaPackageUrl -OutFile $efZip -ExpectedSha256 $ExpectedEFaturaSha256
    $eaZipHash = Get-OfficialPackage -Url $EArsivPackageUrl -OutFile $eaZip -ExpectedSha256 $ExpectedEArsivSha256
    if ($CheckOnly) {
        Write-Host "GİB paketleri incelenen sürümle aynı." -ForegroundColor Green
        return
    }

    Safe-ExtractZip -ZipPath $ublZip -DestDir (Join-Path $outStage "ubltr")
    Safe-ExtractZip -ZipPath $efZip  -DestDir (Join-Path $outStage "efatura")
    $eaStage = Join-Path $stage "earsiv"
    Safe-ExtractZip -ZipPath $eaZip -DestDir $eaStage

    $invoiceXsd = Get-ChildItem -Path $outStage -Recurse -Filter "UBL-Invoice-2.1.xsd" | Select-Object -First 1
    if (-not $invoiceXsd) {
        throw "İndirilen GİB paketinde UBL-Invoice-2.1.xsd bulunamadı; mevcut hedef dizin değiştirilmedi."
    }

    $xsdSourceRoot = Split-Path -Parent (Split-Path -Parent $invoiceXsd.FullName)
    $finalStage = Join-Path $stage "final"
    $xsdDest = Join-Path $finalStage "xsd"
    $schDest = Join-Path $finalStage "schematron"
    New-Item -ItemType Directory -Path $xsdDest, $schDest -Force | Out-Null

    Copy-Item -Path (Join-Path $xsdSourceRoot "*") -Destination $xsdDest -Recurse -Force

    Get-ChildItem -Path $outStage -Recurse -Include "*.xsl","*.xslt","*.xml","*.sch" | Where-Object {
        $_.FullName -match "schematron|UBLTR_MAIN"
    } | ForEach-Object {
        Copy-Item -Path $_.FullName -Destination (Join-Path $schDest $_.Name) -Force
    }

    $compilerScript = Join-Path $PSScriptRoot "Compile-GibSchematron.ps1"
    if (-not (Test-Path $compilerScript)) {
        throw "Schematron derleyicisi bulunamadı: $compilerScript"
    }
    $compiledXslPath = Join-Path $schDest "UBL-TR_Main_Schematron.xsl"
    $compileResult = & $compilerScript -SchematronDir $schDest -OutputFile $compiledXslPath

    # e-Arşiv raporu: şema ve Schematron. Resmî XSL, kurallarda kullanılmayan bir değişkende XPath 2.0 işlevi
    # (document-uri) çağırır; .NET'in XSLT 1.0 motoru için yalnız bu değişken çıkarılır, kurallar aynen kalır.
    $eaDest = Join-Path $finalStage "earsiv"
    New-Item -ItemType Directory -Path $eaDest -Force | Out-Null
    foreach ($name in "eArsiv.xsd", "XAdES.xsd", "XAdESv141.xsd", "xmldsig-core-schema.xsd", "earsiv_schematron.xsl") {
        $found = @(Get-ChildItem -Path $eaStage -Recurse -File | Where-Object { $_.Name -ceq $name })
        if ($found.Count -ne 1) { throw "e-Arşiv paketinde $name dosyası bulunamadı veya birden fazla; mevcut hedef dizin değiştirilmedi." }
        Copy-Item -Path $found[0].FullName -Destination (Join-Path $eaDest $name)
    }
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    $rules = [System.IO.File]::ReadAllText((Join-Path $eaDest "earsiv_schematron.xsl"), $utf8)
    $variable = [regex]'(?s)<xsl:variable name="document-uri">\s*<xsl:value-of select="document-uri\(/\)"\s*/>\s*</xsl:variable>'
    if ($variable.Matches($rules).Count -ne 1) { throw "e-Arşiv Schematron dosyasının yapısı değişmiş; mevcut hedef dizin değiştirilmedi." }
    $rules = $variable.Replace($rules, "")
    if ($rules.Contains("document-uri")) { throw "e-Arşiv Schematron kuralları document-uri değişkenini kullanıyor; dönüştürme gözden geçirilmelidir." }
    [System.IO.File]::WriteAllText((Join-Path $eaDest "earsiv_schematron.net.xsl"), $rules, $utf8)

    # UblValidator.cs ile birebir aynı deterministik XSD manifest SHA-256 hesapla (PS 5.1 & PS 7 uyumlu)
    $xsdRootNorm = $xsdDest.TrimEnd('\', '/') + '\'
    $xsdFiles = Get-ChildItem -Path $xsdDest -Recurse -Filter "*.xsd" | Sort-Object {
        $_.FullName.Substring($xsdRootNorm.Length).Replace('\', '/')
    }
    $lines = foreach ($f in $xsdFiles) {
        $rel = $f.FullName.Substring($xsdRootNorm.Length).Replace('\', '/')
        $h = (Get-FileHash $f.FullName -Algorithm SHA256).Hash
        "$rel`:$h"
    }
    $manifestText = $lines -join "`n"
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $schemaManifestSha256 = ([BitConverter]::ToString($sha.ComputeHash([System.Text.Encoding]::UTF8.GetBytes($manifestText)))).Replace('-', '')
    } finally {
        $sha.Dispose()
    }

    $meta = [ordered]@{
        installedAtUtc          = [DateTimeOffset]::UtcNow.ToString("O")
        ublPackageUrl           = $UblPackageUrl
        ublPackageZipSha256     = $ublZipHash
        efaturaPackageUrl       = $EFaturaPackageUrl
        efaturaPackageZipSha256 = $efZipHash
        earsivPackageUrl        = $EArsivPackageUrl
        earsivPackageZipSha256  = $eaZipHash
        schemaVersion           = "UBL-TR-1.2.1"
        schemaHashMethod        = "SHA-256 over UTF-8 LF-joined sorted 'relative/path.xsd:UPPER_HEX_SHA256' manifest of all *.xsd files under xsd/"
        xsdFileCount            = $xsdFiles.Count
        schemaDirectorySha256   = $schemaManifestSha256
        xsdFiles                = @(foreach ($f in $xsdFiles) {
            [ordered]@{
                relativePath = $f.FullName.Substring($xsdRootNorm.Length).Replace('\', '/')
                bytes        = $f.Length
                sha256       = (Get-FileHash $f.FullName -Algorithm SHA256).Hash
            }
        })
        compiledSchematron      = [ordered]@{
            relativePath = "schematron/UBL-TR_Main_Schematron.xsl"
            sha256       = $compileResult.Sha256
            patternCount = $compileResult.PatternCount
            ruleCount    = $compileResult.RuleCount
            assertCount  = $compileResult.AssertCount
        }
        earsivFiles             = @(Get-ChildItem -Path $eaDest -File | Sort-Object Name | ForEach-Object {
            [ordered]@{ name = $_.Name; bytes = $_.Length; sha256 = (Get-FileHash $_.FullName -Algorithm SHA256).Hash }
        })
        schematronFiles         = @(Get-ChildItem -Path $schDest -File | Sort-Object Name | ForEach-Object {
            [ordered]@{ name = $_.Name; bytes = $_.Length; sha256 = (Get-FileHash $_.FullName -Algorithm SHA256).Hash }
        })
    }
    $meta | ConvertTo-Json -Depth 5 | Set-Content -Path (Join-Path $finalStage "manifest.json") -Encoding UTF8

    $parentTarget = Split-Path -Parent $TargetDir
    New-Item -ItemType Directory -Path $parentTarget -Force | Out-Null
    $backupDir = "$TargetDir.bak-" + [Guid]::NewGuid().ToString("N").Substring(0, 8)
    $hadExisting = Test-Path $TargetDir
    if ($hadExisting) { Move-Item -Path $TargetDir -Destination $backupDir }
    try {
        Move-Item -Path $finalStage -Destination $TargetDir
        if ($hadExisting -and (Test-Path $backupDir)) { Remove-Item $backupDir -Recurse -Force }
    } catch {
        if ($hadExisting -and (Test-Path $backupDir) -and -not (Test-Path $TargetDir)) {
            Move-Item -Path $backupDir -Destination $TargetDir
        }
        throw
    }

    Write-Host "GİB Resmî XSD/Schematron kurulumu tamamlandı: $TargetDir" -ForegroundColor Green
    Write-Host "XSD Sayısı: $($xsdFiles.Count) | Ubl:SchemaSha256 = $schemaManifestSha256"
    Get-Content (Join-Path $TargetDir "manifest.json")
}
finally {
    if (Test-Path $stage) { Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue }
}
