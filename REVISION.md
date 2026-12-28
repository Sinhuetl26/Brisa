# Brisa compacta en Windows

Desde codigo, con PowerShell y las herramientas de Brisa disponibles, ejecutar

    .\compilar.ps1 -Revision -Output ..\Brisa-Revision.exe
    .\pruebas\test.ps1 -Batch

La revisión guarda preferencias y cola en DatosRevision junto al ejecutable. Usa las herramientas locales. Elegir una carpeta de prueba antes de descargar. La compilación normal omite -Revision.

Para la prueba completa, iniciar node.exe .\pruebas\server.cjs desde codigo. En otra terminal, también desde codigo, ejecutar

    $env:BRISA_STRESS_180 = '1'
    .\pruebas\test.ps1

La prueba de 600 filas usa registros de ensayo y archivos locales reutilizados. La prueba de formatos usa el servidor local y ffprobe.

Detener interrumpe la transferencia. Retomar puede reiniciar la pista. Presente indica que el archivo se pudo abrir y no estaba vacío. No certifica la integridad del contenido. Si la carpeta es inaccesible, restablecer acceso y volver a comprobar. Las ausentes requieren selección explícita. La reserva concurrente protege el proceso actual.

## Orden de pistas y diagnóstico

La compilación de revisión con los dos cambios se puede generar desde codigo mediante

    .\compilar.ps1 -Revision -Output ..\Revision-ID3\Brisa-ID3-Acceso.exe

Crear antes el directorio de salida. Para cada ejecución de la prueba completa iniciar un servidor de prueba nuevo, ya que cuenta solicitudes. BRISA_ERRORS_ONLY=1 ejecuta únicamente las pruebas de red de la interfaz compacta. La prueba -Batch requiere ffmpeg y ffprobe locales.

Los MP3 nuevos de playlist llevan TRCK con posición original y, si playlist_count es válido y coherente, total original. Una cola antigua sin total mantiene solo la posición. Los archivos individuales siguen el flujo anterior. El editor trabaja dentro del directorio temporal antes de publicar el archivo. Copia los paquetes sin recodificarlos, conserva los otros marcos y la fecha de modificación. Requiere espacio para una copia temporal adicional. Admite MP3 sin ID3v2 o con ID3v2.3 y v2.4 estándar sin indicadores especiales, hasta 32 MiB de etiqueta. Si el encabezado no es compatible, interrumpe esa pista para evitar dañar los datos.

Los errores temporales tienen dos reintentos automáticos, con esperas de 2 y 4 segundos que se pueden detener. Un 403 genérico queda fuera de la selección masiva. El panel permite un reintento manual por entrada tras confirmar autorización. Cuando el servicio comunica una restricción explícita, se conserva el diagnóstico y la cola sigue con las demás pistas. Las fallas locales tienen una acción específica de carpeta y otra de reintento tras corregir el problema.
