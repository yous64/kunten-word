# アドイン（KuntenWord.dll）を作る。Windows付属の機能だけで動く。 使い方: powershell -ExecutionPolicy Bypass -File plugin\src\build.ps1
param([string]$Out = (Split-Path -Parent $PSScriptRoot))
$ErrorActionPreference = 'Stop'
$files = @('Rules.cs', 'Import.cs', 'Com.cs', 'WordOps.cs', 'Box.cs', 'Dialogs.cs', 'AddIn.cs') | ForEach-Object { Join-Path $PSScriptRoot $_ }
New-Item -ItemType Directory -Force $Out | Out-Null
$dll = Join-Path $Out 'KuntenWord.dll'
if (Test-Path $dll) { Remove-Item $dll }
Add-Type -Path $files -OutputAssembly $dll -OutputType Library -ReferencedAssemblies System.Core, Microsoft.CSharp, System.Drawing, System.Windows.Forms
"$dll $((Get-Item $dll).Length) バイト"
