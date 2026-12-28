#Requires -Version 5.1
<#
.SYNOPSIS
    GitHub yayını için imzalı sunucu paketini bu bilgisayarda hazırlar. GitHub'a hiçbir şey yüklemez.
.DESCRIPTION
    Etiketin kaynağını geçici bir dizine klonlar, derler, birim testlerini çalıştırır, paketi üretip imzalar ve
    etiketteki açık anahtarla doğrular. Çıktı dizinindeki dosyaları aynı etiketin yayınına ekleyin.
.EXAMPLE
    .\GIBFramework\Scripts\New-GibRelease.ps1 -CreateKey -KeyId gib-2027 -PrivateKeyFile D:\Anahtarlar\gib-update.pem
    Yayın anahtarını bir kez üretir ve açık yarısını trusted-keys.json dosyasına ekler.
.EXAMPLE
    .\GIBFramework\Scripts\New-GibRelease.ps1 -Tag v7.5.6 -KeyId gib-2027 -PrivateKeyFile D:\Anahtarlar\gib-update.pem
#>
[CmdletBinding(DefaultParameterSetName = 'Release')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Key')][switch]$CreateKey,
    [Parameter(Mandatory, ParameterSetName = 'Release')][ValidatePattern('^v(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$')][string]$Tag,
    [Parameter(Mandatory)][ValidatePattern('^[A-Za-z0-9._-]{3,40}$')][string]$KeyId,
    [Parameter(Mandatory)][string]$PrivateKeyFile,
    [Parameter(ParameterSetName = 'Release')][string]$Repository = 'https://github.com/hamzadenizyilmaz/GIB-Framework.git',
    [Parameter(ParameterSetName = 'Release')][string]$Output
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$PrivateKeyFile = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($PrivateKeyFile)

function Invoke-Step([string]$Name, [scriptblock]$Action) {
    Write-Host "== $Name"
    & $Action
    if ($LASTEXITCODE -ne 0) { throw "$Name başarısız (çıkış kodu $LASTEXITCODE)." }
}

if ($CreateKey) {
    Invoke-Step 'Yayın anahtarı' {
        dotnet run --project (Join-Path $root 'GIBFramework/GIBFramework.csproj') -c Release --no-launch-profile -- release keygen --key-id $KeyId --private-key $PrivateKeyFile --trusted-keys (Join-Path $root 'GIBFramework/Services/Updates/trusted-keys.json')
    }
    icacls $PrivateKeyFile /inheritance:r /grant:r "$([Security.Principal.WindowsIdentity]::GetCurrent().Name):F" | Out-Null
    Write-Host 'Özel anahtarın çevrimdışı bir kopyasını saklayın. trusted-keys.json değişikliğini yayımlayın.'
    return
}

if (-not (Test-Path $PrivateKeyFile)) { throw "Özel anahtar bulunamadı: $PrivateKeyFile" }
$version = $Tag.Substring(1)
if (-not $Output) { $Output = Join-Path $root "publish/yayin-$Tag" }
$Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
if ((Test-Path $Output) -and (Get-ChildItem $Output)) { throw "Çıktı dizini boş değil: $Output" }
$copy = Join-Path ([IO.Path]::GetTempPath()) ('gib-release-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
try {
    Invoke-Step 'Etiketi indir' { git -c advice.detachedHead=false clone --quiet --depth 1 --branch $Tag $Repository $copy }
    $commit = (git -C $copy rev-parse HEAD).Trim()
    $project = (dotnet msbuild (Join-Path $copy 'GIBFramework/GIBFramework.csproj') -getProperty:Version).Trim()
    if ($project -ne $version) { throw "Etiket $version, projedeki sürüm $project. Directory.Build.props ile etiketi eşitleyin." }
    $schema = [regex]::Match((Get-Content (Join-Path $copy 'GIBFramework/DAL/SchemaVerifier.cs') -Raw), 'RequiredVersion = (\d+)').Groups[1].Value
    $solution = Join-Path $copy 'GIBFramework.sln'
    $server = Join-Path $copy 'publish/server'
    $program = Join-Path $server 'GIBFramework.exe'
    Invoke-Step 'Geri yükleme' { dotnet restore $solution --locked-mode }
    Invoke-Step 'Derleme' { dotnet build $solution -c Release --no-restore }
    Invoke-Step 'Birim testleri' { dotnet test $solution -c Release --no-build --filter 'Category!=RealSql' }
    Invoke-Step 'Yayın' { dotnet publish (Join-Path $copy 'GIBFramework/GIBFramework.csproj') -c Release -r win-x64 --self-contained true "-p:GibBuildMetadata=build.$(Get-Date -Format yyyyMMdd).$($commit.Substring(0, 8))" -o $server }
    Invoke-Step 'Paket' { & $program release pack --publish $server --output $Output --version $version }
    $env:GIB_UPDATE_SIGNING_KEY = Get-Content $PrivateKeyFile -Raw
    try {
        Invoke-Step 'İmza' { & $program release sign --output $Output --version $version --commit $commit --min-schema 11 --max-schema $schema --requires-migration --key-id $KeyId }
    }
    finally {
        $env:GIB_UPDATE_SIGNING_KEY = $null
    }
    Invoke-Step 'Doğrulama' { & $program release verify --output $Output --version $version --commit $commit --schema $schema }
    Copy-Item (Join-Path $copy 'GIBFramework/Scripts/Install-GibUpdater.ps1') $Output
    $sums = Get-ChildItem $Output -File | Sort-Object Name | ForEach-Object { "$((Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant())  $($_.Name)" }
    [IO.File]::WriteAllLines((Join-Path $Output 'SHA256SUMS.txt'), $sums, (New-Object Text.UTF8Encoding($false)))
}
finally {
    if (Test-Path $copy) { Get-ChildItem $copy -Recurse -Force -File | ForEach-Object { $_.IsReadOnly = $false }; Remove-Item $copy -Recurse -Force }
}
Write-Host "Hazır: $Output"
Write-Host "Bu dosyaları $Tag yayınına ekleyin."
