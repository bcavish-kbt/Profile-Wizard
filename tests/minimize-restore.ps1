$ErrorActionPreference='Stop'
& (Join-Path $PSScriptRoot 'prepare-output.ps1')
# Shows the real main window on screen for about two seconds. The test EXE uses the app's manifest with
# asInvoker instead of requireAdministrator so it runs without elevation, and has no .exe.config beside it.
$bin=Join-Path $PSScriptRoot 'bin'
$output=Join-Path $bin 'MinimizeRestoreTests.exe'
$manifest=Join-Path $bin 'MinimizeRestoreTests.manifest'
[IO.File]::WriteAllText($manifest,[IO.File]::ReadAllText((Join-Path $PSScriptRoot '..\app.manifest')).Replace('requireAdministrator','asInvoker'))
Remove-Item -LiteralPath "$output.config" -ErrorAction SilentlyContinue
$sources=@(Get-ChildItem (Join-Path $PSScriptRoot '..\src\*.cs') | ForEach-Object FullName)
& (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe') /nologo /target:winexe /define:CODEC_ZSTD /main:MinimizeRestoreTests "/win32manifest:$manifest" "/out:$output" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Management.dll /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll $sources (Join-Path $PSScriptRoot 'MinimizeRestoreTests.cs')
if($LASTEXITCODE){throw 'Minimize/restore tests did not compile'}
$process=Start-Process -FilePath $output -Wait -PassThru -NoNewWindow -RedirectStandardOutput (Join-Path $bin 'minimize-restore.txt')
Get-Content (Join-Path $bin 'minimize-restore.txt')
if($process.ExitCode){throw 'Minimize/restore tests failed'}
