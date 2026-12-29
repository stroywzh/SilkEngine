using System.Globalization;
using System.IO;
using SilkEngine.Rendering;

namespace SilkEngine.Editor.Asset.Importing.Formats.Mesh;

/// <summary>Parsed OBJ geometry: interleaved position/normal/uv vertices plus triangle indices.</summary>
internal readonly record struct ObjMesh(
    byte[] VertexData,
    byte[] IndexData,
    int VertexCount,
    int IndexCount,
    int VertexStride,
    IndexFormat IndexFormat
);

/// <summary>Parses the geometry subset of Wavefront OBJ (<c>v</c>, <c>vn</c>, <c>vt</c>, <c>f</c>).</summary>
/// <remarks>Faces are fan-triangulated, vertices are deduplicated by their <c>(v, vt, vn)</c> triple and written
/// interleaved as position float3 + normal float3 + uv float2 (stride 32). Missing texture coordinates become
/// (0,0) and missing normals become (0,0,1); <c>mtllib</c>, <c>usemtl</c>, <c>o</c>, <c>s</c> and other statements
/// are ignored.</remarks>
internal static class ObjMeshParser
{
    private const int VertexStride = 32;

    /// <summary>Parses the source OBJ file.</summary>
    /// <exception cref="InvalidDataException">A statement or face reference is malformed.</exception>
    public static ObjMesh Parse(string sourcePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);

