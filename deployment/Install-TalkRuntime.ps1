#requires -Version 7.0
[CmdletBinding()]
param(
 [string]$BridgePublishDirectory,
 [string]$Eye4NativeDirectory='C:\Program Files (x86)\Eye4\925',
 [string]$Destination='\\gimkim-nas\C\Users\tatsa\web-tools\vstarcam-talk'
)
$ErrorActionPreference='Stop'
$taskRepo=Split-Path $PSScriptRoot -Parent
if(!$BridgePublishDirectory){$BridgePublishDirectory=Join-Path $taskRepo 'artifacts\talk-bridge-publish'}
$taskSource=[IO.Path]::GetFullPath($BridgePublishDirectory)
$taskDestination=[IO.Path]::GetFullPath($Destination)
if(!(Test-Path -LiteralPath (Join-Path $taskSource 'GimDvr.TalkBridge.exe'))){throw 'Publish the self-contained win-x86 talk bridge first.'}
$taskFiles=@('P2PAPI.dll','DevDll_925.dll','PPCS_API.dll','XqP2P_API.dll','libfaad2.dll','avcodec-58.dll','avutil-56.dll','swscale-5.dll','swresample-3.dll')
foreach($taskName in $taskFiles){if(!(Test-Path -LiteralPath (Join-Path $Eye4NativeDirectory $taskName))){throw "Required installed Eye4 file is missing: $taskName"}}
# The runtime belongs outside the served web directory. Install before activating web binaries.
if($taskDestination -match '(?i)[\\/]web[\\/]dvrcam(?:[\\/]|$)'){throw 'Do not install proprietary runtime into the served website.'}
$taskBackup=$null
if(Test-Path -LiteralPath $taskDestination){
 $taskBackup=$taskDestination+'-backup-'+[DateTimeOffset]::Now.ToString('yyyyMMdd-HHmmss')
 [IO.Directory]::CreateDirectory($taskBackup)|Out-Null
 foreach($taskFile in Get-ChildItem -LiteralPath $taskDestination -Recurse -File){
  $taskRelative=[IO.Path]::GetRelativePath($taskDestination,$taskFile.FullName);$taskSave=Join-Path $taskBackup $taskRelative
  [IO.Directory]::CreateDirectory((Split-Path $taskSave -Parent))|Out-Null;Copy-Item -LiteralPath $taskFile.FullName -Destination $taskSave
 }
}
[IO.Directory]::CreateDirectory($taskDestination)|Out-Null
$taskManifest=@()
foreach($taskFile in Get-ChildItem -LiteralPath $taskSource -Recurse -File){
 $taskRelative=[IO.Path]::GetRelativePath($taskSource,$taskFile.FullName)
 $taskTo=Join-Path $taskDestination $taskRelative
 [IO.Directory]::CreateDirectory((Split-Path $taskTo -Parent))|Out-Null
 Copy-Item -LiteralPath $taskFile.FullName -Destination $taskTo -Force
 $taskHash=(Get-FileHash -LiteralPath $taskFile.FullName).Hash
 if((Get-FileHash -LiteralPath $taskTo).Hash -ne $taskHash){throw "Bridge hash mismatch: $taskRelative"}
 $taskManifest+=[pscustomobject]@{file=$taskRelative;sha256=$taskHash}
}
$taskNativeDestination=Join-Path $taskDestination 'native';[IO.Directory]::CreateDirectory($taskNativeDestination)|Out-Null
foreach($taskName in $taskFiles){
 $taskFrom=Join-Path $Eye4NativeDirectory $taskName;$taskTo=Join-Path $taskNativeDestination $taskName
 Copy-Item -LiteralPath $taskFrom -Destination $taskTo -Force
 $taskHash=(Get-FileHash -LiteralPath $taskFrom).Hash
 if((Get-FileHash -LiteralPath $taskTo).Hash -ne $taskHash){throw "Native hash mismatch: $taskName"}
 $taskManifest+=[pscustomobject]@{file=('native/'+$taskName);sha256=$taskHash}
}
$taskManifest|ConvertTo-Json -Depth 3|Set-Content -LiteralPath (Join-Path $taskDestination 'installed-files.json') -Encoding utf8
[pscustomobject]@{destination=$taskDestination;files=$taskManifest.Count;backup=$taskBackup}
