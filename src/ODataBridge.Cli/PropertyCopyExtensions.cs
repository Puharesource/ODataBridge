using System.Reflection;

namespace ODataBridge.Cli;

internal static class PropertyCopyExtensions
{
    public static void CopyPropertiesFrom(this object target, object? source)
    {
        if (source is null)
        {
            return;
        }

        var fromProperties = source.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.GetMethod is not null);
        var toProperties = target.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.SetMethod is not null);

        foreach (var toProperty in toProperties)
        {
            var fromProperty = fromProperties.SingleOrDefault(
                property => property.Name.Equals(toProperty.Name, StringComparison.Ordinal)
                    && toProperty.PropertyType.IsAssignableFrom(property.PropertyType));

            if (fromProperty is not null)
            {
                toProperty.SetValue(target, fromProperty.GetValue(source));
            }
        }
    }
}
