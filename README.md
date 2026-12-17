# combustible-api

API en ASP.NET Core 11 con EF Core 11 y SQL Server local (autenticación de Windows, sin Docker).

## Comandos habituales

Todos se ejecutan desde `BACK/`.

```powershell
# Compilar y correr (http://localhost:5150, https://localhost:7004, /health)
dotnet build
dotnet run --project src/Combustible.Api

# Aplicar las migraciones a la base CombustibleDB
dotnet ef database update --project src/Combustible.Api --context AppDbContext

# Crear una migración nueva
dotnet ef migrations add NombreDeLaMigracion --project src/Combustible.Api --context AppDbContext

# Revisar que el modelo no tenga cambios sin migrar
dotnet ef migrations has-pending-model-changes --project src/Combustible.Api --context AppDbContext

# Formato (obligatorio antes de entregar) y pruebas
dotnet format
dotnet test
dotnet test --filter "FullyQualifiedName~FuelControls"
```

> **`--context AppDbContext` es obligatorio** en todos los comandos `dotnet ef`: el proyecto tiene dos
> contextos (`AppDbContext` y `CorporateDbContext`, este último de solo lectura) y sin esa opción EF
> responde "More than one DbContext was found".

## Notas

- Las pruebas de integración usan la base `CombustibleDB_Tests`, que crean y borran ellas mismas.
- El directorio corporativo (empresas, usuarios y conductores) usa la cadena de conexión `TarjetasDB`, que
  se configura en tu máquina. Sin ella se usa la lista de `appsettings.Development.json`.
- Si compilar falla porque `apphost.exe` está en uso, es la API abierta desde Visual Studio: ciérrala desde
  Visual Studio o prueba en otro puerto.
