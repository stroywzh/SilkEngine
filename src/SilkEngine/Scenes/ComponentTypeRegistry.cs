using System.Reflection;
using SilkEngine.Scenes;

namespace SilkEngine;

/// <summary>Maps the component names used by scene documents to CLR component types.</summary>
/// <remarks>Registration is startup-only. <c>silkengine.transform</c> is built in and resolves to the entity's own
/// <see cref="Transform"/>, which is never created through <see cref="GameObject.AddComponent(Type)"/>. Other
/// component types are discovered by reflection when the defaults are registered: an annotated type uses its
/// <see cref="ComponentTypeAttribute.Name"/>, any other type its CLR full name.</remarks>
public static class ComponentTypeRegistry
{
    private const string TransformName = "silkengine.transform";

    private static readonly Lock s_lock = new();
    private static readonly Dictionary<string, Entry> s_types = new(
        StringComparer.OrdinalIgnoreCase
    );
    private static bool s_defaultsRegistered;

    /// <summary>Registers <paramref name="name"/> for <paramref name="type"/>; a later registration replaces it.</summary>
    /// <param name="name">Scene document name of the component.</param>
    /// <param name="type">Component CLR type.</param>
    /// <param name="factory">Optional creator; defaults to <see cref="GameObject.AddComponent(Type)"/>.</param>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or <paramref name="type"/> is not a
    /// <see cref="Component"/>.</exception>
    public static void Register(
        string name,
        Type type,
        Func<GameObject, Component>? factory = null
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(type);

        if (!typeof(Component).IsAssignableFrom(type))
            throw new ArgumentException(
                $"Component type '{type.FullName}' must derive from {nameof(Component)}.",
                nameof(type)
            );

        lock (s_lock)
            AddEntry(name, type, factory);
    }

    /// <summary>Registers the built-in name and every discoverable component type; later calls do nothing.</summary>
    /// <remarks>Discovery scans the assemblies loaded at the first call, so a component type defined in an
    /// assembly loaded later is not registered.</remarks>
    public static void RegisterDefaults()
    {
        lock (s_lock)
        {
            if (s_defaultsRegistered)
                return;

            AddEntry(TransformName, typeof(Transform), static owner => owner.Transform);

            var candidates = new List<Type>();
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                foreach (Type type in GetLoadableTypes(assembly))
                {
                    if (
                        type == typeof(Transform)
                        || type.IsAbstract
                        || type.IsGenericType
                        || !typeof(Component).IsAssignableFrom(type)
                    )
                        continue;

                    if (type.GetConstructor(new[] { typeof(GameObject) }) is null)
                    {
                        Log.Debug(
                            $"Component type '{type.FullName}' has no public (GameObject) constructor; it is not registered."
                        );
                        continue;
                    }

                    candidates.Add(type);
                }
            }

            // Registration order only affects which duplicate-name warning wins; sorting keeps it stable.
            candidates.Sort(static (left, right) =>
                string.CompareOrdinal(left.FullName ?? left.Name, right.FullName ?? right.Name)
            );

            foreach (Type type in candidates)
                AddEntry(ComponentName(type), type, factory: null);

            s_defaultsRegistered = true;
        }
    }

    /// <summary>Finds the CLR type registered under <paramref name="name"/>.</summary>
    public static bool TryGet(string name, out Type type)
    {
        lock (s_lock)
        {
            if (s_types.TryGetValue(name, out Entry? entry))
            {
                type = entry.Type;
                return true;
            }
        }

        type = null!;
        return false;
    }

    /// <summary>Creates the component registered under <paramref name="name"/> on <paramref name="owner"/>.</summary>
    /// <exception cref="InvalidDataException"><paramref name="name"/> is not registered, or the component cannot be
    /// constructed with its owning entity.</exception>
    internal static Component Create(GameObject owner, string name)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        Entry? entry;
        lock (s_lock)
            s_types.TryGetValue(name, out entry);

        if (entry is null)
            throw new InvalidDataException($"Component type '{name}' is not registered.");

        using ComponentConstruction.Scope _ = ComponentConstruction.Expect(entry.Type);
        return entry.Factory is { } factory ? factory(owner) : owner.AddComponent(entry.Type);
    }

    private static void AddEntry(string name, Type type, Func<GameObject, Component>? factory)
    {
        if (s_types.ContainsKey(name))
        {
            Log.Warning(
                $"Component type name '{name}' is already registered; the new registration replaces the previous one."
            );
        }

        s_types[name] = new Entry(type, factory);
    }

    private static string ComponentName(Type type)
    {
        ComponentTypeAttribute? attribute = type.GetCustomAttribute<ComponentTypeAttribute>(
            inherit: false
        );

        if (attribute is not null)
            return attribute.Name;

        string? fullName = type.FullName;
        return string.IsNullOrWhiteSpace(fullName) ? type.Name : fullName.Replace('+', '.');
    }

    private static IEnumerable<Type> GetLoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException error)
        {
            return error.Types.OfType<Type>();
        }
        catch (NotSupportedException)
        {
            // Discovery is best effort: a dynamic assembly may not expose its types.
            return Array.Empty<Type>();
        }
    }

    private sealed record Entry(Type Type, Func<GameObject, Component>? Factory);
}
