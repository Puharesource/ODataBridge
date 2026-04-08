namespace ODataBridge.Cli;

internal static class ODataConstants
{
    public static readonly Version EdmxVersion1 = new(1, 0, 0, 0);
    public static readonly Version EdmxVersion2 = new(2, 0, 0, 0);
    public static readonly Version EdmxVersion3 = new(3, 0, 0, 0);
    public static readonly Version EdmxVersion4 = new(4, 0, 0, 0);

    public const string ProviderId = "Microsoft.OData.ConnectedService";
    public const string DefaultReferenceFileName = "Reference";
    public const string DefaultServiceName = "OData Service";
    public const string InputServiceEndpointMessage = "Please input the service endpoint";

    public static readonly string[] V3NuGetPackages =
    [
        "Microsoft.Data.Services.Client",
        "Microsoft.Data.OData",
        "Microsoft.Data.Edm",
        "System.Spatial",
    ];

    public static readonly IReadOnlyDictionary<string, Version> SupportedEdmxNamespaces =
        new Dictionary<string, Version>(StringComparer.Ordinal)
        {
            ["http://schemas.microsoft.com/ado/2007/06/edmx"] = EdmxVersion1,
            ["http://schemas.microsoft.com/ado/2008/10/edmx"] = EdmxVersion2,
            ["http://schemas.microsoft.com/ado/2009/11/edmx"] = EdmxVersion3,
            ["http://docs.oasis-open.org/odata/ns/edmx"] = EdmxVersion4,
        };

    public static bool IsV3Compatible(Version version)
    {
        return version == EdmxVersion1 || version == EdmxVersion2 || version == EdmxVersion3;
    }
}
