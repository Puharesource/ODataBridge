using Mono.Cecil;

namespace ODataBridge.Cli;

internal static class LegacyFrameworkAssemblyPatcher
{
    private static readonly Lock s_syncRoot = new();
    private static bool s_isPatched;

    public static void EnsurePatched()
    {
        lock (s_syncRoot)
        {
            if (s_isPatched)
            {
                return;
            }

            var appBaseDirectory = AppContext.BaseDirectory;
            var systemDataEntityPath = Path.Combine(appBaseDirectory, "System.Data.Entity.dll");
            var entityFrameworkPath = Path.Combine(appBaseDirectory, "EntityFramework.dll");

            if (!File.Exists(systemDataEntityPath) || !File.Exists(entityFrameworkPath))
            {
                s_isPatched = true;
                return;
            }

            var readParameters = new ReaderParameters
            {
                InMemory = true,
            };

            var systemDataEntityAssembly = AssemblyDefinition.ReadAssembly(systemDataEntityPath, readParameters);

            try
            {
                if (HasRequiredResources(systemDataEntityAssembly))
                {
                    s_isPatched = true;
                    return;
                }

                var entityFrameworkAssembly = AssemblyDefinition.ReadAssembly(entityFrameworkPath, readParameters);

                try
                {
                    var frameworkResources = entityFrameworkAssembly.MainModule.Resources
                        .OfType<EmbeddedResource>()
                        .Where(IsRequiredResource)
                        .ToList();

                    if (frameworkResources.Count == 0)
                    {
                        throw new InvalidOperationException(
                            "Could not locate the legacy EDM resources required to run the V3 client generator.");
                    }

                    foreach (var resource in frameworkResources)
                    {
                        if (systemDataEntityAssembly.MainModule.Resources.Any(existing => string.Equals(existing.Name, resource.Name, StringComparison.Ordinal)))
                        {
                            continue;
                        }

                        systemDataEntityAssembly.MainModule.Resources.Add(CloneResource(resource));
                    }
                }
                finally
                {
                    entityFrameworkAssembly.Dispose();
                }

                var temporaryAssemblyPath = Path.Combine(
                    Path.GetDirectoryName(systemDataEntityPath) ?? appBaseDirectory,
                    $"{Path.GetFileNameWithoutExtension(systemDataEntityPath)}.{Guid.NewGuid():N}.tmp");

                try
                {
                    systemDataEntityAssembly.Write(temporaryAssemblyPath);
                    File.Copy(temporaryAssemblyPath, systemDataEntityPath, overwrite: true);
                }
                finally
                {
                    if (File.Exists(temporaryAssemblyPath))
                    {
                        File.Delete(temporaryAssemblyPath);
                    }
                }

                s_isPatched = true;
            }
            finally
            {
                systemDataEntityAssembly.Dispose();
            }
        }
    }

    private static bool HasRequiredResources(AssemblyDefinition assemblyDefinition)
    {
        return assemblyDefinition.MainModule.Resources
            .OfType<EmbeddedResource>()
            .Any(resource => string.Equals(resource.Name, "System.Data.Resources.CSDLSchema_1.xsd", StringComparison.Ordinal));
    }

    private static bool IsRequiredResource(EmbeddedResource resource)
    {
        return resource.Name.StartsWith("System.Data.Resources.", StringComparison.Ordinal)
            || string.Equals(resource.Name, "System.Data.Entity.Properties.Resources.resources", StringComparison.Ordinal);
    }

    private static EmbeddedResource CloneResource(EmbeddedResource resource)
    {
        using var resourceStream = resource.GetResourceStream();
        using var memoryStream = new MemoryStream();
        resourceStream.CopyTo(memoryStream);

        return new EmbeddedResource(resource.Name, resource.Attributes, memoryStream.ToArray());
    }
}
