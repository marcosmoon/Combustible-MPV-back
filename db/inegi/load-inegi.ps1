[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$Shapefile,
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$Server = ".",
    [string]$Database = "CombustibleDB"
)

$ErrorActionPreference = "Stop"

if (-not (Test-Path -LiteralPath $Shapefile)) {
    throw "No existe el shapefile: $Shapefile"
}

if (-not (Get-Command ogr2ogr -ErrorAction SilentlyContinue)) {
    throw "ogr2ogr no esta en PATH. Instala GDAL con el driver MSSQLSpatial."
}

if (-not (Get-Command sqlcmd -ErrorAction SilentlyContinue)) {
    throw "sqlcmd no esta en PATH. Instala las herramientas de SQL Server."
}

$connection = "MSSQL:server=$Server;database=$Database;trusted_connection=yes"

# The source projection comes from the shapefile .prj; INEGI publishes projected metres, not lat/lon.
& ogr2ogr -f MSSQLSpatial $connection $Shapefile `
    -nln dbo.InegiMunicipalitiesStage `
    -overwrite `
    -select "CVE_ENT,CVE_MUN,NOMGEO" `
    -nlt PROMOTE_TO_MULTI `
    -lco "GEOM_TYPE=geography" `
    -lco "GEOMETRY_NAME=Polygon" `
    -lco "SRID=4326" `
    -t_srs EPSG:4326

if ($LASTEXITCODE -ne 0) {
    throw "ogr2ogr fallo con codigo $LASTEXITCODE."
}

& sqlcmd -S $Server -E -d $Database -b -v Version="$Version" -i (Join-Path $PSScriptRoot "upsert-municipalities.sql")

if ($LASTEXITCODE -ne 0) {
    throw "sqlcmd fallo con codigo $LASTEXITCODE."
}

Write-Host "INEGI $Version cargado en $Database. Vuelve a sincronizar CNE para ubicar las estaciones."
