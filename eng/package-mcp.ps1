param(
    [Parameter(Mandatory)][string]$Executable,
    [Parameter(Mandatory)][string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
$source = Get-Item -LiteralPath $Executable
if ($source.Name -ne 'SIGNA.MCP.exe' -or $source.PSIsContainer) { throw 'Se requiere SIGNA.MCP.exe publicado para win-x64.' }
$info = $source.VersionInfo
if ($info.ProductName -ne 'SIGNA MCP Server') { throw 'El ejecutable debe pertenecer a SIGNA MCP.' }
$version = '{0}.{1}.{2}' -f $info.FileMajorPart, $info.FileMinorPart, $info.FileBuildPart
$target = New-Item -ItemType Directory -Path $OutputDirectory -Force
$repo = Split-Path $PSScriptRoot -Parent
$bundlePath = Join-Path $target.FullName "SIGNA-MCP-$version-win-x64.mcpb"
$exePath = Join-Path $target.FullName $source.Name
if ($source.FullName -ne $exePath) { Copy-Item -LiteralPath $source.FullName -Destination $exePath -Force }

$manifest = [ordered]@{
    manifest_version = '0.3'
    name = 'signa'
    display_name = 'SIGNA MCP'
    version = $version
    description = 'Gestiona materias, estudiantes, notas, asistencias y bonificaciones del perfil local de SIGNA 1.6.12.'
    author = @{ name = 'SIGNA'; url = 'https://github.com/danielpose1996-stack/SIGNA' }
    icon = 'icon.png'
    license = 'MIT'
    server = @{
        type = 'binary'
        entry_point = 'server/SIGNA.MCP.exe'
        mcp_config = @{ command = '${__dirname}/server/SIGNA.MCP.exe'; args = @() }
    }
    compatibility = @{ platforms = @('win32') }
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
$compression = [System.IO.Compression.CompressionLevel]::Optimal
$stream = [System.IO.File]::Open($bundlePath, [System.IO.FileMode]::Create)
try {
    $archive = [System.IO.Compression.ZipArchive]::new($stream, [System.IO.Compression.ZipArchiveMode]::Create, $true)
    try {
        $entry = $archive.CreateEntry('manifest.json', $compression)
        $writer = [System.IO.StreamWriter]::new($entry.Open(), [System.Text.UTF8Encoding]::new($false))
        try { $writer.Write(($manifest | ConvertTo-Json -Depth 10)) } finally { $writer.Dispose() }
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $exePath, 'server/SIGNA.MCP.exe', $compression) | Out-Null
        $icon = Join-Path $repo 'src/GestorDocente.Desktop/Assets/Branding/SIGNA_icono_512.png'
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $icon, 'icon.png', $compression) | Out-Null
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, (Join-Path $repo 'LICENSE'), 'LICENSE', $compression) | Out-Null
    } finally { $archive.Dispose() }
} finally { $stream.Dispose() }

@($exePath, $bundlePath) | ForEach-Object {
    $hash = (Get-FileHash -LiteralPath $_ -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $([System.IO.Path]::GetFileName($_))"
} | Set-Content -LiteralPath (Join-Path $target.FullName 'SHA256SUMS.txt') -Encoding ascii

Get-Item -LiteralPath $exePath, $bundlePath, (Join-Path $target.FullName 'SHA256SUMS.txt')
