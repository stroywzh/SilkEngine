using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Reflection;

namespace SilkEngine.Scenes;

/// <summary>Constructs components by CLR type, caching the compiled <c>(GameObject)</c> constructor per type.</summary>
internal static class ComponentFactory
{
    private static readonly ConcurrentDictionary<Type, Func<GameObject, Component>> s_factories =
        new();

    /// <summary>Creates a component of <paramref name="type"/> bound to <paramref name="owner"/>.</summary>
    /// <exception cref="ArgumentException"><paramref name="type"/> is not a <see cref="Component"/>.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="type"/> has no public <c>(GameObject)</c> constructor.</exception>
    public static Component Create(GameObject owner, Type type)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(type);

        if (!typeof(Component).IsAssignableFrom(type))
            throw new ArgumentException(
                $"Type '{type.FullName}' must derive from {nameof(Component)}.",
                nameof(type)
            );

        using ComponentConstruction.Scope _ = ComponentConstruction.Expect(type);
        return s_factories.GetOrAdd(type, Compile)(owner);
    }

    private static Func<GameObject, Component> Compile(Type type)
    {
        ConstructorInfo? constructor = type.GetConstructor(new[] { typeof(GameObject) });
        if (constructor is null)
        {
            throw new InvalidOperationException(
                $"Component {type.Name} must declare a public constructor taking a GameObject; "
                    + "components are always created with their owning entity."
            );
        }

        ParameterExpression owner = Expression.Parameter(typeof(GameObject), "owner");
        return Expression
            .Lambda<Func<GameObject, Component>>(
                Expression.Convert(Expression.New(constructor, owner), typeof(Component)),
                owner
            )
            .Compile();
    }
}

/// <summary>
/// Construction flow behind <see cref="GameObject.AddComponent{T}()"/>.
/// </summary>
/// <typeparam name="T">
/// Component type with a public constructor taking a <see cref="GameObject"/>.
/// </typeparam>
/// <remarks>
/// <para>The constructor requires the owning entity, so a component created through this flow is
/// bound from the first instruction and can never exist without an owner.</para>
/// <para>Constructor lookup and delegate compilation run once per closed type (first use); every
/// later call is a single delegate invocation with no reflection. Types without a public
/// <c>(GameObject)</c> constructor are rejected before any instance is created.</para>
/// </remarks>
internal static class ComponentFactory<
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T
>
    where T : Component
{
    private static readonly Lazy<Func<GameObject, T>> Factory = new(Compile);

    /// <summary>Creates a new <typeparamref name="T"/> bound to <paramref name="owner"/>.</summary>
    /// <param name="owner">Entity that will own the component.</param>
    /// <returns>A new component instance whose <see cref="Component.GameObject"/> is <paramref name="owner"/>.</returns>
    public static T Create(GameObject owner)
    {
        using ComponentConstruction.Scope _ = ComponentConstruction.Expect(typeof(T));
        return Factory.Value(owner);
    }

    private static Func<GameObject, T> Compile()
    {
        ConstructorInfo? constructor = typeof(T).GetConstructor(new[] { typeof(GameObject) });
        if (constructor is null)
        {
            throw new InvalidOperationException(
                $"Component {typeof(T).Name} must declare a public constructor taking a GameObject; "
                    + "components are always created with their owning entity."
            );
        }

        ParameterExpression owner = Expression.Parameter(typeof(GameObject), "owner");
        return Expression
            .Lambda<Func<GameObject, T>>(Expression.New(constructor, owner), owner)
            .Compile();
    }
}
