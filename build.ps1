param([switch]$AppOnly,[string]$ReleaseDirectory='release')
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
if($ReleaseDirectory -notmatch '^[A-Za-z0-9][A-Za-z0-9._-]*$'){throw '发布目录必须是项目内的单层目录名称。'}
$releaseOutput=Join-Path $PSScriptRoot $ReleaseDirectory
$windowsDirectory = [Environment]::GetFolderPath('Windows')
if (!$windowsDirectory) { $windowsDirectory = 'C:\Windows' }
$framework = Join-Path $windowsDirectory 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $framework 'csc.exe'
if (!(Test-Path $csc)) { throw '需要 Windows 64 位 .NET Framework 4.8（包含 C# 编译器）。' }
$wpf = Join-Path $framework 'WPF'
$baseReferences = @('/r:System.dll','/r:System.Core.dll','/r:System.Web.Extensions.dll','/r:System.Security.dll')
$uiReferences = $baseReferences + @('/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Xaml.dll',"/r:$wpf\WindowsBase.dll","/r:$wpf\PresentationCore.dll","/r:$wpf\PresentationFramework.dll")
$dashboardSources = @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter 'Dashboard*.cs' -File | Where-Object { $_.Name -notlike '*Tests.cs' } | Sort-Object Name | ForEach-Object { $_.Name })
$appSources = @('Core.cs','AdminSession.cs','TokenUsage.cs','UsageSessions.cs','ResetReminder.cs','ResetReminderUI.cs','PetFonts.cs','SpeechBubble.cs','PetArt.cs','PetAnimation.cs','PetPlacement.cs','PetMotion.cs','PetUI.cs') + $dashboardSources
foreach($required in @('TokenUsage.cs','TokenUsageTests.cs','DashboardTests.cs')) { if(!(Test-Path -LiteralPath $required)){throw "缺少新版源文件：$required"} }
if(!$dashboardSources.Count){throw '缺少新版 Dashboard 实现。'}
function Compile-Target([string]$output,[string[]]$sources,[string[]]$references,[switch]$Windowed,[switch]$Icon) {
    $arguments = @('/nologo','/platform:anycpu','/optimize+',"/out:$output")
    if($Windowed){$arguments += '/target:winexe'}else{$arguments += '/target:exe'}
    if($Icon){$arguments += @('/resource:pet.ico,QuotaPet.Icon')}
    if($Windowed){$arguments += @('/win32manifest:app.manifest','/win32icon:pet.ico')}
    & $csc @arguments @references @sources
    if($LASTEXITCODE -ne 0){throw "编译失败：$output"}
}
function Run-Check([string]$name,[string[]]$sources,[string[]]$references,[switch]$Icon) {
    Compile-Target -output "$name.exe" -sources $sources -references $references -Icon:$Icon
    & (Join-Path $PSScriptRoot "$name.exe")
    if($LASTEXITCODE -ne 0){throw "测试失败：$name"}
}
New-Item -ItemType Directory -Force $releaseOutput | Out-Null
Compile-Target -output (Join-Path $releaseOutput 'LittleDragonQuotaPet.exe') -sources ($appSources + @('Program.cs')) -references $uiReferences -Windowed -Icon
Copy-Item pet.png,pet.ico,pet-icon.png,README.md,PROJECT-HANDOVER.md,CLEANUP-SUMMARY.md,ART-SOURCES.md,THIRD-PARTY-NOTICES.txt,TOKEN-USAGE-API.md -Destination $releaseOutput -Force
# Synchronize directories to avoid shipping obsolete fonts from an earlier build.
foreach($assetDirectory in @('art','fonts')) {
    $assetDestination=Join-Path $releaseOutput $assetDirectory
    if(Test-Path -LiteralPath $assetDestination){Remove-Item -LiteralPath $assetDestination -Recurse -Force}
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $assetDirectory) -Destination $assetDestination -Recurse
}
Copy-Item App.config (Join-Path $releaseOutput 'LittleDragonQuotaPet.exe.config') -Force
Copy-Item Preview.cmd -Destination $releaseOutput -Force
if($AppOnly){Write-Host '应用编译完成（尚未运行完整测试）。';return}
Run-Check -name 'Tests' -sources @('Core.cs','AdminSession.cs','TokenUsage.cs','UsageSessions.cs','Tests.cs') -references $baseReferences
Run-Check -name 'ActiveSamplingTests' -sources @('Core.cs','AdminSession.cs','TokenUsage.cs','UsageSessions.cs','ActiveSamplingTests.cs') -references $baseReferences
Run-Check -name 'ScopedKeyTests' -sources @('Core.cs','AdminSession.cs','TokenUsage.cs','UsageSessions.cs','ScopedKeyTests.cs') -references $baseReferences
Run-Check -name 'AdminSessionTests' -sources @('Core.cs','AdminSession.cs','TokenUsage.cs','UsageSessions.cs','AdminSessionTests.cs') -references $baseReferences
Run-Check -name 'ResetTests' -sources @('ResetReminder.cs','ResetTests.cs') -references $baseReferences
Run-Check -name 'UsageTests' -sources @('Core.cs','AdminSession.cs','TokenUsage.cs','UsageSessions.cs','UsageTests.cs') -references $baseReferences
Run-Check -name 'TokenUsageTests' -sources @('Core.cs','AdminSession.cs','TokenUsage.cs','UsageSessions.cs','TokenUsageTests.cs') -references $baseReferences
Run-Check -name 'MotionTests' -sources @('PetMotion.cs','MotionTests.cs') -references $baseReferences
Run-Check -name 'PlacementTests' -sources @('PetPlacement.cs','PlacementTests.cs') -references $uiReferences
Run-Check -name 'AnimationTests' -sources @('PetAnimation.cs','AnimationTests.cs') -references $uiReferences
Run-Check -name 'ArtTests' -sources @('PetArt.cs','ArtTests.cs') -references $uiReferences
Run-Check -name 'UITests' -sources ($appSources + @('UITests.cs')) -references $uiReferences -Icon
Run-Check -name 'DashboardTests' -sources ($appSources + @('DashboardTests.cs')) -references $uiReferences -Icon
Run-Check -name 'QuotaSnapshotUITests' -sources ($appSources + @('QuotaSnapshotUITests.cs')) -references $uiReferences -Icon
Run-Check -name 'AdminLoginUITests' -sources ($appSources + @('AdminLoginUITests.cs')) -references $uiReferences -Icon
Run-Check -name 'SecondaryUITests' -sources ($appSources + @('SecondaryUITests.cs')) -references $uiReferences -Icon
Run-Check -name 'ThemeTests' -sources @('DashboardStyles.cs','PetFonts.cs','ThemeTests.cs') -references $uiReferences
Run-Check -name 'FontTests' -sources @('PetFonts.cs','FontTests.cs') -references $uiReferences
$fallbackDir = Join-Path ([IO.Path]::GetTempPath()) ('QuotaPetFontFallback-' + [Guid]::NewGuid().ToString('N'))
try {
    New-Item -ItemType Directory $fallbackDir | Out-Null
    Copy-Item FontTests.exe $fallbackDir
    & (Join-Path $fallbackDir 'FontTests.exe') --fallback
    if ($LASTEXITCODE -ne 0) { throw '缺失字体回退测试失败。' }
} finally { if (Test-Path $fallbackDir) { Remove-Item $fallbackDir -Recurse -Force } }
Run-Check -name 'BubbleTests' -sources @('Core.cs','AdminSession.cs','TokenUsage.cs','UsageSessions.cs','PetFonts.cs','SpeechBubble.cs','BubbleTests.cs') -references $uiReferences
$process = Start-Process -FilePath (Join-Path $releaseOutput 'LittleDragonQuotaPet.exe') -ArgumentList '--smoke-test' -PassThru
if (!$process.WaitForExit(20000)) { throw '发布EXE隔离启动测试超时。' }
if ($process.ExitCode -ne 0) { throw "发布EXE隔离启动测试失败，请查看 $releaseOutput\smoke-error.txt。" }
Copy-Item (Join-Path $releaseOutput 'preview.png') preview.png -Force
Remove-Item (Join-Path $releaseOutput 'preview.png') -Force
if (Test-Path (Join-Path $releaseOutput 'smoke-error.txt')) { Remove-Item (Join-Path $releaseOutput 'smoke-error.txt') -Force }
Write-Host "新版构建、回归测试与发布EXE隔离启动完成，产物在 $releaseOutput 目录。"
