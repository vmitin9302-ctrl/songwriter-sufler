$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$version=([xml](Get-Content Sufler.csproj -Raw)).Project.PropertyGroup.Version
if (!$version -or !(Select-String -Quiet -SimpleMatch -Pattern $version -Path Setup.iss) -or
    !(Select-String -Quiet -SimpleMatch -Pattern ('version="'+$version+'.0"') -Path app.manifest) -or
    !(Select-String -Quiet -SimpleMatch -Pattern $version -Path Start.txt)) {throw 'Inconsistent application version'}
$ProgressPreference='SilentlyContinue'
$build = Join-Path $PSScriptRoot 'work'
$app = Join-Path $build 'publish'
$dist = Join-Path $PSScriptRoot 'dist'
New-Item -ItemType Directory -Force -Path $app,$dist | Out-Null
# Draw the app icon at build time so the repository stays text-only.
Add-Type -AssemblyName System.Drawing
$bmp = [System.Drawing.Bitmap]::new(256,256)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode='AntiAlias'
$g.Clear([System.Drawing.Color]::Transparent)
$path=[System.Drawing.Drawing2D.GraphicsPath]::new()
$path.AddArc(5,5,96,96,180,90)
$path.AddArc(155,5,96,96,270,90)
$path.AddArc(155,155,96,96,0,90)
$path.AddArc(5,155,96,96,90,90)
$path.CloseFigure()
$gold=[System.Drawing.Color]::FromArgb(246,199,128)
$g.FillPath([System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(26,26,30)),$path)
$g.DrawPath([System.Drawing.Pen]::new($gold,7),$path)
$pen=[System.Drawing.Pen]::new($gold,14)
$pen.StartCap='Round'
$pen.EndCap='Round'
$levels=@(15,39,73,34,63,37,11)
for($n=0;$n -lt 7;$n++){
    $x=44+28*$n
    $g.DrawLine($pen,$x,(128-$levels[$n]),$x,(128+$levels[$n]))
}
$png=[IO.MemoryStream]::new()
$bmp.Save($png,[System.Drawing.Imaging.ImageFormat]::Png)
$ico=[IO.BinaryWriter]::new([IO.File]::Create((Join-Path $PWD 'Sufler.ico')))
$ico.Write([byte[]](0,0,1,0,1,0,0,0,0,0,1,0,32,0))
$ico.Write([int]$png.Length)
$ico.Write([int]22)
$ico.Write($png.ToArray())
$ico.Dispose()
$png.Dispose()
$g.Dispose()
$bmp.Dispose()

dotnet publish Sufler.csproj -r win-x64 --self-contained true -c Release -o $app
if ($LASTEXITCODE) {throw 'Cannot compile for Windows'}
& (Join-Path $PSScriptRoot 'MiniSkydive\build.ps1') -app $app -build $build
if (Test-Path "$app\Rehearsal"){throw 'Use a clean output directory without legacy rehearsal files'}
if (!(Test-Path "$app\SiteMap.tsv")){throw 'Missing site map'}
function Run-SuflerTest([string]$folder,[string]$label,[string]$mode='--smoke-test'){
    $testDir=Join-Path $build $label
    New-Item -ItemType Directory -Force -Path $testDir | Out-Null
    $process=Start-Process -FilePath (Join-Path $folder 'Sufler.exe') -ArgumentList $mode -WorkingDirectory $testDir -PassThru
    if (!$process.WaitForExit(785000)) {$process.Kill();throw "Test timed out at $label"}
    if (Test-Path "$testDir\smoke.txt") {
        Copy-Item "$testDir\smoke.txt" ".\smoke-$label.txt"
        Get-Content "$testDir\smoke.txt"
    }
    if ($process.ExitCode -ne 0 -or !(Test-Path "$testDir\smoke.txt")) {throw "Test failed at $label with code $($process.ExitCode)"}
}
$modelFile = Join-Path $build 'model.zip'
$expected = '961D5FF98A17F4AA6DE69864D0AA71FA5BAC682301D2B5D17A3F24C5C99A46D4'
if (!(Test-Path $modelFile) -or ((Get-FileHash $modelFile).Hash -ne $expected)) {
    curl.exe --fail --location --retry 3 --max-time 210 https://alphacephei.com/vosk/models/vosk-model-small-ru-0.22.zip --output $modelFile
    if ($LASTEXITCODE) {throw 'Cannot download offline language model'}
}
if ((Get-FileHash $modelFile).Hash -ne $expected) {throw 'Model SHA256 mismatch'}
Expand-Archive $modelFile -DestinationPath $build -Force
New-Item -ItemType Directory -Force -Path "$app\model" | Out-Null
Copy-Item "$build\vosk-model-small-ru-0.22\*" "$app\model\" -Recurse -Force
foreach($name in @('model\am\final.mdl','model\graph\HCLr.fst','Sufler.exe','libvosk.dll','Vosk.dll','NAudio.WinMM.dll','coreclr.dll')){
    if (!(Test-Path "$app\$name")) {throw "Missing $name"}
}
Copy-Item 'Start.txt','GPT-Sufler.txt','Primer.txt','THIRD-PARTY.txt' $app
curl.exe --fail --location --retry 3 https://www.apache.org/licenses/LICENSE-2.0.txt --output "$app\Apache-2.0.txt"
if ($LASTEXITCODE -or (Get-FileHash "$app\Apache-2.0.txt").Hash -ne "cfc7749b96f63bd31c3c42b5c471bf756814053e847c10f3eb003417bc523d30" -or !(Select-String "$app\Apache-2.0.txt" -Pattern 'Apache License' -Quiet)) {throw 'Missing license'}

