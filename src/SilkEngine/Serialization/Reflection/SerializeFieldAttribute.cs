namespace SilkEngine.Serialization.Reflection;

/// <summary>Marks a non-public field for serialization by <see cref="ReflectionSerializer"/>.</summary>
/// <remarks>Public fields are serialized by default; <see cref="NonSerializedAttribute"/> excludes either kind.</remarks>
[AttributeUsage(AttributeTargets.Field, AllowMultiple = false, Inherited = true)]
public sealed class SerializeFieldAttribute : Attribute { }
