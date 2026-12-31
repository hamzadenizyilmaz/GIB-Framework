#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
    Kurulum yardımcısını web kökü dışına kurar, dizin yetkilerini sınırlar ve dakikada bir çalışan zamanlanmış görevi oluşturur.
.PARAMETER PackageRoot
    Sunucu paketinin açıldığı dizin. Program dosyaları buradan kopyalanır.
.PARAMETER SiteRoot
    GIB Framework sunucusunun bulunduğu web kökü (Plesk'te httpdocs).
.PARAMETER AppPoolAccount
    Uygulama havuzunun kimliği, ör. "IIS AppPool\panel.example.com" veya Plesk sistem kullanıcısı.
.PARAMETER TaskAccount
    Görevin çalışacağı hesap. Yönetici olmayan, yalnız bu iki dizine yazabilen ayrı bir yerel hesap önerilir. Parola güvenli biçimde sorulur.
.EXAMPLE
    .\Install-GibUpdater.ps1 -PackageRoot C:\gecici\GIBFramework-v7.5.7-win-x64 -SiteRoot C:\inetpub\vhosts\example.com\httpdocs -HealthUrl https://panel.example.com -AppPoolAccount "IIS AppPool\panel" -TaskAccount "SUNUCU\gib-updater"
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)][string]$PackageRoot,
    [Parameter(Mandatory)][string]$SiteRoot,
    [Parameter(Mandatory)][uri]$HealthUrl,
    [Parameter(Mandatory)][string]$AppPoolAccount,
    [Parameter(Mandatory)][string]$TaskAccount,
    [string]$InstallRoot = (Join-Path $env:ProgramFiles 'GIB Framework Updater'),
    [string]$WorkRoot = (Join-Path (Split-Path -Parent $SiteRoot) 'gibframework-updates'),
    [string]$ConnectTo = '127.0.0.1',
    [string]$TrustedKeysFile
)

$ErrorActionPreference = 'Stop'
if (-not (Test-Path (Join-Path $PackageRoot 'GIBFramework.exe'))) { throw 'PackageRoot içinde GIBFramework.exe bulunamadı.' }
if (-not (Test-Path (Join-Path $SiteRoot 'GIBFramework.exe'))) { throw 'SiteRoot içinde GIBFramework.exe bulunamadı.' }

function Set-Acl2([string]$Path, [string[]]$Grants) {
    icacls $Path /inheritance:r /grant:r $Grants | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Dizin yetkisi ayarlanamadı: $Path" }
}

if ($PSCmdlet.ShouldProcess($InstallRoot, 'Kurulum yardımcısını kur')) {
    New-Item -ItemType Directory -Force -Path $InstallRoot, $WorkRoot | Out-Null
    robocopy $PackageRoot $InstallRoot /E /R:2 /W:2 /NFL /NDL /NJH /NJS /NP /XD wwwroot DAL database /XF 'appsettings*.json' web.config updater.json | Out-Null
    if ($LASTEXITCODE -ge 8) { throw 'Program dosyaları kopyalanamadı.' }
    $keys = if ($TrustedKeysFile) { @(Get-Content $TrustedKeysFile -Raw | ConvertFrom-Json) } else { @() }
    $config = [ordered]@{
        siteRoot = $SiteRoot; workRoot = $WorkRoot; healthUrl = $HealthUrl.GetLeftPart('Authority'); connectTo = $ConnectTo
        databaseConnection = $null; databaseBackupDirectory = $null
        drainTimeoutMinutes = 15; stopTimeoutSeconds = 90; startTimeoutSeconds = 180; preserve = @(); trustedKeys = $keys
    }
    [IO.File]::WriteAllText((Join-Path $InstallRoot 'updater.json'), ($config | ConvertTo-Json -Depth 5), (New-Object Text.UTF8Encoding($false)))

    $system = '*S-1-5-18:(OI)(CI)F', '*S-1-5-32-544:(OI)(CI)F'
    Set-Acl2 $InstallRoot ($system + "${TaskAccount}:(OI)(CI)RX")
    Set-Acl2 $WorkRoot ($system + "${TaskAccount}:(OI)(CI)M" + "${AppPoolAccount}:(OI)(CI)M")
    icacls $SiteRoot /grant "${TaskAccount}:(OI)(CI)M" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Web köküne yazma yetkisi verilemedi.' }

    $credential = Get-Credential -UserName $TaskAccount -Message 'Güncelleme görevinin çalışacağı hesap'
    $action = New-ScheduledTaskAction -Execute (Join-Path $InstallRoot 'GIBFramework.exe') -Argument 'updater run-once' -WorkingDirectory $InstallRoot
    $trigger = New-ScheduledTaskTrigger -Once -At (Get-Date) -RepetitionInterval (New-TimeSpan -Minutes 1)
    $settings = New-ScheduledTaskSettingsSet -MultipleInstances IgnoreNew -ExecutionTimeLimit (New-TimeSpan -Hours 5) -StartWhenAvailable
    Register-ScheduledTask -TaskName 'GIB Framework Updater' -Action $action -Trigger $trigger -Settings $settings -User $credential.UserName -Password $credential.GetNetworkCredential().Password -RunLevel Limited -Force | Out-Null
    Write-Host 'Kuruldu. Denetim:'
    & (Join-Path $InstallRoot 'GIBFramework.exe') updater check
}
