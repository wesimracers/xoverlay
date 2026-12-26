using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Wsr.Tests;

/// <summary>Finds what would be a hole after an update: a value that a class has from the start, but that a file from before does not hold.</summary>
internal static class FileHoles
{
    /// <summary>
    /// A file from an older version lacks what has been added since. The generated readers put "nothing" into such a property when it can only be set at birth
    /// ("init"), whatever the class itself says: the best lap of an earlier test had no turns, and the target lap was gone in the next version, with an error
    /// in the log. So whatever is read from a file and has a value from the start is a property that can be set.
    /// </summary>
    /// <returns>How many classes are read from files, and the properties that would be empty.</returns>
    public static (int Classes, string[] Holes) In(Assembly assembly)
    {
        var (wrong, seen) = (new SortedSet<string>(StringComparer.Ordinal), new HashSet<Type>());
        foreach (var context in assembly.GetTypes().Where(static type => type.IsSubclassOf(typeof(JsonSerializerContext)) && !type.IsAbstract))
        {
            var all = (JsonSerializerContext)context.GetProperty("Default", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
            foreach (var property in context.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                if (property.PropertyType.IsGenericType && property.PropertyType.GetGenericTypeDefinition() == typeof(JsonTypeInfo<>)) Look(property.PropertyType.GetGenericArguments()[0], all.Options);
        }
        return (seen.Count, [.. wrong]);

        void Look(Type type, JsonSerializerOptions options)
        {
            if (type.IsAbstract || type.Namespace?.StartsWith("Wsr", StringComparison.Ordinal) != true || type.IsEnum || !seen.Add(type)) return;
            var born = type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(static property => property.SetMethod?.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit)) == true).ToList();
            if (born.Count == 0) return;
            var maker = type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).Where(maker => !(maker.GetParameters() is [var only] && only.ParameterType == type)).OrderByDescending(static maker => maker.GetParameters().Length).FirstOrDefault();
            if (maker is null) return;
            var parameters = maker.GetParameters();
            var made = maker.Invoke([.. parameters.Select(static parameter => parameter.HasDefaultValue ? parameter.DefaultValue : parameter.ParameterType.IsValueType ? Activator.CreateInstance(parameter.ParameterType) : null)]);
            foreach (var property in born)
            {
                // What the maker asks for is another thing: without it there is no such document.
                if (parameters.Any(parameter => parameter.Name == property.Name)) continue;
                var (value, nothing) = (property.GetValue(made), property.PropertyType.IsValueType ? Activator.CreateInstance(property.PropertyType) : null);
                if (!Equals(value, nothing) && property.GetCustomAttribute<JsonIgnoreAttribute>() is not { Condition: JsonIgnoreCondition.Always }) wrong.Add($"{type.Name}.{property.Name}");
            }
        }
    }
}
