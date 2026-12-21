# Brisa

Aplicación de escritorio para Windows que organiza descargas con yt-dlp y FFmpeg. Pega enlaces individuales, elige MP4 o MP3 y revisa el progreso desde una sola cola.

- Límite de descargas simultáneas y opción para cancelar o reintentar.
- Selección de calidad y destino por lote.
- Los archivos existentes no se sobrescriben.
- Acepta enlaces individuales y listas públicas compatibles; agrupa las pistas en carpetas numeradas y en lotes de hasta 20.

## Compilar y usar

Requiere Windows x64 y Windows PowerShell 5.1 con .NET Framework 4.x. Desde la raíz del repositorio:

```powershell
.\codigo\compilar.ps1
.\codigo\preparar.ps1
.\Brisa.exe
```

El segundo paso descarga yt-dlp, FFmpeg y FFprobe por separado, verifica los checksums publicados y los guarda en `%LOCALAPPDATA%\Brisa\tools`. No se incluyen binarios de terceros en este repositorio. Node.js es necesario para las pruebas locales. Usa Brisa solo para contenido que tengas permiso de descargar.

## Prueba local

En una terminal, ejecuta `node .\codigo\pruebas\server.cjs`. En otra, ejecuta `.\codigo\pruebas\test.ps1`. El servidor escucha solo en localhost y sirve un clip sintético; no usa archivos multimedia personales ni depende de YouTube. Las pruebas cubren enlaces válidos y 404, extracción MP3, límite de concurrencia, cancelación, reintentos y una lista local de 23 pistas (20 + 3). La prueba de listas no requiere cuentas ni usa videos de YouTube.

## Créditos

Brisa es la interfaz y la cola de trabajo. Las descargas las realiza [yt-dlp](https://github.com/yt-dlp/yt-dlp) y las conversiones [FFmpeg](https://ffmpeg.org/). Ambas herramientas conservan sus propias licencias.
