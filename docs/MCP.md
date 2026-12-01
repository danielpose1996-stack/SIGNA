# SIGNA MCP Server

El asistente local inicia `SIGNA.MCP.exe` y accede al perfil SIGNA del mismo usuario. SIGNA puede estar cerrado. No hay menú MCP, emparejamiento ni confirmación adicional en SIGNA.

## Instalar en Windows x64

1. Guarda `SIGNA.MCP.exe` en una ubicación permanente. El ejecutable incluye el runtime.
2. En el asistente agrega un servidor MCP local de tipo **STDIO**, nombre `signa` y comando igual a la ruta absoluta del ejecutable. Deja los argumentos vacíos. En Codex CLI, por ejemplo:

   ```powershell
   codex mcp add signa -- "C:\ruta\a\SIGNA.MCP.exe"
   ```

3. Reinicia el asistente y pídele **«Usa el MCP de SIGNA y dime qué semestres tengo»**. El perfil debe haberse creado al abrir SIGNA por primera vez. Si SIGNA usa una carpeta personalizada, configura `GESTOR_DOCENTE_DATA_DIR` con esa misma carpeta en el servidor MCP.

Al registrar el ejecutable autorizas al asistente a consultar los nombres de estudiantes y a realizar las escrituras que ofrecen sus herramientas. El ejecutable usa solo el perfil local del usuario y no envía datos a internet. El cliente de IA puede procesar entradas y respuestas fuera del equipo. Para retirar el acceso, elimina el servidor de la configuración del asistente.

## Ejemplos

- **«Crea Gerencia de Proyectos, código G101, escuela Ingeniería, grupo Nocturno, en 2026-2».** El semestre debe existir. Repetir los mismos datos devuelve la materia creada. Un código y grupo ya ocupados con información distinta producen un error.
- **«Usa este Excel para cargar el Taller 2 del corte 1 de Gerencia, grupo Nocturno, en 2026-2».** El asistente lee el archivo, si admite Excel, e identifica el taller y los estudiantes. Si hay homónimos, pide aclaración. El MCP valida los datos, aplica el lote y devuelve su identificador. Para reemplazar notas existentes, indica ese permiso en la instrucción original. Las filas omitidas conservan sus notas.
- **«Deshaz el lote de notas con este identificador».** Se puede revertir hasta siete días después si el corte sigue abierto y la materia no cambió.

Si SIGNA ya estaba mostrando una materia, pulsa **Actualizar** después de resolver cualquier edición pendiente. Para ver una materia recién creada, vuelve a seleccionar **Mis Materias**. Si vas a restaurar o limpiar datos mientras usas el MCP, usa la compilación de SIGNA que incluye la coordinación del perfil.

## Generar el ejecutable

```powershell
dotnet restore GestorDocente.slnx --locked-mode
dotnet build GestorDocente.slnx -c Release --no-restore
dotnet publish src/SIGNA.MCP -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -p:NuGetLockFilePath=obj/mcp-publish.packages.lock.json -o .artifacts/signa-mcp/0.2.0/win-x64
```

El piloto incluye consultas, creación de materias y lotes de notas en Windows x64. El resto de operaciones y plataformas están previstos para incrementos posteriores.
