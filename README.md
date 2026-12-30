# Brisa

[![CI](https://github.com/Sinhuetl26/Brisa/actions/workflows/ci.yml/badge.svg)](https://github.com/Sinhuetl26/Brisa/actions/workflows/ci.yml)

[Desarrollo local · Build and tests](docs/desarrollo.md) · [Notas de 1.2.1 · Release notes](docs/releases/1.2.1.md)

[Español](#español) · [English](#english)

## Español

Brisa es una app para Windows que organiza descargas de video MP4 y audio MP3. Pega enlaces individuales o playlists y sigue todo desde una cola visual.

**[Descargar Brisa para Windows x64](https://github.com/Sinhuetl26/Brisa/releases/latest/download/Brisa.exe)**

[Novedades de la versión 1.2.1](https://github.com/Sinhuetl26/Brisa/releases/tag/v1.2.1)

![Brisa en modo oscuro. Selección de siete pistas, descarga y recuperación de un archivo ausente.](docs/assets/brisa-demo-oscuro.gif)

*Versión publicada 1.2.1. Demostración acelerada de la aplicación en Windows con una lista local y clips sintéticos.*


Abre `Brisa.exe` y elige si prefieres usarlo sin instalar o agregarlo al menú Inicio para tu usuario. La primera vez requiere internet para preparar sus componentes. No pide permisos de administrador. Si ya usas Brisa en modo portátil, puedes elegir **Configuración → Instalar para mí**.

- **Lotes.** Pega enlaces y playlists juntos. Elige por origen o por pista y revisa las coincidencias antes de descargar. El formato, la calidad, la carpeta y el límite de descargas están a la vista mientras revisas la cola.
- **Acciones de la tabla.** Usa los botones de cada fila o abre el menú del origen. Con la fila enfocada, F2 muestra los detalles y Supr pide confirmación antes de quitarla. Ctrl+L lleva a los enlaces.
- **Cola guardada.** Filtra por estado sin cambiar la selección. Al retomar, una pista interrumpida puede empezar de nuevo. Quitar una fila conserva el archivo.
- **Comprobar archivos.** Si falta una pista, selecciónala para recuperarla. Si Brisa no puede leer la carpeta, restablece el acceso y vuelve a comprobar. La comprobación no garantiza la integridad del contenido.
- **Orden original.** Los MP3 nuevos de playlists conservan la posición en el nombre y en la etiqueta de pista, incluido el total cuando se conoce. Omitir una pista deja su número libre.
- **Errores.** Abre los detalles de la fila. Brisa limita los reintentos temporales y separa los problemas de disco de los de red. Ante un 403 genérico, comprueba tus permisos antes del único reintento manual.
- **Descargas en paralelo.** Ajusta el límite global de 1 a 25. Equilibrado usa 10.
- **Configuración.** Temas Claro, Oscuro y Sistema. Interfaz en español, inglés, chino simplificado, alemán, francés y portugués.

Las pruebas locales con clips sintéticos no cubren todas las plataformas. Brisa usa [yt-dlp](https://github.com/yt-dlp/yt-dlp), [FFmpeg](https://ffmpeg.org/) y [Node.js](https://nodejs.org/). Descarga solo contenido que tengas permiso de guardar.

## English

Brisa is a Windows app that organizes MP4 video and MP3 audio downloads. Paste individual links or playlists and follow them in a visual queue.

**[Download Brisa for Windows x64](https://github.com/Sinhuetl26/Brisa/releases/latest/download/Brisa.exe)**

Open `Brisa.exe` and choose portable mode or add it to the Start menu for your account. Internet is required on first launch to set up components. No administrator access is required. If you already use portable mode, choose **Settings → Install for me**.

[What's new in 1.2.1](https://github.com/Sinhuetl26/Brisa/releases/tag/v1.2.1) · [Windows demo with local synthetic clips](docs/assets/brisa-demo-oscuro.gif)

- **Batches.** Paste links and playlists together. Select sources or tracks and review matches before downloading. Format, quality, folder and parallel downloads stay visible above the queue.
- **Table actions.** Use row buttons or open the source menu. With a row focused, F2 shows details and Delete asks for confirmation before removal. Ctrl+L focuses the link field.
- **Saved queue.** Filter by status without changing your selection. An interrupted track may restart when you resume. Removing a row keeps its file.
- **Check files.** Select missing tracks to recover them. Restore folder access before checking inaccessible files again. This check cannot guarantee media integrity.
- **Original order.** New playlist MP3s keep their position in the filename and track tag, including the total when known. Skipping tracks preserves gaps.
- **Errors.** Open row details to distinguish local storage issues from network problems. Temporary retries are limited. Check your permissions before the single manual retry for an ambiguous HTTP 403.
- **Parallel downloads.** Set a global limit of 1 to 25. Balanced runs up to 10 at a time.
- **Settings.** Light, Dark, and System themes. Available in Spanish, English, Simplified Chinese, German, French, and Portuguese.

Local tests with synthetic clips do not cover every platform. Brisa uses [yt-dlp](https://github.com/yt-dlp/yt-dlp), [FFmpeg](https://ffmpeg.org/), and [Node.js](https://nodejs.org/). Only download content you have permission to save.

## Licencia · License

MIT © 2026 Sinhue Buenrostro. Ver [LICENSE](LICENSE) · See [LICENSE](LICENSE).
