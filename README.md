<div align="center">

<img src="docs/assets/brisa-icon.png" width="128" height="128" alt="Icono de Brisa">

# Brisa

### Descargas de video y audio para Windows x64

Pega enlaces individuales o playlists y sigue todo desde una cola visual, con lotes, recuperación y hasta 25 descargas en paralelo.

**Portátil o instalación por usuario** · Sin permisos de administrador

**Español** · [English](#english)

[![CI](https://github.com/Sinhuetl26/Brisa/actions/workflows/ci.yml/badge.svg)](https://github.com/Sinhuetl26/Brisa/actions/workflows/ci.yml)
[![Última versión](https://img.shields.io/github/v/release/Sinhuetl26/Brisa?label=versi%C3%B3n&color=0f766e&logo=github)](https://github.com/Sinhuetl26/Brisa/releases/latest)
[![Licencia MIT](https://img.shields.io/badge/licencia-MIT-0f766e)](LICENSE)
[![Windows x64](https://img.shields.io/badge/Windows-x64-0f766e?logo=windows&logoColor=white)](#requisitos)

**[Descargar para Windows x64](https://github.com/Sinhuetl26/Brisa/releases/latest/download/Brisa.exe)** · [Versiones](https://github.com/Sinhuetl26/Brisa/releases) · [Desarrollo](docs/desarrollo.md)

</div>

## Capturas

<div align="center">

<img src="docs/assets/brisa-demo-oscuro.gif" width="72%" alt="Demostración de Brisa en modo oscuro: cola de descargas, progreso y recuperación de un archivo ausente">

<sub>Demostración acelerada con clips sintéticos locales · Accelerated demo using local synthetic clips</sub>

<br>
<br>

<a href="docs/assets/brisa-cola-oscuro.png"><img src="docs/assets/brisa-cola-oscuro.png" width="49%" alt="Cola de Brisa en modo oscuro con seis de siete pistas presentes y una descarga en curso al 83 %"></a>
<a href="docs/assets/brisa-archivo-ausente.png"><img src="docs/assets/brisa-archivo-ausente.png" width="49%" alt="Brisa en modo oscuro mostrando una pista ausente y la opción de comprobar archivos"></a>

<sub>Cola y recuperación de archivos con clips sintéticos locales · Queue and file recovery using local synthetic clips</sub>

</div>

## Español

### Funciones

- **Lotes y playlists.** Pega enlaces individuales o playlists y revisa las coincidencias antes de descargar. Puedes elegir por origen o por pista y ajustar formato, calidad, carpeta y límite de descargas desde la cola.

- **Cola persistente.** Filtra por estado sin cambiar la selección. Si una descarga se interrumpe, una pista puede empezar de nuevo al retomar; quitar una fila conserva el archivo.

- **Hasta 25 descargas en paralelo.** Ajusta el límite global de 1 a 25. El modo Equilibrado usa 10.

- **Recuperación y comprobación.** Selecciona una pista ausente para recuperarla. Si Brisa no puede leer la carpeta, restablece el acceso y vuelve a comprobar. La comprobación no garantiza la integridad del contenido.

- **Errores claros.** Los detalles de la fila separan problemas de disco y de red. Brisa limita los reintentos temporales y, ante un error 403 genérico, pide revisar tus permisos antes de un único reintento manual.

- **Orden original.** Los MP3 nuevos de playlists conservan su posición en el nombre y en la etiqueta de pista, incluido el total cuando se conoce. Omitir una pista deja su número libre.

- **Acciones rápidas.** Usa los botones de cada fila o el menú del origen. Con una fila enfocada, F2 muestra los detalles, Supr pide confirmación antes de quitarla y Ctrl+L lleva a los enlaces.

- **Temas e idiomas.** Temas Claro, Oscuro y Sistema. Interfaz en español, inglés, chino simplificado, alemán, francés y portugués.

### Descarga e instalación

**[Descargar Brisa para Windows x64](https://github.com/Sinhuetl26/Brisa/releases/latest/download/Brisa.exe)** · [Todas las versiones](https://github.com/Sinhuetl26/Brisa/releases) · [Notas de la versión 1.2.2](docs/releases/1.2.2.md)

1. Descarga `Brisa.exe` y ábrelo.
2. Elige si quieres usarlo en **modo portátil** o agregarlo al **menú Inicio** para tu usuario.
3. La primera vez necesita conexión a internet para preparar sus componentes.

No requiere permisos de administrador. Si ya usas Brisa en modo portátil, elige **Configuración → Instalar para mí**.

### Requisitos

- Windows x64 con .NET Framework 4.8.
- Conexión a internet en el primer inicio para preparar yt-dlp, FFmpeg y Node.js.

Brisa no requiere permisos de administrador.

### Desarrollo

Las instrucciones para compilar y ejecutar las pruebas locales están en [Desarrollo local · Build and tests](docs/desarrollo.md). El proyecto usa Windows PowerShell 5.1, .NET Framework 4.8 y las herramientas locales de Brisa; no hace falta restaurar paquetes.

```powershell
.\scripts\compilar.ps1
.\tests\test.ps1 -Batch
```

## English

### Features

- **Batches and playlists.** Paste individual links or playlists and review matches before downloading. Choose by source or by track, and adjust format, quality, folder, and the download limit from the queue.

- **Persistent queue.** Filter by status without changing your selection. An interrupted track may restart when you resume; removing a row keeps its file.

- **Up to 25 parallel downloads.** Set the global limit from 1 to 25. Balanced mode runs up to 10 at a time.

- **Recovery and file checks.** Select a missing track to recover it. If Brisa cannot read the folder, restore access and check again. This check does not guarantee media integrity.

- **Clear errors.** Row details separate local storage issues from network problems. Brisa limits temporary retries and, for an ambiguous HTTP 403, asks you to check your permissions before the single manual retry.

- **Original order.** New playlist MP3s keep their position in the filename and track tag, including the total when known. Skipping tracks preserves gaps.

- **Quick actions.** Use row buttons or the source menu. With a row focused, F2 shows details, Delete asks for confirmation before removal, and Ctrl+L focuses the link field.

- **Themes and languages.** Light, Dark, and System themes. Available in Spanish, English, Simplified Chinese, German, French, and Portuguese.

### Download and installation

**[Download Brisa for Windows x64](https://github.com/Sinhuetl26/Brisa/releases/latest/download/Brisa.exe)** · [All releases](https://github.com/Sinhuetl26/Brisa/releases) · [1.2.2 release notes](docs/releases/1.2.2.md)

1. Download `Brisa.exe` and open it.
2. Choose **portable mode** or add it to the **Start menu** for your account.
3. Internet access is required on first launch to set up its components.

No administrator access is required. If you already use portable mode, choose **Settings → Install for me**.

### Requirements

- Windows x64 with .NET Framework 4.8.
- Internet access on first launch to set up yt-dlp, FFmpeg, and Node.js.

Brisa does not require administrator permissions.

### Development

Build and test instructions are in [Local development · Build and tests](docs/desarrollo.md). The project uses Windows PowerShell 5.1, .NET Framework 4.8, and Brisa's local tools; no package restore is needed.

```powershell
.\scripts\compilar.ps1
.\tests\test.ps1 -Batch
```

## Créditos y licencia

Brisa se apoya en [yt-dlp](https://github.com/yt-dlp/yt-dlp), [FFmpeg](https://ffmpeg.org/) y [Node.js](https://nodejs.org/). Las pruebas locales con clips sintéticos no cubren todas las plataformas. Descarga solo contenido que tengas permiso de guardar.

Brisa builds on the same tools. Local tests with synthetic clips do not cover every platform. Only download content you have permission to save.

MIT © 2026 Sinhue Buenrostro. Ver [LICENSE](LICENSE) · See [LICENSE](LICENSE).
