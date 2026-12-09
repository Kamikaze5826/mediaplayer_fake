$ErrorActionPreference = 'Stop'
$workspace = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$source = Join-Path $PSScriptRoot 'Launcher.cs'
$icon = Join-Path $PSScriptRoot 'Disc.ico'
$output = Join-Path $workspace 'Mở Âm Ảnh.exe'

if (!(Test-Path -LiteralPath $compiler)) {
    throw 'Khong tim thay trinh bien dich .NET Framework x64 di kem Windows.'
}

& $compiler '/nologo' '/target:winexe' '/platform:x64' '/optimize+' '/codepage:65001' "/win32icon:$icon" "/out:$output" $source
if ($LASTEXITCODE -ne 0) {
    throw 'Khong tao duoc tep mo Am Anh.'
}
Write-Output $output
