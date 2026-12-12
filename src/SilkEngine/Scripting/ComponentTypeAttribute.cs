namespace SilkEngine.Scripting;

/// <summary>Declares the scene-document name of a component type.</summary>
/// <remarks>Unannotated component types are registered under their CLR type name. Registration happens once, when
/// the engine scans the loaded assemblies at startup.</remarks>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ComponentTypeAttribute : Attribute
{
    /// <summary>Creates the attribute with the scene-document name of the component.</summary>
    /// <param name="name">Non-empty component name used by scene documents.</param>
    /// <exception cref="ArgumentException"><paramref name="name"/> is null, empty or white space.</exception>
    public ComponentTypeAttribute(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
    }

    /// <summary>Scene-document name of the component.</summary>
    public string Name { get; }
}
