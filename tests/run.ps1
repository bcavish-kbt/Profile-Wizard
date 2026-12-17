$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$output = Join-Path $PSScriptRoot 'bin'
New-Item -ItemType Directory -Force -Path $output | Out-Null
$coreSources=@(Get-ChildItem (Join-Path $PSScriptRoot '..\src\*.cs') | ForEach-Object FullName)
& $compiler /nologo /target:exe /main:CoreTests "/win32manifest:$PSScriptRoot\test.manifest" "/out:$output\CoreTests.exe" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Management.dll /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll $coreSources (Join-Path $PSScriptRoot 'DomainToolTests.cs') (Join-Path $PSScriptRoot 'CoreTests.cs') (Join-Path $PSScriptRoot 'NextVersionTests.cs') (Join-Path $PSScriptRoot 'ReliabilityTests.cs') (Join-Path $PSScriptRoot 'CloudCaptureTests.cs') (Join-Path $PSScriptRoot 'BundleTests.cs') (Join-Path $PSScriptRoot 'PrinterPresetTests.cs') (Join-Path $PSScriptRoot 'InfPrinterTests.cs') (Join-Path $PSScriptRoot 'StreamingTests.cs') (Join-Path $PSScriptRoot 'GuidedTests.cs')
if ($LASTEXITCODE -ne 0) { throw 'Test compilation failed.' }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot '..\ProfileBridge.exe.config') -Destination (Join-Path $output 'CoreTests.exe.config') -Force
& (Join-Path $output 'CoreTests.exe')
if ($LASTEXITCODE -ne 0) { throw 'Core tests failed.' }

$parseErrors=$null;$tokens=$null
$scriptPath=Join-Path $output 'inf-install-script.ps1'
$ast=[System.Management.Automation.Language.Parser]::ParseFile($scriptPath,[ref]$tokens,[ref]$parseErrors)
if($parseErrors.Count -gt 0){throw ('INF setup script syntax error: '+($parseErrors.Message -join '; '))}
if(@($ast.FindAll({param($node) $node -is [System.Management.Automation.Language.CommandAst] -and $node.GetCommandName() -eq 'Get-Date'},$true)).Count -ne 0){throw 'Queue text escaped its literal and became a command.'}
$assignment=$ast.FindAll({param($node) $node -is [System.Management.Automation.Language.AssignmentStatementAst] -and $node.Left.VariablePath.UserPath -eq 'queue'},$true) | Select-Object -First 1
if($assignment.Right.Expression.Value -ne [IO.File]::ReadAllText((Join-Path $output 'inf-expected-queue.txt'))){throw 'Queue literal did not roundtrip through the PowerShell parser.'}
Write-Host 'PASS generated printer script parses and preserves user input as literal data; nothing was installed.'