        using var stream = new FileStream(
            sourcePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read
        );
        using var reader = new StreamReader(stream);
        return Parse(reader, sourcePath);
    }

    /// <summary>Parses OBJ text from <paramref name="reader"/>; <paramref name="sourceName"/> only labels errors.</summary>
    /// <exception cref="InvalidDataException">A statement or face reference is malformed.</exception>
    public static ObjMesh Parse(TextReader reader, string sourceName)
    {
        ArgumentNullException.ThrowIfNull(reader);

        var positions = new List<(float X, float Y, float Z)>();
        var normals = new List<(float X, float Y, float Z)>();
        var uvs = new List<(float U, float V)>();
        var vertices = new List<float>();
        var byKey = new Dictionary<(int Position, int Uv, int Normal), int>();
        var indices = new List<int>();

        int lineNumber = 0;
        Span<float> components = stackalloc float[3];
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            lineNumber++;
            ReadOnlySpan<char> span = line.AsSpan().Trim();
            if (span.IsEmpty || span[0] == '#')
                continue;

            int separator = span.IndexOfAny(' ', '\t');
            ReadOnlySpan<char> keyword = separator < 0 ? span : span[..separator];
            ReadOnlySpan<char> rest = separator < 0 ? default : span[(separator + 1)..].Trim();

            if (keyword.SequenceEqual("v"))
            {
                ParseFloats(rest, components[..3], sourceName, lineNumber, "v");
                positions.Add((components[0], components[1], components[2]));
            }
            else if (keyword.SequenceEqual("vn"))
            {
                ParseFloats(rest, components[..3], sourceName, lineNumber, "vn");
                (float x, float y, float z) = (components[0], components[1], components[2]);
                if (
                    !float.IsFinite(x)
                    || !float.IsFinite(y)
                    || !float.IsFinite(z)
                    || (x == 0 && y == 0 && z == 0)
                )
                    throw Malformed(sourceName, lineNumber, "normal must be finite and nonzero");
                normals.Add((x, y, z));
            }
            else if (keyword.SequenceEqual("vt"))
            {
                ParseFloats(rest, components[..2], sourceName, lineNumber, "vt");
                uvs.Add((components[0], components[1]));
            }
            else if (keyword.SequenceEqual("f"))
            {
                ParseFace(
                    rest,
                    positions,
                    uvs,
                    normals,
                    sourceName,
                    lineNumber,
                    byKey,
                    vertices,
                    indices
                );
            }
        }

        if (positions.Count == 0 || indices.Count == 0)
            throw new InvalidDataException(
                $"OBJ source '{sourceName}' has no geometry (vertices {positions.Count}, indices {indices.Count})."
            );

        float[] vertexValues = vertices.ToArray();
        var vertexData = new byte[vertexValues.Length * sizeof(float)];
        Buffer.BlockCopy(vertexValues, 0, vertexData, 0, vertexData.Length);

        IndexFormat format =
            vertices.Count / (VertexStride / sizeof(float)) <= ushort.MaxValue
                ? IndexFormat.UInt16
                : IndexFormat.UInt32;
        byte[] indexData =
            format == IndexFormat.UInt16 ? ToBytes(indices, static value => (ushort)value)
            : ToBytes(indices, static value => (uint)value);

        return new ObjMesh(
            vertexData,
            indexData,
            vertices.Count / (VertexStride / sizeof(float)),
            indices.Count,
            VertexStride,
            format
        );
    }

    private static void ParseFace(
        ReadOnlySpan<char> text,
        List<(float X, float Y, float Z)> positions,
        List<(float U, float V)> uvs,
        List<(float X, float Y, float Z)> normals,
        string sourceName,
        int lineNumber,
        Dictionary<(int Position, int Uv, int Normal), int> byKey,
        List<float> vertices,
        List<int> indices
    )
    {
        if (text.IsEmpty)
            throw Malformed(sourceName, lineNumber, "face has no vertices");

        var face = new List<int>();

        while (!text.IsEmpty)
        {
            int separator = text.IndexOfAny(' ', '\t');
            ReadOnlySpan<char> token = separator < 0 ? text : text[..separator];
            text = separator < 0 ? default : text[(separator + 1)..].TrimStart();

            face.Add(
                ResolveVertex(
                    token,
                    positions,
                    uvs,
                    normals,
                    sourceName,
                    lineNumber,
                    byKey,
                    vertices
                )
            );
        }

        if (face.Count < 3)
            throw Malformed(sourceName, lineNumber, "face has fewer than 3 vertices");

        for (int i = 1; i < face.Count - 1; i++)
        {
            indices.Add(face[0]);
            indices.Add(face[i]);
            indices.Add(face[i + 1]);
        }
    }

    private static int ResolveVertex(
        ReadOnlySpan<char> token,
        List<(float X, float Y, float Z)> positions,
        List<(float U, float V)> uvs,
        List<(float X, float Y, float Z)> normals,
        string sourceName,
        int lineNumber,
        Dictionary<(int Position, int Uv, int Normal), int> byKey,
        List<float> vertices
    )
    {
        string[] parts = token.ToString().Split('/');
        if (parts.Length is 0 or > 3 || parts[0].Length == 0)
            throw Malformed(sourceName, lineNumber, $"face vertex '{token.ToString()}' is malformed");

        int position = ResolveIndex(
            parts[0],
            positions.Count,
            sourceName,
            lineNumber,
            "position"
        );
        int uv = parts.Length > 1 && parts[1].Length > 0
            ? ResolveIndex(parts[1], uvs.Count, sourceName, lineNumber, "texture coordinate")
            : -1;
        int normal = parts.Length > 2 && parts[2].Length > 0
            ? ResolveIndex(parts[2], normals.Count, sourceName, lineNumber, "normal")
            : -1;

        var key = (position, uv, normal);
        if (byKey.TryGetValue(key, out int existing))
            return existing;

        int index = vertices.Count / (VertexStride / sizeof(float));
        byKey.Add(key, index);

        (float px, float py, float pz) = positions[position];
        vertices.Add(px);
        vertices.Add(py);
        vertices.Add(pz);

        if (normal < 0)
        {
            vertices.Add(0f);
            vertices.Add(0f);
            vertices.Add(1f);
        }
        else
        {
            (float nx, float ny, float nz) = normals[normal];
            vertices.Add(nx);
            vertices.Add(ny);
            vertices.Add(nz);
        }

        if (uv < 0)
        {
            vertices.Add(0f);
            vertices.Add(0f);
        }
        else
        {
            (float u, float v) = uvs[uv];
            vertices.Add(u);
            vertices.Add(v);
        }

        return index;
    }

    private static int ResolveIndex(
        string text,
        int count,
        string sourceName,
        int lineNumber,
        string kind
    )
    {
        if (
            !int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            || value == 0
        )
        {
            throw Malformed(sourceName, lineNumber, $"invalid {kind} index '{text}'");
        }

        // OBJ indices are 1-based; negative values address the already-declared list from its end.
        int index = value > 0 ? value - 1 : count + value;
        if (index < 0 || index >= count)
        {
            throw Malformed(
                sourceName,
                lineNumber,
                $"{kind} index '{text}' is out of range for {count} declared value(s)"
            );
        }

        return index;
    }

    private static void ParseFloats(
        ReadOnlySpan<char> text,
        Span<float> destination,
        string sourceName,
        int lineNumber,
        string keyword
    )
    {
        for (int i = 0; i < destination.Length; i++)
        {
            text = text.TrimStart();
            if (text.IsEmpty)
            {
                throw Malformed(
                    sourceName,
                    lineNumber,
                    $"'{keyword}' needs {destination.Length} numeric components"
                );
            }

            int separator = text.IndexOfAny(' ', '\t');
            ReadOnlySpan<char> token = separator < 0 ? text : text[..separator];
            if (
                !float.TryParse(
                    token,
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out destination[i]
                )
            )
            {
                throw Malformed(
                    sourceName,
                    lineNumber,
                    $"'{keyword}' component '{token.ToString()}' is not a number"
                );
            }

            text = separator < 0 ? default : text[(separator + 1)..];
        }
    }

    private static byte[] ToBytes<T>(List<int> values, Func<int, T> convert)
        where T : unmanaged
    {
        var typed = new T[values.Count];
        for (int i = 0; i < values.Count; i++)
            typed[i] = convert(values[i]);

        var bytes = new byte[typed.Length * System.Runtime.InteropServices.Marshal.SizeOf<T>()];
        Buffer.BlockCopy(typed, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    private static InvalidDataException Malformed(string sourceName, int lineNumber, string reason) =>
        new($"OBJ source '{sourceName}' line {lineNumber}: {reason}.");
}
