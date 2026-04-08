# ODataBridge

`ODataBridge` is a .NET 10 CLI scaffold for bringing legacy OData V3 services into modern .NET workflows.

The current scaffold includes:

- a `slnx` solution file
- a packable CLI project
- an xUnit test project
- central package management through `Directory.Packages.props`
- shared build defaults through `Directory.Build.props`

## Generate

Use the legacy compatibility path:

```bash
dotnet run --project src/ODataBridge.Cli -- generate \
  --config-file ../TestConnectedService/ConnectedService.json \
  --output-dir ../TestConnectedService/out
```

Or use native CLI inputs without a Visual Studio connected-service file:

```bash
dotnet run --project src/ODataBridge.Cli -- generate \
  --metadata ../TestConnectedService/metadata.xml \
  --output-dir ../TestConnectedService/out \
  --namespace Scanjour.Client \
  --file-name-prefix ScanjourClient
```

Generate one file per top-level generated type:

```bash
dotnet run --project src/ODataBridge.Cli -- generate \
  --metadata ../TestConnectedService/metadata.xml \
  --output-dir ../TestConnectedService/out-split \
  --split-files true
```

Current V3 baseline behavior:

- `--config-file` is treated as a compatibility import format.
- `--metadata` can replace the legacy config file entirely.
- Legacy `GenerateMultipleFiles` is now honored by post-processing the generated client into one file per top-level type.
- Split output defaults to file-scoped namespaces.
- `ExcludedSchemaTypes`, `ExcludedOperationImports`, `ExcludedBoundOperations`, and `MakeTypesInternal` are still ignored on the V3 baseline and are reported as warnings when present in a legacy config.
