# Carga del Marco Geoestadístico de INEGI

Carga los polígonos municipales de INEGI a `GeoMunicipalities` y registra la versión en
`ExternalDataSources` (`inegi-mgn`). La usa la importación de CNE para asignar a cada estación su
entidad federativa y municipio con `STContains`.

## Requisitos

- **GDAL** con el driver `MSSQLSpatial` (`ogr2ogr` en el `PATH`). En Windows, OSGeo4W o
  `choco install gdal`.
- **sqlcmd** (viene con SQL Server).
- Acceso a SQL Server con autenticación de Windows (la misma conexión que usa la API).
- El shapefile municipal del **Marco Geoestadístico** de INEGI (`00mun.shp` y sus archivos
  asociados). Descárgalo de la sección de geoestadística de INEGI y descomprímelo completo.

## Uso

```powershell
.\load-inegi.ps1 -Shapefile C:\inegi\2024\conjunto_de_datos\00mun.shp -Version 2024
```

Parámetros opcionales: `-Server` (por defecto `.`) y `-Database` (por defecto `CombustibleDB`).

## Qué hace

1. Copia el shapefile a la tabla temporal `dbo.InegiMunicipalitiesStage` con `ogr2ogr`, en una
   columna `geography` (SRID 4326), y simplifica los polígonos con una tolerancia de 10 m para que
   ubicar las estaciones tarde segundos y no minutos.
2. Actualiza nombre y polígono de los municipios existentes y agrega los nuevos, por
   `CveEnt` + `CveMun`. Se puede volver a correr con una versión nueva sin duplicar.
3. Registra una ejecución manual exitosa de `inegi-mgn` para que aparezca en **Fuentes externas**.
4. Borra la tabla temporal.

## Después de cargar

Vuelve a sincronizar **CNE** desde *Fuentes externas* para ubicar las estaciones ya importadas.
Las estaciones cuyas coordenadas no caen en ningún municipio quedan **sin zona** y conservan sus
precios. Una estación nueva con coordenadas inválidas en CNE se guarda sin ellas; una que ya las tenía
conserva las últimas válidas. La ubicación se recalcula en cada importación de CNE; no se edita a mano.
