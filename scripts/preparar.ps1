#requires -Version 5.0
# Ejecutar de nuevo para actualizar o reparar los programas de Brisa.
$ErrorActionPreference = 'Stop'
if (($env:PROCESSOR_ARCHITECTURE -ne 'AMD64') -and ($env:PROCESSOR_ARCHITEW6432 -ne 'AMD64')) {
    throw 'Se necesita Windows x64.'
}

$base = Join-Path $env:LOCALAPPDATA 'Brisa'
$tools = Join-Path $base 'tools'
$stage = Join-Path $base ('preparar-' + [Guid]::NewGuid().ToString('N'))

function Save-BrisaFile([string]$url, [string]$file) {
    & "$env:SystemRoot\System32\curl.exe" --disable --fail --silent --show-error --location --proto '=https' --proto-redir '=https' --retry 2 --connect-timeout 20 --max-time 900 --output (Join-Path $stage $file) $url
    if ($LASTEXITCODE -ne 0) { throw "Error al descargar $file." }
}

function Resolve-BrisaTag([string]$url, [string]$pattern) {
    $effective = & "$env:SystemRoot\System32\curl.exe" --disable --fail --silent --show-error --location --proto '=https' --proto-redir '=https' --retry 2 --connect-timeout 20 --max-time 60 --head --output NUL --write-out '%{url_effective}' $url
    if ($LASTEXITCODE -ne 0) { throw "Error al consultar $url." }
    if ($effective -notmatch $pattern) { throw "No se pudo resolver la version publicada en $url." }
    return $Matches[1]
}

function Test-BrisaHash([string]$file, [string]$expected) {
    $hash = Get-FileHash -LiteralPath (Join-Path $stage $file) -Algorithm SHA256
    if ($hash.Hash -ne $expected) { throw "SHA-256 incorrecto para $file. Vuelve a ejecutar preparar.ps1." }
}

try {
    [void][IO.Directory]::CreateDirectory($stage)
    # Resolver cada version una sola vez y descargar checksum y binario de URLs inmutables.
    $ytTag = Resolve-BrisaTag 'https://github.com/yt-dlp/yt-dlp/releases/latest' '^https://github\.com/yt-dlp/yt-dlp/releases/tag/([0-9A-Za-z._-]+)/?$'
    $yt = "https://github.com/yt-dlp/yt-dlp/releases/download/$ytTag"
    Save-BrisaFile 'https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip.ver' 'ffmpeg.ver'
    $ffVersion = (Get-Content -LiteralPath (Join-Path $stage 'ffmpeg.ver') -Raw).Trim()
    if ($ffVersion -notmatch '^[0-9]+(\.[0-9]+)*$') { throw 'Falta la version de FFmpeg.' }
    $ff = "https://www.gyan.dev/ffmpeg/builds/packages/ffmpeg-$ffVersion-essentials_build.zip"

    Write-Host "Descargando yt-dlp $ytTag..."
    Save-BrisaFile "$yt/SHA2-256SUMS" 'SHA2-256SUMS'
    $sums = Get-Content -LiteralPath (Join-Path $stage 'SHA2-256SUMS') -Raw
    if ($sums -notmatch '(?m)^([a-f0-9]{64})\s+\*?yt-dlp\.exe\r?$') { throw 'Falta el SHA-256 de yt-dlp.' }
    $ytHash = $Matches[1]
    Save-BrisaFile "$yt/yt-dlp.exe" 'yt-dlp.exe'
    Test-BrisaHash 'yt-dlp.exe' $ytHash

    Write-Host "Descargando FFmpeg $ffVersion y FFprobe..."
    Save-BrisaFile "$ff.sha256" 'ffmpeg.sha256'
    $ffHash = (Get-Content -LiteralPath (Join-Path $stage 'ffmpeg.sha256') -Raw).Trim()
    if ($ffHash -notmatch '^[a-f0-9]{64}$') { throw 'Falta el SHA-256 de FFmpeg.' }
    Save-BrisaFile $ff 'ffmpeg.zip'
    Test-BrisaHash 'ffmpeg.zip' $ffHash

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::OpenRead((Join-Path $stage 'ffmpeg.zip'))
    $entries = @{ 'ffmpeg.exe' = 'ffmpeg.exe'; 'ffprobe.exe' = 'ffprobe.exe'; 'LICENSE' = 'FFmpeg-LICENSE.txt' }
    try {
        foreach ($entry in $archive.Entries) {
            if ($entries.ContainsKey($entry.Name)) {
                $dest = Join-Path $stage $entries[$entry.Name]
                [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $dest)
            }
        }
    } finally {
        $archive.Dispose()
    }

    $files = @('yt-dlp.exe', 'ffmpeg.exe', 'ffprobe.exe', 'FFmpeg-LICENSE.txt')
    foreach ($name in $files) {
        if (-not (Test-Path -LiteralPath (Join-Path $stage $name) -PathType Leaf)) { throw "Falta $name." }
    }
    [void][IO.Directory]::CreateDirectory($tools)
    # Serializar instalaciones para que dos ejecuciones simultaneas no mezclen archivos.
    $mutex = New-Object System.Threading.Mutex($false, 'Local\Brisa-preparar')
    $locked = $false
    try {
        try {
            $locked = $mutex.WaitOne(600000)
        } catch [System.Threading.AbandonedMutexException] {
            $locked = $true
        }
        if (-not $locked) { throw 'Otra instalacion de Brisa sigue en curso.' }

        # Respaldar los archivos actuales y restaurarlos si falla la publicacion de la pareja.
        $backup = Join-Path $stage 'backup'
        [void][IO.Directory]::CreateDirectory($backup)
        $previous = @()
        foreach ($name in $files) {
            $dest = Join-Path $tools $name
            if (Test-Path -LiteralPath $dest -PathType Leaf) {
                Copy-Item -LiteralPath $dest -Destination (Join-Path $backup $name) -Force
                $previous += $name
            }
        }
        $installed = @()
        try {
            foreach ($name in $files) {
                Move-Item -LiteralPath (Join-Path $stage $name) -Destination (Join-Path $tools $name) -Force
                $installed += $name
            }
        } catch {
            foreach ($name in $installed) {
                Remove-Item -LiteralPath (Join-Path $tools $name) -Force -ErrorAction SilentlyContinue
            }
            foreach ($name in $previous) {
                Move-Item -LiteralPath (Join-Path $backup $name) -Destination (Join-Path $tools $name) -Force -ErrorAction SilentlyContinue
            }
            throw
        }
    } finally {
        if ($locked) { $mutex.ReleaseMutex() }
        $mutex.Dispose()
    }
    Write-Host "Listo. Archivos verificados e instalados en $tools"
} finally {
    if (Test-Path -LiteralPath $stage -PathType Container) {
        Remove-Item -LiteralPath $stage -Recurse -Force
    }
}
