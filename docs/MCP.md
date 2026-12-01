# SIGNA MCP Server · prueba de concepto

Esta edición enlaza un cliente MCP local con una materia abierta en SIGNA. La primera edición está disponible para Windows. Usa el escritorio compilado desde la rama `feature/signa-mcp` y el ejecutable separado `SIGNA.MCP.exe`.

## Compilar en Windows

Desde la raíz del proyecto, con el SDK .NET que indica `global.json`:

```powershell
dotnet restore GestorDocente.slnx --locked-mode
dotnet build GestorDocente.slnx -c Release --no-restore
dotnet publish src/SIGNA.MCP -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:DebugType=none -p:NuGetLockFilePath=obj/mcp-publish.packages.lock.json -o .artifacts/signa-mcp/win-x64
dotnet run --project src/GestorDocente.Desktop -c Release --no-build --no-restore
```

Si el SDK está en `.tools/dotnet`, en los comandos de arriba reemplaza `dotnet` por `& ./.tools/dotnet/dotnet.exe`. En una prueba con datos ficticios puedes asignar una carpeta vacía a `GESTOR_DOCENTE_DATA_DIR` antes de iniciar el escritorio. Usa una ruta que puedas distinguir de tus datos habituales.

## Conectar

1. Configura el cliente para iniciar el ejecutable con transporte STDIO. Usa su ruta absoluta. En Codex CLI ejecuta:

   ```powershell
   codex mcp add signa -- "C:\ruta\a\SIGNA.MCP.exe"
   ```

   En un cliente local compatible usa el ejecutable como comando, sin argumentos ni variables secretas en la configuración. La disponibilidad de servidores locales depende de la edición y las políticas del cliente.
2. En SIGNA abre la materia que quieres compartir. En la barra lateral entra a **SIGNA MCP** y elige **Habilitar sesión**. De forma predeterminada solo se habilitan las consultas agregadas. Marca **Compartir nombres de estudiantes** si quieres usar la lista nominal y **Recibir propuestas de notas** si vas a importar.
3. Pide al asistente que consulte la materia autorizada. La primera llamada abre el canal. Después de cinco minutos sin conectar o quince minutos sin actividad, vuelve a habilitar la sesión en SIGNA. Cerrar el panel conserva una sesión activa. **Desconectar** la revoca.
4. Si envías un archivo al asistente, verifica primero quién procesa los datos. La conexión de SIGNA es local, pero el cliente puede enviar el contenido o las respuestas al proveedor del modelo.

## Preparar y revisar un lote

1. El asistente consulta los cortes, la columna editable y, con permiso, la lista de estudiantes. Puede leer un Excel, CSV, PDF o imagen si su cliente admite ese formato. SIGNA recibe una lista estructurada de referencias y notas de 0 a 5. Para homónimos, resuelve la correspondencia en el archivo o usa la edición manual.
2. Abre **SIGNA MCP · revisar lote** en el menú lateral. Comprueba el corte, la actividad, los estudiantes y las notas actuales y propuestas. El documento aparece solo en la revisión local. Confirma con **Revisé el destino y las notas de este lote** y **Aprobar y guardar**, o elige **Rechazar lote**.
3. Si la revisión de la materia cambió, se cerró el corte o venció la propuesta, consulta de nuevo la columna y prepara otro lote. Los estudiantes omitidos conservan sus notas. Un valor de 0 es explícito.
4. **Deshacer último lote** recupera los valores anteriores si el corte sigue abierto, la materia no tuvo cambios posteriores y el lote tiene hasta siete días. El panel pide confirmación. El historial local registra lotes aplicados y revertidos. Las diferencias para deshacer forman parte de los datos de SIGNA y pueden permanecer en respaldos previos. Los recibos vencidos se eliminan de la base activa cuando se guarda un nuevo lote MCP.

El panel revoca la sesión al cambiar o recargar la materia, cerrar SIGNA o iniciar el reemplazo de datos. El alcance inicial es una materia por sesión, consultas agregadas y propuestas de notas para una columna por lote. En esta fase, macOS, Ubuntu y el resto de operaciones de la hoja de ruta quedan por implementar.
