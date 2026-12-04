# Installs dist\MacroPedal.exe to C:\Program Files\Glitxh\MacroPedal and points the Start menu shortcut at it.
# Needs admin (Program Files). Run via:  Start-Process pwsh -Verb RunAs -ArgumentList '-File install.ps1 -StartMenu "<user Start Menu\Programs>"'
param([Parameter(Mandatory)][string]$StartMenu)
$log = Join-Path $PSScriptRoot 'install.log'
try {
    $dest = Join-Path $env:ProgramFiles 'Glitxh\MacroPedal'
    Stop-Process -Name MacroPedal -ErrorAction SilentlyContinue; Start-Sleep 1
    New-Item -ItemType Directory -Force $dest | Out-Null
    Copy-Item (Join-Path $PSScriptRoot 'dist\MacroPedal.exe') $dest -Force
    $exe = Join-Path $dest 'MacroPedal.exe'
    $s = (New-Object -ComObject WScript.Shell).CreateShortcut((Join-Path $StartMenu 'MacroPedal.lnk'))
    $s.TargetPath = $exe; $s.WorkingDirectory = $dest; $s.IconLocation = "$exe,0"; $s.Description = 'PXN pedal and shifter hotkey mapper'; $s.Save()
    "OK installed to $exe" | Set-Content $log
} catch { "FAILED: $_" | Set-Content $log }
