namespace SilkEngine.Scenes;

/// <summary>Recognises component construction that was entered through the engine factory.</summary>
/// <remarks>Each factory call pushes the type it is about to construct. The base component constructor
/// consumes one matching entry; a direct subclass constructor finds no matching entry and is rejected.</remarks>
internal static class ComponentConstruction
{
    [ThreadStatic]
    private static Stack<Type>? s_expectedTypes;

    /// <summary>Starts one factory construction; dispose the scope after the constructor returns or throws.</summary>
    internal static Scope Expect(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        (s_expectedTypes ??= new Stack<Type>()).Push(type);
        return new Scope(type);
    }

    /// <summary>Consumes the pending factory entry when it matches the constructed component type.</summary>
    internal static bool TryConsume(Type actualType)
    {
        Stack<Type>? expected = s_expectedTypes;
        if (expected is null || expected.Count == 0 || expected.Peek() != actualType)
            return false;

        expected.Pop();
        return true;
    }

    internal readonly struct Scope : IDisposable
    {
        private readonly Type _type;

        internal Scope(Type type) => _type = type;

        public void Dispose()
        {
            Stack<Type>? expected = s_expectedTypes;
            if (expected is not null && expected.Count > 0 && expected.Peek() == _type)
                expected.Pop();
        }
    }
}
