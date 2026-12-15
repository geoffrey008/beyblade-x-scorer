$ErrorActionPreference = "Stop"

$Root = Split-Path -Parent $PSScriptRoot
$Csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$AvrDir = Join-Path $env:USERPROFILE ".platformio\packages\tool-avrdude"
$HexPath = Join-Path $Root ".pio\build\ATtiny412\firmware.hex"
$OutExe = Join-Path $Root "BeybladeX_Flasher.exe"
$SrcCs = Join-Path $PSScriptRoot "Flasher.cs"

if (-not (Test-Path $Csc)) { throw "Missing .NET Framework csc.exe at $Csc" }
if (-not (Test-Path (Join-Path $AvrDir "avrdude.exe"))) { throw "Missing avrdude.exe at $AvrDir" }
if (-not (Test-Path (Join-Path $AvrDir "avrdude.conf"))) { throw "Missing avrdude.conf at $AvrDir" }
if (-not (Test-Path $HexPath)) { throw "Missing firmware.hex at $HexPath. Run 'pio run' first." }

& $Csc `
  /nologo `
  /target:winexe `
  /optimize+ `
  /platform:anycpu `
  /out:"$OutExe" `
  /reference:System.Windows.Forms.dll `
  /reference:System.Drawing.dll `
  /reference:System.Management.dll `
  /resource:"$(Join-Path $AvrDir 'avrdude.exe'),avrdude.exe" `
  /resource:"$(Join-Path $AvrDir 'avrdude.conf'),avrdude.conf" `
  /resource:"$HexPath,firmware.hex" `
  "$SrcCs"

if ($LASTEXITCODE -ne 0) {
  throw "csc.exe failed with exit code $LASTEXITCODE"
}

Get-Item $OutExe | Select-Object Name, Length, LastWriteTime
