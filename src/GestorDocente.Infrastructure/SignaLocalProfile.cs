using GestorDocente.Domain;

namespace GestorDocente.Infrastructure;

public static class SignaLocalProfile
{
    public static string DatabasePath()
    {
        var directory = Environment.GetEnvironmentVariable("GESTOR_DOCENTE_DATA_DIR")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AulaRegistro");
        return Path.GetFullPath(Path.Combine(directory, "aula-registro.db"));
    }

    /// <summary>Coordinates short MCP calls and operations that copy or replace the active database.</summary>
    public static IDisposable AcquireOperation(string databasePath)
    {
        var database = new FileInfo(Path.GetFullPath(databasePath));
        var marker = new FileInfo(database.FullName + ".signa-perfil.lock");
        if (database.LinkTarget is not null || marker.LinkTarget is not null)
            throw new AcademicValidationException("Selecciona un perfil local de SIGNA sin enlaces.");
        try
        {
            return new FileStream(marker.FullName, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException ex)
        {
            throw new AcademicValidationException("No se pudo acceder al perfil. Espera a que termine el respaldo, la restauración u otra operación y reintenta.", ex);
        }
    }
}
