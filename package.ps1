param([switch]$SourceOnly,[string]$ReleaseDirectory='release')
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
if($ReleaseDirectory -notmatch '^[A-Za-z0-9][A-Za-z0-9._-]*$'){throw '发布目录必须是项目内的单层目录名称。'}
$releaseOutput=Join-Path $PSScriptRoot $ReleaseDirectory
$version = '7.7.7-Active-Sampling'
$dest = Join-Path $PSScriptRoot "dist-v$version"
$windows = Join-Path $dest "LittleDragonQuotaPet-Windows-v$version"
$source = Join-Path $dest "LittleDragonQuotaPet-Source-v$version"
if(!(Test-Path (Join-Path $releaseOutput 'LittleDragonQuotaPet.exe'))){throw '请先运行 build.ps1 完整构建与测试，并传入相同的 ReleaseDirectory。'}
$exeVersion=[Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $releaseOutput 'LittleDragonQuotaPet.exe')).FileVersion
if($exeVersion -ne '7.7.7.0'){throw "发布EXE版本错误：$exeVersion"}
$packageFolders=if($SourceOnly){@($source)}else{@($windows,$source)}
# Fail before deleting anything when a running release locks its executable.
if(!$SourceOnly -and (Test-Path -LiteralPath (Join-Path $windows 'LittleDragonQuotaPet.exe'))){
    $probePath=Join-Path $windows 'LittleDragonQuotaPet.exe'
    try{$packageProbe=[IO.File]::Open($probePath,[IO.FileMode]::Open,[IO.FileAccess]::ReadWrite,[IO.FileShare]::Read);$packageProbe.Dispose()}
    catch{throw '当前发布目录的EXE被运行程序占用，尚未修改发布目录；退出该桌宠后重试，或使用 -SourceOnly 仅更新源码包。'}
}
foreach($folder in $packageFolders){
    if(Test-Path -LiteralPath $folder){Remove-Item -LiteralPath $folder -Recurse -Force}
    New-Item -ItemType Directory -Path $folder -Force | Out-Null
}
Copy-Item README.md,PROJECT-HANDOVER.md,CLEANUP-SUMMARY.md,ART-SOURCES.md,THIRD-PARTY-NOTICES.txt,TOKEN-USAGE-API.md -Destination $releaseOutput -Force
if(!$SourceOnly){Copy-Item (Join-Path $releaseOutput '*') $windows -Recurse -Force}
$sourceFiles = @('App.config','app.manifest','Preview.cmd','THIRD-PARTY-NOTICES.txt','TOKEN-USAGE-API.md','build.ps1','package.ps1','prepare-art.py','prepare-motion60.py','prepare-icon.py','icon-source.png','pet.png','pet.ico','pet-icon.png','README.md','PROJECT-HANDOVER.md','CLEANUP-SUMMARY.md','ART-SOURCES.md')
$sourceFiles += @('measure-motion-bounds.py','motion-bounds.json')
$sourceFiles += @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' -File | Sort-Object Name | ForEach-Object {$_.Name})
foreach ($file in $sourceFiles) { Copy-Item -LiteralPath $file -Destination $source -Force }
foreach($assetDirectory in @('art','fonts')){Copy-Item -LiteralPath $assetDirectory -Destination $source -Recurse}
Add-Type -AssemblyName System.IO.Compression.FileSystem
foreach ($folder in $packageFolders) {
    $zipPath=$folder+'.zip'
    if(Test-Path -LiteralPath $zipPath){Remove-Item -LiteralPath $zipPath -Force}
    [IO.Compression.ZipFile]::CreateFromDirectory($folder,$zipPath,[IO.Compression.CompressionLevel]::Optimal,$true)
}
# Verify every file against its original and archive entry, including config, executable,
# source, tests, asset metadata, all animation frames, font files and font licenses.
foreach ($folder in $packageFolders) {
    $zip = [IO.Compression.ZipFile]::OpenRead($folder + '.zip')
    try {
        $files=@(Get-ChildItem -LiteralPath $folder -File -Recurse)
        foreach($file in $files){
            $relative=$file.FullName.Substring($folder.Length+1).Replace('\','/')
            $entry=$zip.GetEntry((Split-Path $folder -Leaf)+'/'+$relative)
            if(!$entry -or $entry.Length -ne $file.Length){throw "发布包缺失或尺寸不符：$relative"}
            $original=if($folder -eq $windows){Join-Path $releaseOutput $relative}else{Join-Path $PSScriptRoot $relative}
            $expected=(Get-FileHash -LiteralPath $original -Algorithm SHA256).Hash
            if((Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash -ne $expected){throw "发布目录内容不符：$relative"}
            $sha=[Security.Cryptography.SHA256]::Create();$stream=$entry.Open()
            try{$hash=[BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','')}
            finally{$stream.Dispose();$sha.Dispose()}
            if($hash -ne $expected){throw "ZIP校验失败：$relative"}
        }
        foreach($required in @('LittleDragonQuotaPet.exe','LittleDragonQuotaPet.exe.config','pet.png','README.md')){
            if($folder -eq $windows -and !(Test-Path -LiteralPath (Join-Path $folder $required))){throw "缺少运行文件：$required"}
        }
        Write-Host ('Verified '+(Split-Path $folder -Leaf)+': '+$files.Count+' files; all SHA-256 checks passed')
    } finally { $zip.Dispose() }
}
Get-Item @($packageFolders | ForEach-Object {$_+'.zip'}) | Select-Object Name,Length