# Build-only test. Do not package the test voice, its runtime or any recordings.
if ($env:GITHUB_ACTIONS -eq 'true') {
    $py=Join-Path $build 'speech-venv\Scripts\python.exe'
    py -3.12 -m venv "$build\speech-venv"
    if ($LASTEXITCODE) {throw 'Cannot set up speech fixture'}
    & $py -m pip install --quiet --disable-pip-version-check --only-binary=:all: piper-tts==1.3.0
    if ($LASTEXITCODE) {throw 'Cannot install test voice generator'}
    $name='ru_RU-dmitri-medium'
    $url="https://huggingface.co/rhasspy/piper-voices/resolve/v1.0.0/ru/ru_RU/dmitri/medium/$name"
    foreach($ext in @('.onnx.json','.onnx')) {
        curl.exe -fsSL --retry 3 --max-time 120 ($url+$ext+'?download=true') -o "$build\$name$ext"
        if ($LASTEXITCODE) {throw "Cannot download test voice $ext"}
    }
    if ((Get-FileHash "$build\$name.onnx").Hash -ne "f073356ebc4bd0f80c5af58df2953a5988bd5bdab1eb38635ce960b071fbefcb" -or
        (Get-FileHash "$build\$name.onnx.json").Hash -ne "667ef3117bc642c2892dff7690d8bdc8ca4228aeaa783b2dc1416df632855e0d") {throw 'Unexpected fixture voice'}
    $env:SUFLER_SPEECH_TEST=Join-Path $build 'greeting.pcm'
    & $py tests/speech.py "$build\$name.onnx" $env:SUFLER_SPEECH_TEST
    if ($LASTEXITCODE) {throw 'Cannot create Russian speech fixture'}
}

if ($env:GITHUB_ACTIONS -eq 'true'){
    $testApp=Join-Path $build 'test-publish'
    dotnet publish Sufler.csproj -r win-x64 --self-contained true -p:BrowserTest=true -c Release -o $testApp
    if ($LASTEXITCODE){throw 'Cannot compile browser tests'}
    Copy-Item "$app\MiniSkydive" "$testApp\MiniSkydive" -Recurse -Force
    Copy-Item ".\tests\browser" "$testApp\fixtures" -Recurse -Force
    Copy-Item "$app\model" "$testApp\model" -Recurse -Force
    $env:SUFLER_TEST_LAYOUT='1'
    try { Run-SuflerTest $testApp 'layout' '--test-layout' }
    finally { Remove-Item Env:SUFLER_TEST_LAYOUT }
    Run-SuflerTest $testApp 'chrome' '--test-chrome'
}

