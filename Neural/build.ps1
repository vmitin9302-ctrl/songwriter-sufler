param([string]$app,[string]$build)
$ErrorActionPreference='Stop'
$dest=Join-Path $app 'Neural'
New-Item -ItemType Directory -Force -Path $dest | Out-Null
function Get-CheckedFile([string]$url,[string]$file,[string]$hash) {
    if (!(Test-Path $file) -or (Get-FileHash $file).Hash -ne $hash) {
        curl.exe -fsSL --retry 3 --max-time 240 $url -o $file
        if ($LASTEXITCODE -or (Get-FileHash $file).Hash -ne $hash){throw "Invalid neural runtime file $file"}
    }
}
$zip=Join-Path $build 'neural-python.zip'
Get-CheckedFile 'https://www.python.org/ftp/python/3.12.10/python-3.12.10-embed-amd64.zip' $zip '4acbed6dd1c744b0376e3b1cf57ce906f9dc9e95e68824584c8099a63025a3c3'
Expand-Archive $zip -DestinationPath $dest -Force
@('python312.zip','.','packages') | Set-Content -Encoding ascii "$dest\python312._pth"
# Install on the build host only. Embedded Python has an isolated, read-only search path.
py -3.12 -m pip install --only-binary=:all: --no-compile --disable-pip-version-check --quiet --target "$dest\packages" --require-hashes -r "$PSScriptRoot\requirements-win.lock"
if ($LASTEXITCODE){throw 'Could not stage local speech engines'}
foreach($item in Get-Content "$PSScriptRoot\models.txt"){
    $hash,$url,$path=$item.Split(' ')
    $file=Join-Path $dest $path
    New-Item -ItemType Directory -Force -Path (Split-Path $file) | Out-Null
    Get-CheckedFile $url $file $hash
}
Copy-Item "$PSScriptRoot\recognize.py","$PSScriptRoot\models.txt","$PSScriptRoot\requirements.txt","$PSScriptRoot\requirements-win.lock","$PSScriptRoot\LGPL-3.txt","$PSScriptRoot\GPL-3.txt" $dest
# Keep the upstream notices alongside all packages, including the FFmpeg build shipped by PyAV.
Get-CheckedFile 'https://raw.githubusercontent.com/openai/whisper/main/LICENSE' "$dest\whisper\LICENSE.txt" 'b5d65a59060e68c4ff940e1eddfa6f94b2d68fdf58ed7f4dd57721c997e35e9d'
if ($env:SUFLER_SPEECH_TEST) {
    & "$dest\python.exe" -I -B "$dest\recognize.py" --check $env:SUFLER_SPEECH_TEST
    if ($LASTEXITCODE){throw 'Neural recognition failed'}
}
