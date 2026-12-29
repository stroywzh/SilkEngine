namespace SilkEngine.Rendering;

/// <summary>Interleaved vertex layout of a bound vertex buffer, as expected by the vertex stage.</summary>
public enum VertexLayout : byte
{
    /// <summary>One 2D position (two floats, 8 B) per vertex.</summary>
    Position2 = 0,

    /// <summary>Position, normal and texture coordinate (eight floats, 32 B) per vertex.</summary>
    Position3Normal3UV2 = 1,

    /// <summary>No vertex buffer input; the vertex stage generates its own positions.</summary>
    None = 2,
}

/// <summary>Stride bytes of the built-in interleaved vertex layouts.</summary>
public static class VertexLayouts
{
    /// <summary>Bytes per vertex of <see cref="VertexLayout.Position2"/>.</summary>
    public const int Position2StrideBytes = 2 * sizeof(float);

    /// <summary>Bytes per vertex of <see cref="VertexLayout.Position3Normal3UV2"/>.</summary>
    public const int Position3Normal3UV2StrideBytes = 8 * sizeof(float);
}
