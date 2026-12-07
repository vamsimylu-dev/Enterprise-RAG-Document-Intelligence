# PostgreSQL and pgvector setup

1. Install PostgreSQL and the pgvector extension (the server package is required; the API creates the extension when the configured user has permission).
2. Configure a connection string without committing a password:

```powershell
$env:ConnectionStrings__Postgres = 'Host=localhost;Port=5432;Database=large_document_rag;Username=postgres;Password=replace-locally'
```

`ConnectionStrings:Postgres` in `appsettings.json` is intentionally password-free. Environment variables and user secrets override it.

3. Install or update the EF tool and create/apply a migration:

```powershell
dotnet tool install --global dotnet-ef
dotnet ef migrations add InitialPostgresPgVector --project LargeDocumentRAG.Api --startup-project LargeDocumentRAG.Api
dotnet ef database update --project LargeDocumentRAG.Api --startup-project LargeDocumentRAG.Api
```

The API also calls `EnsureCreated` and creates the `vector` extension during startup for a first-run development database, then imports `vectors.json` and `metadata.json` idempotently. Source JSON files are not deleted; timestamped copies are written to `json-backups`.

The original PDFs remain under `Documents:StoragePath`. Set `Database:AutoMigrateJson` to `false` after migration verification if the importer should no longer run at startup.