& (Join-Path $PSScriptRoot 'Neural\build.ps1') -app $app -build $build
Set-Content -Path "$app\sufler543.marker" -Value "5.4.3"
Run-SuflerTest $app 'published'
if(Test-Path "$app\smoke.txt"){ throw 'Test log written to wrong directory' }
$compiler='C:\Program Files (x86)\Inno Setup 6\ISCC.exe'
if (!(Test-Path $compiler)) {throw 'Install Inno Setup 6 with Russian language support'}
& $compiler /Qp Setup.iss
if ($LASTEXITCODE) {throw 'Inno Setup failed'}
$exe = Join-Path $dist 'Sufler-Setup.exe'
if ($env:GITHUB_ACTIONS -eq 'true'){
    # Install the verified previous release in an isolated CI user profile.
    $previous=Join-Path $build 'previous.exe'
    curl.exe -fsSL --retry 3 --max-time 180 'https://github.com/vmitin9302-ctrl/songwriter-sufler/releases/download/v5.4.2-34-1/Sufler-Setup.exe' -o $previous
    if ($LASTEXITCODE -or (Get-FileHash $previous).Hash -ne 'd1927ca6f92a440301134ce2b07691514db3632e208dc598106f4d59e49bca6c'){throw 'Unexpected 5.4.2 installer'}
    $priorFolder=Join-Path $env:RUNNER_TEMP 'Старая версия'
    $oldInstall=Start-Process $previous -Wait -PassThru -ArgumentList ('/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /DIR="'+$priorFolder+'"')
    if ($oldInstall.ExitCode -ne 0){throw 'Previous installation failed'}
    $legacy=Join-Path $priorFolder 'Sufler.exe'
    $oldLink=Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'Суфлёр 5.4.2.lnk'
    $hashV5=(Get-FileHash -LiteralPath $legacy).Hash
    $linkV5=(Get-FileHash -LiteralPath $oldLink).Hash
    $oldApp=Join-Path $priorFolder 'Sufler.dll'
    $oldDllHash=(Get-FileHash -LiteralPath $oldApp).Hash
    if (Test-Path "$priorFolder\sufler543.marker"){throw 'Old and new install markers must differ'}
    $checkDir=Join-Path $env:RUNNER_TEMP 'Проверка установки\Суфлёр'
    $install=Start-Process $exe -Wait -PassThru -ArgumentList ('/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /DIR="'+$checkDir+'"')
    if ($install.ExitCode -ne 0) {throw "Installer exit code $($install.ExitCode)"}
    $shortcut=Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'Суфлёр 5.4.3.lnk'
    if (!(Test-Path $shortcut)) {throw 'Shortcut missing'}
    $expectedApp=Join-Path $checkDir 'Sufler.exe'
    Write-Host "Install target is $expectedApp"
    if (!(Test-Path -LiteralPath $expectedApp)) { throw 'Installed executable missing' }
    Run-SuflerTest $checkDir 'installed'
    & "$checkDir\MiniSkydive\python.exe" -I -B "$checkDir\MiniSkydive\pointer.py" --check
    if ($LASTEXITCODE) {throw 'Installed pointer failed its self test'}
    $desktop=(New-Object -ComObject Shell.Application).Namespace((Split-Path $shortcut))
    $item=$desktop.ParseName((Split-Path $shortcut -Leaf))
    $linkPath=$item.ExtendedProperty('System.Link.TargetParsingPath')
    Write-Host "Shortcut shell property $linkPath"
    if (!$linkPath) { $linkPath=$item.GetLink.Path }
    Write-Host "Shortcut target $linkPath"
    if (!(Test-Path -LiteralPath $linkPath -PathType Leaf)) {throw 'Shortcut target missing'}
    if ((Get-FileHash -LiteralPath $linkPath).Hash -ne (Get-FileHash -LiteralPath $expectedApp).Hash) {throw 'Shortcut does not open the installed EXE'}
    Write-Host 'Desktop shortcut OK'
    if ((Get-FileHash -LiteralPath $legacy).Hash -ne $hashV5 -or (Get-FileHash -LiteralPath $oldLink).Hash -ne $linkV5){throw 'Unexpected modification of installation 5.4.2'}
    & "$checkDir\Neural\python.exe" -I -B "$checkDir\Neural\recognize.py" --check $env:SUFLER_SPEECH_TEST
    if ($LASTEXITCODE){throw 'Installed local recognition failed'}
    if ((Get-FileHash -LiteralPath $oldApp).Hash -ne $oldDllHash){throw 'Changed previous installation'}
    if (!(Test-Path "$checkDir\sufler543.marker")){throw 'Missing 5.4.3 install marker'}
    Run-SuflerTest $priorFolder 'legacy'
    Write-Host 'Side-by-side 5.4.2 and 5.4.3 OK'
}
Copy-Item Start.txt $dist
Compress-Archive -LiteralPath @($exe,"$dist\Start.txt","$app\GPT-Sufler.txt","$app\Primer.txt") -CompressionLevel NoCompression -DestinationPath "$dist\Sufler-Windows.zip" -Force
Expand-Archive "$dist\Sufler-Windows.zip" "$build\zip-check" -Force
if ((Get-FileHash "$build\zip-check\Sufler-Setup.exe").Hash -ne (Get-FileHash $exe).Hash){throw 'Broken archive'}
Get-FileHash $exe,"$dist\Sufler-Windows.zip" | ForEach-Object { $_.Hash.ToLowerInvariant() + '  ' + (Split-Path $_.Path -Leaf) } | Tee-Object -FilePath "$dist\SHA256.txt"
