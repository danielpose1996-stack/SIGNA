# SIGNA MCP Server

SIGNA MCP es un complemento opcional para SIGNA 1.6.11. El asistente local inicia `SIGNA.MCP.exe` y accede al perfil SIGNA del mismo usuario aunque SIGNA esté cerrado. La versión 0.4.0 agrega las herramientas de asistencia y el formato `.mcpb` para Claude Desktop.

## Instalar en Windows x64

### Codex y otros clientes STDIO

1. En la [publicación de SIGNA MCP 0.4.0](https://github.com/danielpose1996-stack/SIGNA/releases/tag/mcp-v0.4.0), descarga `SIGNA.MCP.exe` y guárdalo en una carpeta fija, por ejemplo `C:\Herramientas\SIGNA-MCP\`. El ejecutable incluye .NET y lo inicia el asistente automáticamente.
2. En Codex de escritorio, abre **Configuración → Servidores MCP → Agregar servidor**. Escribe `signa` como nombre, elige **STDIO** y pega la ruta completa de `SIGNA.MCP.exe` en **Comando**. Deja los argumentos vacíos. En otro asistente compatible, usa los mismos datos. Si usas Codex CLI, puedes agregar el servidor con este comando:

   ```powershell
   codex mcp add signa -- "C:\Herramientas\SIGNA-MCP\SIGNA.MCP.exe"
   ```

3. Guarda la configuración, reinicia el asistente y pídele **«Usa el MCP de SIGNA y dime qué semestres tengo»**. Compara el resultado con **Mis Materias**. Si acabas de instalar SIGNA, abre la aplicación una vez para crear el perfil local. Si tu perfil usa una carpeta personalizada, agrega `GESTOR_DOCENTE_DATA_DIR` al servidor MCP con la ruta de esa carpeta.

### Claude Desktop

1. Descarga `SIGNA-MCP-0.4.0-win-x64.mcpb` desde la [publicación de SIGNA MCP 0.4.0](https://github.com/danielpose1996-stack/SIGNA/releases/tag/mcp-v0.4.0). En Claude Desktop, abre **Configuración → Aplicación de escritorio → Extensiones → Gestionar** y entra a **Configuración avanzada**.
2. Selecciona **Instalar extensión**, elige el `.mcpb` y confirma. Claude Desktop inicia el servidor con la configuración incluida. El paquete utiliza el perfil local predeterminado de SIGNA. Para un perfil personalizado se puede registrar el `.exe` como servidor STDIO y configurar `GESTOR_DOCENTE_DATA_DIR`.
3. Pídele **«Usa el MCP de SIGNA y dime qué semestres tengo»**. Si el servidor estaba agregado manualmente en Claude en una versión anterior, desactiva esa entrada para evitar herramientas duplicadas. Las actualizaciones del archivo distribuido se instalan desde el nuevo `.mcpb`.

Al registrar el ejecutable autorizas al asistente a consultar los nombres de estudiantes y a realizar las escrituras que ofrecen sus herramientas. El ejecutable usa solo el perfil local del usuario y no envía datos a internet. El cliente de IA puede procesar entradas y respuestas fuera del equipo. Para retirar el acceso, elimina el servidor de la configuración del asistente.

## Ejemplos

- **«Crea Gerencia de Proyectos, código G101, escuela Ingeniería, grupo Nocturno, en 2026-2».** El semestre debe existir. Repetir los mismos datos devuelve la materia creada. Un código y grupo ya ocupados con información distinta producen un error.
- **«Registra en Gerencia a los estudiantes de este Excel y crea en el corte 1 Taller (25 %), Proyecto (35 %) y Parcial (40 %)».** El asistente consulta la lista y llama a `signa_register_students` con su `rosterVersion`. El documento es opcional y el lote se guarda completo o se rechaza completo. Luego consulta el resumen del corte para llamar a `signa_create_activities` con su `cutVersion`. El corte debe estar abierto y sin actividades. Los pesos provienen del docente o del Excel. Si una versión queda obsoleta o se pierde una respuesta, vuelve a consultar el estado antes de escribir.
- **«Usa este Excel para cargar el Taller 2 del corte 1 de Gerencia, grupo Nocturno, en 2026-2».** El asistente lee el archivo, si admite Excel, e identifica el taller y los estudiantes. Si hay homónimos, pide aclaración. El MCP valida los datos, aplica el lote y devuelve su identificador. Para reemplazar notas existentes, indica ese permiso en la instrucción original. Las filas omitidas conservan sus notas.
- **«Deshaz el lote de notas con este identificador».** Se puede revertir hasta siete días después si el corte sigue abierto y la materia no cambió.
- **«Crea una semana de clase del 19 de noviembre de 2026 en Gerencia, corte 2. Marca a todos presentes salvo Ana, que estuvo ausente».** El asistente verifica la materia, corte, lista de estudiantes y semana. Cuando hay homónimos, pide aclaración. La semana y sus registros se guardan juntos.
- **«En esa semana cambia la asistencia de Ana de ausente a tarde».** Para sustituir o quitar un registro anterior, el asistente muestra el alcance y solicita confirmación. Si hubo cambios posteriores o el corte está bloqueado, el servidor rechaza la escritura. Para consultar, pide **«Muéstrame la asistencia del corte 2»** o **«Dime las faltas por corte de este grupo»**.

Si SIGNA ya estaba mostrando una materia, pulsa **Actualizar** después de resolver cualquier edición pendiente. Para ver una materia recién creada, vuelve a seleccionar **Mis Materias**.

### Compatibilidad con SIGNA 1.6.11

Antes de aplicar el primer lote de notas, crea un respaldo local. El MCP registra los lotes en una tabla de recibos para evitar duplicados y permitir deshacerlos. Cuando esa tabla existe, **Limpiar datos locales** de SIGNA 1.6.11 rechaza la limpieza y conserva los datos. Cierra el asistente antes de restaurar respaldos en SIGNA 1.6.11. Un respaldo tomado después de aplicar un lote también puede contener la tabla de recibos.

## Generar el ejecutable y el paquete MCPB

```powershell
dotnet restore GestorDocente.slnx --locked-mode
dotnet build GestorDocente.slnx -c Release --no-restore
dotnet publish src/SIGNA.MCP -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -p:NuGetLockFilePath=obj/mcp-publish.packages.lock.json -o .artifacts/signa-mcp/0.4.0/win-x64
./eng/package-mcp.ps1 -Executable .artifacts/signa-mcp/0.4.0/win-x64/SIGNA.MCP.exe -OutputDirectory .artifacts/signa-mcp/release-0.4.0
```

La versión 0.4.0 incluye consultas, creación de materias, registro de estudiantes, creación del plan inicial de actividades, lotes de notas y gestión de asistencia en Windows x64. Para cargar varias columnas de notas o pasar lista en varias semanas, vuelve a consultar los destinos o las semanas tras cada escritura. El cambio de revisión renueva sus referencias. Los reportes, la administración completa y las demás plataformas se mantienen en el plan de ampliación.
