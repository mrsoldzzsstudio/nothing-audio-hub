<#
.SYNOPSIS
    Installs, verifies, or cleanly uninstalls the NOTHING AUDIO HUB Equalizer APO bridge.
.DESCRIPTION
    Safely creates a backup of C:\Program Files\EqualizerAPO\config\config.txt,
    creates nothing_audio_hub.txt with user-writable permissions (so NOTHING AUDIO HUB
    can switch presets live without UAC prompts), and adds 'Include: nothing_audio_hub.txt'.
.EXAMPLE
    .\scripts\install_apo_bridge.ps1
    .\scripts\install_apo_bridge.ps1 -PresetFile .\presets\equalizer-apo\nothing-headphone-1_01-soundguys-house.txt
    .\scripts\install_apo_bridge.ps1 -Uninstall
    .\scripts\install_apo_bridge.ps1 -Uninstall -RestoreBackup
#>
[CmdletBinding()]
param(
    [string]$ApoConfigDir = "C:\Program Files\EqualizerAPO\config",
    [string]$PresetFile = "",
    [switch]$Uninstall,
    [switch]$RestoreBackup
)

$ErrorActionPreference = "Stop"

$MainConfig = Join-Path $ApoConfigDir "config.txt"
$IncludeFile = Join-Path $ApoConfigDir "nothing_audio_hub.txt"
$BackupFile = Join-Path $ApoConfigDir "config.txt.nothing_hub.bak"
$ManagedComment = "# Managed by NOTHING AUDIO HUB (MRSOLDZ.STUDIO)"
$IncludeDirective = "Include: nothing_audio_hub.txt"

function Test-IsAdmin {
    $current = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($current)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

Write-Host "NOTHING AUDIO HUB v1.1.4 — Equalizer APO Bridge Utility (MRSOLDZ.STUDIO)" -ForegroundColor White

if (-not (Test-Path $ApoConfigDir) -or -not (Test-Path $MainConfig)) {
    Write-Error "Equalizer APO config directory not found at '$ApoConfigDir'. Install Equalizer APO first (https://sourceforge.net/projects/equalizerapo/)."
    exit 1
}

if (-not (Test-IsAdmin)) {
    Write-Warning "Running without Administrator privileges. Writing to Program Files may require an elevated PowerShell prompt."
}

if ($Uninstall) {
    if ($RestoreBackup -and (Test-Path $BackupFile)) {
        Copy-Item $BackupFile $MainConfig -Force
        Remove-Item $BackupFile -Force
        Write-Host "[OK] Restored original config.txt from backup." -ForegroundColor Green
    } else {
        $lines = Get-Content $MainConfig
        $filtered = $lines | Where-Object {
            $_.Trim() -ne $IncludeDirective -and $_.Trim() -ne $ManagedComment
        }
        Set-Content -Path $MainConfig -Value $filtered -Encoding UTF8
        Write-Host "[OK] Removed '$IncludeDirective' from config.txt (other user filters preserved)." -ForegroundColor Green
    }

    if (Test-Path $IncludeFile) {
        Remove-Item $IncludeFile -Force
        Write-Host "[OK] Deleted $IncludeFile." -ForegroundColor Green
    }

    Write-Host "Equalizer APO bridge cleanly uninstalled." -ForegroundColor Cyan
    exit 0
}

# 1. Create one-time backup of config.txt
if (-not (Test-Path $BackupFile)) {
    Copy-Item $MainConfig $BackupFile -Force
    Write-Host "[OK] Created backup: $BackupFile" -ForegroundColor Green
}

# 2. Seed nothing_audio_hub.txt (either from chosen preset file or neutral 0.0 dB template)
if (-not [string]::IsNullOrWhiteSpace($PresetFile)) {
    if (-not (Test-Path $PresetFile)) {
        Write-Error "Preset file not found: $PresetFile"
        exit 1
    }
    Copy-Item $PresetFile $IncludeFile -Force
    Write-Host "[OK] Loaded preset into $IncludeFile" -ForegroundColor Green
} elseif (-not (Test-Path $IncludeFile)) {
    @"
# NOTHING AUDIO HUB v1.1.4 — Active Parametric EQ Include
# Author: MRSOLDZ.STUDIO
Preamp: 0.0 dB
"@ | Set-Content -Path $IncludeFile -Encoding UTF8
    Write-Host "[OK] Initialized $IncludeFile" -ForegroundColor Green
}

# 3. Grant current user Modify access to nothing_audio_hub.txt so live switching works without elevation
try {
    $acl = Get-Acl $IncludeFile
    $user = [Security.Principal.WindowsIdentity]::GetCurrent().Name
    $rule = New-Object System.Security.AccessControl.FileSystemAccessRule(
        $user,
        "Modify",
        "Allow"
    )
    $acl.SetAccessRule($rule)
    Set-Acl -Path $IncludeFile -AclObject $acl
    Write-Host "[OK] Granted live-sync write permission on $IncludeFile for $user" -ForegroundColor Green
} catch {
    Write-Warning "Could not update ACL on $IncludeFile ($($_.Exception.Message)). Re-run as Administrator if live sync reports access denied."
}

# 4. Idempotently add Include: nothing_audio_hub.txt to config.txt
$existingLines = Get-Content $MainConfig
$alreadyIncluded = $existingLines | Where-Object { $_.Trim() -ieq $IncludeDirective }
if (-not $alreadyIncluded) {
    Add-Content -Path $MainConfig -Value "" -Encoding UTF8
    Add-Content -Path $MainConfig -Value $ManagedComment -Encoding UTF8
    Add-Content -Path $MainConfig -Value $IncludeDirective -Encoding UTF8
    Write-Host "[OK] Added '$IncludeDirective' to $MainConfig" -ForegroundColor Green
} else {
    Write-Host "[OK] '$IncludeDirective' is already active in $MainConfig" -ForegroundColor Green
}

Write-Host "`nBridge ready. Equalizer APO will apply NOTHING AUDIO HUB presets instantaneously over Bluetooth, USB-C, and 3.5mm." -ForegroundColor Cyan
