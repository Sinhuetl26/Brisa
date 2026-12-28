# Desarrollo en Windows x64

Desde la raíz del repositorio, con Windows PowerShell 5.1, .NET Framework 4.8 y las herramientas locales de Brisa disponibles, ejecuta

    .\scripts\compilar.ps1 -Revision
    .\scripts\compilar.ps1
    .\tests\test.ps1 -Batch

La primera orden crea artifacts\revision\Brisa-Tabla.exe con DatosRevision separado. La segunda genera artifacts\release\Brisa.exe para distribución. El script utiliza el compilador x64 del Framework y carga el XAML en ejecución. Los recursos están en src\Brisa. No hace falta restaurar paquetes. El icono se regenera con scripts\icono.ps1. El actualizador manual de componentes está en scripts\Actualizar.cmd.

Las pruebas de lote generan imágenes en artifacts\evidencia. Para las pruebas de descargas, inicia un servidor nuevo por ejecución con Node.js y las herramientas locales ya instaladas. En una terminal ejecuta

    node.exe .\tests\server.cjs

En otra terminal ejecuta

    $env:BRISA_STRESS_180 = '1'
    .\tests\test.ps1

Las 600 filas usan registros de ensayo y archivos temporales reutilizados. Las descargas de prueba usan clips sintéticos locales. Presente significa que el archivo se pudo abrir y no estaba vacío. No certifica la integridad. La reserva concurrente protege el proceso actual.

## Orden de pistas y diagnóstico

Los MP3 nuevos de playlist llevan TRCK con posición original y, si playlist_count es válido y coherente, total original. Una cola antigua sin total mantiene solo la posición. Los archivos individuales siguen el flujo anterior. El editor trabaja dentro del directorio temporal antes de publicar el archivo. Copia los paquetes sin recodificarlos, conserva los otros marcos y la fecha de modificación. Requiere espacio para una copia temporal adicional. Admite MP3 sin ID3v2 o con ID3v2.3 y v2.4 estándar sin indicadores especiales, hasta 32 MiB de etiqueta. Si el encabezado no es compatible, interrumpe esa pista para evitar dañar los datos.

Los errores temporales tienen dos reintentos automáticos, con esperas de 2 y 4 segundos que se pueden detener. Un 403 genérico queda fuera de la selección masiva. El panel permite un reintento manual por entrada tras confirmar autorización. Cuando el servicio comunica una restricción explícita, se conserva el diagnóstico y la cola sigue con las demás pistas. Las fallas locales tienen una acción específica de carpeta y otra de reintento tras corregir el problema.
