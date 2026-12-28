param([switch]$Batch, [string]$Source = (Join-Path $PSScriptRoot '..\src\Brisa'))
$ErrorActionPreference = 'Stop'
$sourcePath = (Resolve-Path -LiteralPath $Source).Path
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$work = New-Item -ItemType Directory -Path (Join-Path $env:TEMP ('BrisaTest-' + [Guid]::NewGuid().ToString('N')))
$exe = Join-Path $work.FullName 'BrisaTest.exe'
$compile = @('/nologo', '/target:exe', '/platform:x64', '/main:Test', '/codepage:65001', "/out:$exe")
foreach ($name in 'System','System.Core','System.Xml','System.Windows.Forms','System.Drawing','System.Xaml','System.Web.Extensions','System.IO.Compression','System.IO.Compression.FileSystem') {
    $compile += "/reference:$framework\$name.dll"
}
foreach ($name in 'WindowsBase','PresentationCore','PresentationFramework') {
    $compile += "/reference:$framework\WPF\$name.dll"
}
foreach ($name in 'Main.xaml','Landscape.xaml','brisa.ico','i18n.tsv') {
    $file = (Resolve-Path -LiteralPath (Join-Path $sourcePath $name)).Path
    $compile += "/resource:$file,$name"
}
$compile += (Get-ChildItem -LiteralPath $sourcePath -File -Filter '*.cs').FullName
if ($Batch) {
    $compile = $compile -replace '/main:Test','/main:BatchTest'
    $compile += Join-Path $PSScriptRoot 'BatchTest.cs'
} else { $compile += Join-Path $PSScriptRoot 'Test.cs' }
& (Join-Path $framework 'csc.exe') @compile
if ($LASTEXITCODE -ne 0) { exit 2 }

if ($Batch) {
    $screens = Join-Path $PSScriptRoot '..\artifacts\evidencia'
    [IO.Directory]::CreateDirectory($screens) | Out-Null
    Push-Location -LiteralPath $screens
    try { & $exe; $result=$LASTEXITCODE } finally { Pop-Location }
    exit $result
}
$response = $null
try {
    $request = [System.Net.HttpWebRequest]::Create('http://127.0.0.1:43829/Prueba.mp4')
    $request.Proxy = $null
    $request.Method = 'HEAD'
    $request.Timeout = 2500
    $response = $request.GetResponse()
    if ($response.StatusCode -ne 200 -or $response.ContentType -ne 'video/mp4' -or $response.ContentLength -lt 1000) {
        throw 'Respuesta no valida de server.cjs.'
    }
} catch {
    [Console]::Error.WriteLine('Inicia en otra terminal node.exe .\tests\server.cjs antes de ejecutar las pruebas.')
    exit 3
} finally {
    if ($response) { $response.Close() }
}
& $exe
exit $LASTEXITCODE
