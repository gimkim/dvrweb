#requires -Version 7.0
[CmdletBinding()]
param(
 [string]$AndroidSdk='C:\Program Files (x86)\Android\android-sdk',
 [string]$JavaSdk='C:\Program Files (x86)\Android\openjdk\jdk-17.0.14'
)
$ErrorActionPreference='Stop'
$taskRepo=Split-Path $PSScriptRoot -Parent
$taskOutput=Join-Path $taskRepo 'artifacts\native-android-deps'
[IO.Directory]::CreateDirectory($taskOutput)|Out-Null
$taskLock=$null
for($taskAttempt=0;$taskAttempt -lt 300;$taskAttempt++){
 try{$taskLock=[IO.File]::Open((Join-Path $taskOutput '.prepare.lock'),'OpenOrCreate','ReadWrite','None');break}catch{Start-Sleep -Milliseconds 100}
}
if($null -eq $taskLock){throw 'Another native WebRTC dependency preparation has not completed.'}
try{
$taskAar=Join-Path $taskOutput 'webrtc.aar'
$taskVersion='150.7871.04'
$taskHash='1872DDA4E3BF7D6EA6F7C6E11861332081C57081A1E62FC82FAB72415C69C84C'
if(!(Test-Path -LiteralPath $taskAar)){
 $taskTemporary=$taskAar+'.download'
 Invoke-WebRequest "https://repo.maven.apache.org/maven2/io/github/webrtc-sdk/android/$taskVersion/android-$taskVersion.aar" -OutFile $taskTemporary
 if((Get-FileHash -LiteralPath $taskTemporary).Hash -ne $taskHash){throw 'WebRTC download SHA256 mismatch'}
 Move-Item -LiteralPath $taskTemporary -Destination $taskAar
}
if((Get-FileHash -LiteralPath $taskAar).Hash -ne $taskHash){throw 'WebRTC AAR SHA256 mismatch'}
$taskLicenseCommit='1d6a68a74162d3f218f9681d49c6b5eef8f02800'
foreach($taskNotice in @(
 @{Name='webrtc-NOTICES.txt';Path='Licenses/WEBRTC.md';Hash='D1F9382C6878AC024155FD6D44A5977329108BB8B0A01CEA40E4A2F1D7DE252E'},
 @{Name='webrtc-sdk-LICENSE.txt';Path='LICENSE';Hash='E6B282FE6C0FB353928923470457F31B44CBAB203EFFD60C0CDE4A5BB96C8AEC'}
)){
 $taskNoticeFile=Join-Path $taskOutput $taskNotice.Name
 if(!(Test-Path -LiteralPath $taskNoticeFile)){Invoke-WebRequest "https://raw.githubusercontent.com/webrtc-sdk/android/$taskLicenseCommit/$($taskNotice.Path)" -OutFile $taskNoticeFile}
 if((Get-FileHash -LiteralPath $taskNoticeFile).Hash -ne $taskNotice.Hash){throw 'Native WebRTC notice SHA256 mismatch'}
}
$taskSource=Join-Path $taskRepo 'src\GimDvr.Android\NativePlayer\Java'
$taskJar=Join-Path $taskOutput 'gimdvr-rtc.jar'
$taskApiJar=Join-Path $taskOutput 'gimdvr-rtc-api.jar'
$taskSources=@(Get-ChildItem -LiteralPath $taskSource -Filter '*.java' -Recurse -File)
if((Test-Path -LiteralPath $taskJar)-and(Test-Path -LiteralPath $taskApiJar)-and!($taskSources|Where-Object LastWriteTimeUtc -gt (Get-Item -LiteralPath $taskJar).LastWriteTimeUtc)){return}
$taskZip=[IO.Compression.ZipFile]::OpenRead($taskAar)
try{[IO.Compression.ZipFileExtensions]::ExtractToFile($taskZip.GetEntry('classes.jar'),(Join-Path $taskOutput 'classes.jar'),$true)}finally{$taskZip.Dispose()}
$taskClasses=Join-Path $taskOutput ('facade-classes-'+[Guid]::NewGuid().ToString('N'));[IO.Directory]::CreateDirectory($taskClasses)|Out-Null
$taskClasspath=(Join-Path $AndroidSdk 'platforms\android-36\android.jar')+';'+(Join-Path $taskOutput 'classes.jar')
& (Join-Path $JavaSdk 'bin\javac.exe') -encoding UTF-8 --release 8 -classpath $taskClasspath -d $taskClasses @($taskSources.FullName)
if($LASTEXITCODE -ne 0){throw 'Native WebRTC facade Java compilation failed'}
& (Join-Path $JavaSdk 'bin\jar.exe') cf $taskJar -C $taskClasses .
if($LASTEXITCODE -ne 0){throw 'Native WebRTC facade packaging failed'}
# Bind only the public Android/string/byte[] surface. Implementation and upstream
# types remain Java-only, while the full facade jar is packaged once at runtime.
& (Join-Path $JavaSdk 'bin\jar.exe') cf $taskApiJar -C $taskClasses net/gimgim/nativeplayer/RtcView.class -C $taskClasses net/gimgim/nativeplayer/RtcListener.class
if($LASTEXITCODE -ne 0){throw 'Native WebRTC API packaging failed'}
Write-Output "Prepared native WebRTC $taskVersion (SHA256 verified)."
}finally{$taskLock.Dispose()}
