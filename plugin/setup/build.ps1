# インストーラー（exe）を作る。Windows付属のC#コンパイラーだけで動く。
# 使い方: 配布用のZIPを展開し、そのフォルダーを -From に渡す
#   powershell -ExecutionPolicy Bypass -File build.ps1 -From <展開したフォルダー> -Out <作るexe>
param([Parameter(Mandatory)][string]$From, [Parameter(Mandatory)][string]$Out,
    [string[]]$Fonts = @("KuntenUDMincho-Regular.ttf`t訓点UD明朝", "KuntenUDGothic-Regular.ttf`t訓点UDゴシック"))
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$csc = Join-Path ([Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory()) 'csc.exe'
$work = Join-Path ([IO.Path]::GetTempPath()) "kunten-setup-$PID"
New-Item -ItemType Directory -Force $work | Out-Null
function Compile($exe, $more) {
    $refs = 'System.Core', 'System.Drawing', 'System.Windows.Forms', 'System.IO.Compression' | ForEach-Object { "/r:$_.dll" }
    & $csc /nologo /target:winexe /optimize+ /codepage:65001 /warnaserror+ "/out:$exe" "/win32icon:$PSScriptRoot\app.ico" "/win32manifest:$PSScriptRoot\app.manifest" $refs $more "$PSScriptRoot\Setup.cs"
    if ($LASTEXITCODE) { throw "作れなかった: $exe" }
}
try {
    Compile "$work\KuntenUninstall.exe" @('/define:UNINSTALL')
    $zip = [IO.Compression.ZipFile]::Open("$work\payload.zip", 'Create')
    function Put($file, $name) { [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $file, $name, 'Optimal') }
    Put "$work\KuntenUninstall.exe" 'KuntenUninstall.exe'
    Put "$From\plugin\KuntenWord.dll" 'KuntenWord.dll'; Put "$From\plugin\取説.pdf" '取説.pdf'; Put "$From\README.txt" 'README.txt'
    # 許諾の文は「ライセンス」の中に、ZIPと同じ並びで置く
    Put "$From\ライセンスについて.txt" 'ライセンス/ライセンスについて.txt'; Put "$From\plugin\LICENSE.txt" 'ライセンス/plugin/LICENSE.txt'
    Get-ChildItem "$From\fonts\*.txt" | ForEach-Object { Put $_.FullName "ライセンス/fonts/$($_.Name)" }
    [IO.File]::WriteAllLines("$work\files.txt", $Fonts); Put "$work\files.txt" 'fonts/files.txt'
    foreach ($f in $Fonts) { $n = $f.Split("`t")[0]; Put "$From\fonts\$n" "fonts/$n" }
    $zip.Dispose()
    Compile $Out @("/resource:$work\payload.zip,payload")
    "$Out $((Get-Item $Out).Length) バイト"
} finally { Remove-Item $work -Recurse -Force }
