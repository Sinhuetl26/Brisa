#requires -Version 5.1
param([switch]$Revision, [string]$Output)
$ErrorActionPreference = 'Stop'
if (!$Output) {
    $relative = if ($Revision) { '..\artifacts\revision\Brisa-Tabla.exe' } else { '..\artifacts\release\Brisa.exe' }
    $Output = Join-Path $PSScriptRoot $relative
}
$Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Output)) | Out-Null
Push-Location -LiteralPath (Join-Path $PSScriptRoot '..\src\Brisa')
try {
    $net = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    $libraries = @('System.Windows.Forms.dll', 'System.Drawing.dll', 'System.Xaml.dll', 'System.Web.Extensions.dll', 'System.IO.Compression.dll', 'System.IO.Compression.FileSystem.dll',
        'WPF\WindowsBase.dll', 'WPF\PresentationCore.dll', 'WPF\PresentationFramework.dll')
    $refs = $libraries | ForEach-Object { '/reference:' + (Join-Path $net $_) }
    if (!(Test-Path -LiteralPath 'brisa.ico')) {
        & powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'icono.ps1')
        if ($LASTEXITCODE) { throw 'Error al generar el icono.' }
    }
    if ($Revision) { $refs += "/define:REVISION" }
    & "$net\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 @refs "/out:$Output" /win32icon:brisa.ico /resource:brisa.ico /resource:Main.xaml /resource:Landscape.xaml /resource:i18n.tsv *.cs
    if ($LASTEXITCODE) { throw 'No se pudo compilar Brisa.' }
    Write-Host (Resolve-Path -LiteralPath $Output)
} finally { Pop-Location }
