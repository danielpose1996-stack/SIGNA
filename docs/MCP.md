# SIGNA MCP Server

SIGNA MCP 0.3.0 es un complemento opcional para SIGNA 1.6.11. El asistente local inicia `SIGNA.MCP.exe` y accede al perfil SIGNA del mismo usuario aunque SIGNA esté cerrado.

## Instalar en Windows x64

1. En la [publicación de SIGNA MCP 0.3.0](https://github.com/danielpose1996-stack/SIGNA/releases/tag/mcp-v0.3.0), descarga `SIGNA.MCP.exe` y guárdalo en una carpeta fija, por ejemplo `C:\Herramientas\SIGNA-MCP\`. El ejecutable incluye .NET y lo inicia el asistente automáticamente.
2. En Codex de escritorio, abre **Configuración → Servidores MCP → Agregar servidor**. Escribe `signa` como nombre, elige **STDIO** y pega la ruta completa de `SIGNA.MCP.exe` en **Comando**. Deja los argumentos vacíos. En otro asistente compatible, usa los mismos datos. Si usas Codex CLI, puedes agregar el servidor con este comando:

   ```powershell
   codex mcp add signa -- "C:\Herramientas\SIGNA-MCP\SIGNA.MCP.exe"
   ```

3. Guarda la configuración, reinicia el asistente y pídele **«Usa el MCP de SIGNA y dime qué semestres tengo»**. Compara el resultado con **Mis Materias**. Si acabas de instalar SIGNA, abre la aplicación una vez para crear el perfil local. Si tu perfil usa una carpeta personalizada, agrega `GESTOR_DOCENTE_DATA_DIR` al servidor MCP con la ruta de esa carpeta.

Al registrar el ejecutable autorizas al asistente a consultar los nombres de estudiantes y a realizar las escrituras que ofrecen sus herramientas. El ejecutable usa solo el perfil local del usuario y no envía datos a internet. El cliente de IA puede procesar entradas y respuestas fuera del equipo. Para retirar el acceso, elimina el servidor de la configuración del asistente.

## Ejemplos

- **«Crea Gerencia de Proyectos, código G101, escuela Ingeniería, grupo Nocturno, en 2026-2».** El semestre debe existir. Repetir los mismos datos devuelve la materia creada. Un código y grupo ya ocupados con información distinta producen un error.
- **«Registra en Gerencia a los estudiantes de este Excel y crea en el corte 1 Taller (25 %), Proyecto (35 %) y Parcial (40 %)».** El asistente consulta la lista y llama a `signa_register_students` con su `rosterVersion`. El documento es opcional y el lote se guarda completo o se rechaza completo. Luego consulta el resumen del corte para llamar a `signa_create_activities` con su `cutVersion`. El corte debe estar abierto y sin actividades. Los pesos provienen del docente o del Excel. Si una versión queda obsoleta o se pierde una respuesta, vuelve a consultar el estado antes de escribir.
- **«Usa este Excel para cargar el Taller 2 del corte 1 de Gerencia, grupo Nocturno, en 2026-2».** El asistente lee el archivo, si admite Excel, e identifica el taller y los estudiantes. Si hay homónimos, pide aclaración. El MCP valida los datos, aplica el lote y devuelve su identificador. Para reemplazar notas existentes, indica ese permiso en la instrucción original. Las filas omitidas conservan sus notas.
- **«Deshaz el lote de notas con este identificador».** Se puede revertir hasta siete días después si el corte sigue abierto y la materia no cambió.

Si SIGNA ya estaba mostrando una materia, pulsa **Actualizar** después de resolver cualquier edición pendiente. Para ver una materia recién creada, vuelve a seleccionar **Mis Materias**.

### Compatibilidad con SIGNA 1.6.11

Antes de aplicar el primer lote de notas, crea un respaldo local. El MCP registra los lotes en una tabla de recibos para evitar duplicados y permitir deshacerlos. Cuando esa tabla existe, **Limpiar datos locales** de SIGNA 1.6.11 rechaza la limpieza y conserva los datos. Cierra el asistente antes de restaurar respaldos en SIGNA 1.6.11. Un respaldo tomado después de aplicar un lote también puede contener la tabla de recibos.

## Generar el ejecutable

```powershell
dotnet restore GestorDocente.slnx --locked-mode
dotnet build GestorDocente.slnx -c Release --no-restore
dotnet publish src/SIGNA.MCP -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -p:NuGetLockFilePath=obj/mcp-publish.packages.lock.json -o .artifacts/signa-mcp/0.3.0/win-x64
```

El piloto incluye consultas, creación de materias, registro de estudiantes, creación del plan inicial de actividades y lotes de notas en Windows x64. Para cargar varias columnas, vuelve a consultar los destinos del corte después de aplicar cada columna. El cambio de revisión renueva sus referencias. El resto de operaciones y plataformas están previstos para incrementos posteriores.
