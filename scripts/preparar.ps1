#requires -Version 5.0
# Ejecutar de nuevo para actualizar o reparar los programas de Brisa.
$ErrorActionPreference = 'Stop'
if (($env:PROCESSOR_ARCHITECTURE -ne 'AMD64') -and ($env:PROCESSOR_ARCHITEW6432 -ne 'AMD64')) {
    throw 'Se necesita Windows x64.'
}

$base = Join-Path $env:LOCALAPPDATA 'Brisa'
$tools = Join-Path $base 'tools'
$stage = Join-Path $base ('preparar-' + [Guid]::NewGuid().ToString('N'))
$backupSuffix = '.brisa-old'
$pending = "$tools.pending"
$versionsPath = "$tools.versions"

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

function Write-BrisaAtomic([string]$path, [string]$content) {
    $tmp = "$path.tmp"
    [IO.File]::WriteAllText($tmp, $content, (New-Object System.Text.UTF8Encoding($false)))
    if ([IO.File]::Exists($path)) { [IO.File]::Delete($path) }
    [IO.File]::Move($tmp, $path)
}

function Enter-BrisaLock([string]$directory, [int]$timeoutSeconds) {
    # Bloqueo por archivo: funciona entre sesiones de Windows y lo comparte Bootstrap.cs.
    $lockPath = "$directory.lock"
    $parent = Split-Path -Parent $lockPath
    if ($parent) { [void][IO.Directory]::CreateDirectory($parent) }
    $deadline = [DateTime]::UtcNow.AddSeconds($timeoutSeconds)
    while ($true) {
        try {
            return [IO.File]::Open($lockPath, [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
        } catch [System.IO.IOException] {
            $code = ($_.Exception.HResult -band 0xFFFF)
            if (($code -ne 32) -and ($code -ne 33)) { throw }
            if ([DateTime]::UtcNow -ge $deadline) { throw "Otra instalacion de componentes sigue en curso ($lockPath)." }
            Start-Sleep -Milliseconds 200
        }
    }
}

function Remove-BrisaStaleBackups([string]$directory) {
    foreach ($path in @("$directory.pending.tmp", "$directory.versions.tmp", "$directory.versions$backupSuffix")) {
        if ([IO.File]::Exists($path)) { [IO.File]::Delete($path) }
    }
    if ([IO.Directory]::Exists($directory)) {
        foreach ($file in [IO.Directory]::GetFiles($directory, "*$backupSuffix")) {
            [IO.File]::Delete($file)
        }
    }
}

function Restore-BrisaPending([string]$directory) {
    $journal = "$directory.pending"
    if ([IO.Directory]::Exists($journal)) { throw "La ruta $journal es un directorio." }
    if (-not [IO.File]::Exists($journal)) {
        Remove-BrisaStaleBackups $directory
        return
    }
    $lines = [IO.File]::ReadAllLines($journal)
    if (($lines.Length -lt 2) -or ($lines[0].Trim() -ne '1')) {
        throw "Registro de publicacion pendiente no valido: $journal."
    }
    $manifestExisted = $false
    $entries = New-Object System.Collections.ArrayList
    for ($i = 1; $i -lt $lines.Length; $i++) {
        $line = $lines[$i].Trim()
        if ($line.Length -eq 0) { continue }
        if ($line.StartsWith('manifest ')) {
            $manifestExisted = ($line.Substring(9).Trim() -eq '1')
        } elseif ($line.StartsWith('file ')) {
            $rest = $line.Substring(5)
            $split = $rest.IndexOf(' ')
            if ($split -le 0) { throw "Registro de publicacion pendiente no valido: $journal." }
            $flag = $rest.Substring(0, $split)
            $name = $rest.Substring($split + 1)
            if ((($flag -ne '0') -and ($flag -ne '1')) -or ($name -ne [IO.Path]::GetFileName($name)) -or ($name -eq '.') -or ($name -eq '..')) {
                throw "Registro de publicacion pendiente no valido: $journal."
            }
            [void]$entries.Add([pscustomobject]@{ Name = $name; Existed = ($flag -eq '1') })
        } else {
            throw "Registro de publicacion pendiente no valido: $journal."
        }
    }
    foreach ($entry in $entries) {
        $target = Join-Path $directory $entry.Name
        $backup = "$target$backupSuffix"
        if ([IO.Directory]::Exists($target)) {
            throw "No se puede restaurar $($entry.Name): la ruta $target es un directorio."
        }
        if ($entry.Existed) {
            if ([IO.File]::Exists($backup)) {
                if ([IO.File]::Exists($target)) { [IO.File]::Delete($target) }
                [IO.File]::Move($backup, $target)
            }
        } else {
            if ([IO.File]::Exists($target)) { [IO.File]::Delete($target) }
        }
    }
    $manifest = "$directory.versions"
    $manifestBackup = "$manifest$backupSuffix"
    if ([IO.Directory]::Exists($manifest)) {
        throw "No se puede restaurar el manifiesto: $manifest es un directorio."
    }
    if ($manifestExisted) {
        if ([IO.File]::Exists($manifestBackup)) {
            if ([IO.File]::Exists($manifest)) { [IO.File]::Delete($manifest) }
            [IO.File]::Move($manifestBackup, $manifest)
        }
    } elseif ([IO.File]::Exists($manifest)) {
        [IO.File]::Delete($manifest)
    }
    [IO.File]::Delete($journal)
    Remove-BrisaStaleBackups $directory
}

function Read-BrisaVersions([string]$directory) {
    $result = @{}
    $path = "$directory.versions"
    if ([IO.Directory]::Exists($path)) { throw "La ruta $path es un directorio." }
    if (-not [IO.File]::Exists($path)) { return $result }
    foreach ($line in [IO.File]::ReadAllLines($path)) {
        $trim = $line.Trim()
        if ($trim.Length -eq 0) { continue }
        $index = $trim.IndexOf('=')
        if ($index -le 0) { continue }
        $result[$trim.Substring(0, $index).Trim()] = $trim.Substring($index + 1).Trim()
    }
    return $result
}

function ConvertTo-BrisaVersion([string]$text) {
    if ([string]::IsNullOrWhiteSpace($text)) { return $null }
    try { return [version]$text } catch { return $null }
}

function Test-BrisaNewer([string]$candidate, [string]$current) {
    $a = ConvertTo-BrisaVersion $candidate
    $b = ConvertTo-BrisaVersion $current
    if (($null -eq $a) -or ($null -eq $b)) { return $false }
    return ($a -gt $b)
}

function Publish-BrisaSet([string]$directory, [string]$source, [string[]]$files, [hashtable]$updates) {
    # Publicacion transaccional: diario .pending + respaldo por renombrado + manifiesto .versions.
    [void][IO.Directory]::CreateDirectory($directory)
    $journal = "$directory.pending"
    $manifest = "$directory.versions"
    if ([IO.Directory]::Exists($journal)) { throw "La ruta $journal es un directorio." }
    if ([IO.Directory]::Exists($manifest)) { throw "La ruta $manifest es un directorio." }
    foreach ($name in $files) {
        $target = Join-Path $directory $name
        if ([IO.Directory]::Exists($target)) {
            throw "La ruta $target es un directorio; no se puede publicar $name."
        }
        if (-not [IO.File]::Exists((Join-Path $source $name))) { throw "Falta $name en el area de preparacion." }
    }

    $versions = Read-BrisaVersions $directory
    foreach ($key in $updates.Keys) { $versions[$key] = [string]$updates[$key] }
    $keys = @($versions.Keys | Sort-Object)
    $manifestContent = (($keys | ForEach-Object { "$_=$($versions[$_])" }) -join "`n")
    if ($manifestContent.Length -gt 0) { $manifestContent += "`n" }

    $manifestExisted = [IO.File]::Exists($manifest)
    $existed = @{}
    $journalLines = New-Object System.Collections.ArrayList
    [void]$journalLines.Add('1')
    [void]$journalLines.Add('manifest ' + $(if ($manifestExisted) { '1' } else { '0' }))
    foreach ($name in $files) {
        $present = [IO.File]::Exists((Join-Path $directory $name))
        $existed[$name] = $present
        [void]$journalLines.Add('file ' + $(if ($present) { '1' } else { '0' }) + ' ' + $name)
    }
    Write-BrisaAtomic $journal (($journalLines -join "`n") + "`n")

    try {
        foreach ($name in $files) {
            if ($existed[$name]) {
                $target = Join-Path $directory $name
                [IO.File]::Move($target, "$target$backupSuffix")
            }
        }
        if ($manifestExisted) { [IO.File]::Move($manifest, "$manifest$backupSuffix") }
        foreach ($name in $files) {
            [IO.File]::Move((Join-Path $source $name), (Join-Path $directory $name))
        }
        foreach ($name in $files) {
            $target = Join-Path $directory $name
            if ((-not [IO.File]::Exists($target)) -or [IO.Directory]::Exists($target)) {
                throw "No se pudo verificar $target como archivo."
            }
        }
        Write-BrisaAtomic $manifest $manifestContent
        [IO.File]::Delete($journal)
    } catch {
        $original = $_
        try {
            Restore-BrisaPending $directory
        } catch {
            throw "Fallo al publicar las herramientas y al restaurar las anteriores. Los respaldos quedan en $directory y el registro en $journal. Error original: $($original.Exception.Message). Error de restauracion: $($_.Exception.Message)"
        }
        throw
    }
    Remove-BrisaStaleBackups $directory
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

    $lock = Enter-BrisaLock $tools 600
    try {
        [void][IO.Directory]::CreateDirectory($tools)
        Restore-BrisaPending $tools
        foreach ($name in $files) {
            $dest = Join-Path $tools $name
            if ([IO.Directory]::Exists($dest)) {
                throw "La ruta $dest es un directorio; no se puede instalar $name."
            }
        }
        $installed = Read-BrisaVersions $tools
        $installedYt = if ($installed.ContainsKey('yt-dlp')) { [string]$installed['yt-dlp'] } else { '' }
        $installedFf = if ($installed.ContainsKey('ffmpeg')) { [string]$installed['ffmpeg'] } else { '' }
        if ((Test-BrisaNewer $installedYt $ytTag) -or (Test-BrisaNewer $installedFf $ffVersion)) {
            Write-Host 'Las herramientas instaladas ya son mas recientes; no se reemplazan.'
        } else {
            Publish-BrisaSet $tools $stage $files @{ 'yt-dlp' = $ytTag; 'ffmpeg' = $ffVersion }
            Write-Host "Listo. Archivos verificados e instalados en $tools"
        }
    } finally {
        if ($lock) { $lock.Dispose() }
    }
} finally {
    if (Test-Path -LiteralPath $stage -PathType Container) {
        Remove-Item -LiteralPath $stage -Recurse -Force
    }
}
