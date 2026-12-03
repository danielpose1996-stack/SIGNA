**SIGNA 1.6.12 — Bonificaciones de actividades y subactividades**

- En **Notas → Bonificación de notas**, selecciona una actividad principal o subactividad. Asigna, modifica o quita puntos individuales o para todo el grupo actual, con decimales de 0 a 5.
- SIGNA ajusta primero las subactividades, calcula el promedio simple o ponderado y aplica al final la bonificación principal. Cada resultado tiene un máximo de **5,0**. Las calificaciones originales y los porcentajes se conservan.
- **Corregido el bloqueo del selector.** Puedes cambiar de actividad y volver conservando los borradores y la búsqueda. La vista previa incorpora los ajustes pendientes de las subactividades.
- **Guardar cambios** confirma todas las actividades editadas en una operación atómica. Se señalan los valores inválidos de otras actividades. Un fallo conserva los borradores para reintentar. **Descartar esta actividad** revierte la seleccionada y cerrar con cambios pendientes solicita confirmación.
- Se respetan los cortes bloqueados y los registros pendientes. La definitiva del corte, la nota consolidada y los reportes reflejan las bonificaciones. Los respaldos locales incluyen su configuración y sus valores.

### Actualización y datos

Desde **SIGNA 1.6.0–1.6.11 con Velopack**, abre **Buscar actualizaciones → Actualizar SIGNA**. El actualizador utiliza el paquete completo del canal del equipo y permite saltar versiones.

Guarda un respaldo local antes de actualizar. Al abrir las materias, SIGNA migra su agregado académico al formato **11**, conservando identificadores, semestres, estudiantes y contactos, notas originales, porcentajes, actividades, asistencias y configuraciones. Las tablas SQL, las ubicaciones de datos y los respaldos personales conservan sus rutas. Para volver a una edición anterior se necesita una copia compatible.

**Compatibilidad del complemento.** SIGNA MCP 0.4.0 admite el formato académico de SIGNA 1.6.11. Para editar con el complemento las materias migradas por 1.6.12 hace falta una edición MCP compatible con el formato 11.

### Descargas

- **Windows 10/11 x64** · `SIGNA-1.6.12-windows-x64-setup.exe`.
- **macOS 15+** · `SIGNA-1.6.12-osx-x64.dmg` para Intel y `SIGNA-1.6.12-osx-arm64.dmg` para Apple Silicon.
- **Ubuntu 24.04 LTS** · AppImage x64 o ARM64 para actualización integrada, o paquetes .deb para instalar y actualizar con apt.

Consulta **INSTALACION.md** y **SHA256SUMS.txt**. Los archivos `releases.<canal>.json` y `-full.nupkg` corresponden al actualizador. Se mantiene la distribución sin firma oficial Windows ni Apple Developer ID/notarización. Licencia MIT.

[Historial de cambios](https://github.com/danielpose1996-stack/SIGNA/blob/main/CHANGELOG.md) · [Guía de actualizaciones](https://github.com/danielpose1996-stack/SIGNA/blob/main/docs/ACTUALIZACIONES.md).
