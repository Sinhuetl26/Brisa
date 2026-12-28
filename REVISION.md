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
