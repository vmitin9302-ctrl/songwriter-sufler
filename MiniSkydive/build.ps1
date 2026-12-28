param(
    [Parameter(Mandatory=$true)][string]$app,
    [Parameter(Mandatory=$true)][string]$build
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

# Published at https://www.python.org/downloads/release/python-31313/
$package = 'python-3.13.13-embed-amd64.zip'
$sha256 = '8766A8775746235E23CF5AEE5027AB1060BB981D93110577ADCF3508AA0CBD55'
$archive = Join-Path $build $package
$destination = Join-Path $app 'MiniSkydive'
New-Item -ItemType Directory -Force -Path $build,$destination | Out-Null
if (!(Test-Path -LiteralPath $archive -PathType Leaf) -or
    (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $sha256) {
    $url = 'https://www.python.org/ftp/python/3.13.13/' + $package
    curl.exe --fail --location --proto '=https' --proto-redir '=https' --retry 3 --max-time 180 --output $archive $url
    if ($LASTEXITCODE -ne 0) { throw 'Cannot download the CPython embeddable runtime' }
}
if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $sha256) {
    throw 'CPython embeddable SHA256 mismatch'
}

# Extract only the local interpreter, its loader dependencies, ctypes and licenses.
# Keep the vendor isolated path file and standard library zip intact.
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [System.IO.Compression.ZipFile]::OpenRead($archive)
try {
    foreach ($name in @(
        'python.exe','python313.dll','python3.dll','python313.zip','python313._pth',
        '_ctypes.pyd','libffi-8.dll','vcruntime140.dll','vcruntime140_1.dll','LICENSE.txt'
    )) {
        $entry = $zip.GetEntry($name)
        if ($null -eq $entry) { throw "Missing embeddable dependency $name" }
        [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, (Join-Path $destination $name), $true)
    }
} finally {
    $zip.Dispose()
}
foreach ($name in @('pointer.py','NOTICE.txt','LICENSE-MiniSkydive.txt')) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination $destination -Force
}
$exe = Join-Path $destination 'python.exe'
$pointer = Join-Path $destination 'pointer.py'
& $exe -I -B $pointer --check
if ($LASTEXITCODE -ne 0) { throw "MiniSkydive offline check failed with exit code $LASTEXITCODE" }
