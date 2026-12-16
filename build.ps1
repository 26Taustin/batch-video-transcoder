$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $compiler /nologo /target:winexe /platform:x64 /optimize+ /utf8output /win32manifest:"$PSScriptRoot\app.manifest" /out:"$PSScriptRoot\视频批量转码助手.exe" /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Web.Extensions.dll "$PSScriptRoot\Core.cs" "$PSScriptRoot\MainForm.cs" "$PSScriptRoot\Program.cs" "$PSScriptRoot\Tests.cs" "$PSScriptRoot\LayoutTests.cs"
if ($LASTEXITCODE -ne 0) { throw '编译失败' }
Write-Output 'Build OK'
