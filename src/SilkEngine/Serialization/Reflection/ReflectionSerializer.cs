using System.Collections;
using System.Collections.Concurrent;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using SilkEngine.Asset;
using SilkEngine.Asset.Abstractions;
using SilkEngine.Mathematics;
using SilkEngine.Scripting;

namespace SilkEngine.Serialization.Reflection;

/// <summary>Reads and writes object state through field reflection, one document object at a time.</summary>
/// <remarks>
/// <para>Fields are discovered once per type and cached: public instance fields and non-public fields marked with
/// <see cref="SerializeFieldAttribute"/>; <see cref="NonSerializedAttribute"/> and readonly fields are excluded.</para>
/// <para>Scalars, enums, <see cref="Guid"/>, <see cref="AssetGuid"/>, math value types, arrays, <see cref="List{T}"/>
/// and <see cref="Dictionary{TKey,TValue}"/> of string keys are written inline. Nested objects are created by the
/// reader and then filled, so a type reached that way needs a public parameterless constructor. Object graphs are
/// protected against cycles and excessive nesting; malformed documents raise <see cref="InvalidDataException"/> with
/// the field path.</para>
/// </remarks>
public sealed class ReflectionSerializer
{
    private const int MaxDepth = 64;

    private static readonly ConcurrentDictionary<Type, FieldPlan[]> s_fields = new();
    private static readonly ConcurrentDictionary<Type, ConstructorInfo> s_assetRefConstructors = new();

    /// <summary>Writes the serializable fields of <paramref name="instance"/> as a JSON object.</summary>
    /// <exception cref="InvalidDataException">A field contains a cycle, a non-finite number, or an unsupported type,
    /// or a referenced entity is not mapped in <paramref name="context"/>.</exception>
    public JsonObject Write(object instance, SerializationContext context)
    {
        ArgumentNullException.ThrowIfNull(instance);
        ArgumentNullException.ThrowIfNull(context);

        JsonNode? node = WriteValue(
            instance,
            context,
            instance.GetType().Name,
            new HashSet<object>(ReferenceEqualityComparer.Instance),
            0
        );

        return node as JsonObject
            ?? throw new InvalidDataException(
                $"Scene data for '{instance.GetType().Name}' did not produce a JSON object."
            );
    }

    /// <summary>Reads the serializable fields of <paramref name="instance"/> from <paramref name="data"/>.</summary>
    /// <remarks>Returns before a field is missing; unknown properties are ignored.</remarks>
    /// <exception cref="InvalidDataException">A value has the wrong JSON shape or type, or a referenced entity or
    /// component cannot be resolved.</exception>
    public void ReadInto(object instance, JsonObject data, SerializationContext context)
    {
        ArgumentNullException.ThrowIfNull(instance);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(context);

        ReadComposite(instance, data, context, instance.GetType().Name, 0);
    }

    private static JsonNode? WriteValue(
        object? value,
        SerializationContext context,
        string path,
        HashSet<object> visiting,
        int depth
    )
    {
        if (depth > MaxDepth)
            throw Error(path, $"nesting exceeds {MaxDepth} levels");

        if (value is null)
            return null;

        Type type = value.GetType();
        if (type.IsEnum)
            return JsonValue.Create(value.ToString());

        switch (Type.GetTypeCode(type))
        {
            case TypeCode.Boolean:
                return JsonValue.Create((bool)value);
            case TypeCode.Byte:
                return JsonValue.Create((byte)value);
            case TypeCode.SByte:
                return JsonValue.Create((sbyte)value);
            case TypeCode.Int16:
                return JsonValue.Create((short)value);
            case TypeCode.UInt16:
                return JsonValue.Create((ushort)value);
            case TypeCode.Int32:
                return JsonValue.Create((int)value);
            case TypeCode.UInt32:
                return JsonValue.Create((uint)value);
            case TypeCode.Int64:
                return JsonValue.Create((long)value);
            case TypeCode.UInt64:
                return JsonValue.Create((ulong)value);
            case TypeCode.Single:
                return WriteNumber((float)value, path);
            case TypeCode.Double:
                return WriteNumber((double)value, path);
            case TypeCode.String:
                return JsonValue.Create((string)value);
            case TypeCode.Char:
                throw Error(path, "char fields are not supported");
        }

        if (type == typeof(Guid))
            return JsonValue.Create(((Guid)value).ToString("D"));

        if (type == typeof(AssetGuid))
            return WriteAsset((AssetGuid)value, context);

        if (value is IAssetRef assetRef)
            return WriteAsset(assetRef.AssetId, context);

        if (value is GameObject gameObject)
            return WriteEntity(gameObject, context, path);

        if (value is Component component)
            return WriteComponent(component, context, path);

        if (value is Vector2 vector2)
            return WriteFloats(vector2.X, vector2.Y);
        if (value is Vector3 vector3)
            return WriteFloats(vector3.X, vector3.Y, vector3.Z);
        if (value is Vector4 vector4)
            return WriteFloats(vector4.X, vector4.Y, vector4.Z, vector4.W);
        if (value is Quaternion quaternion)
            return WriteFloats(quaternion.X, quaternion.Y, quaternion.Z, quaternion.W);
        if (value is Color color)
            return WriteFloats(color.R, color.G, color.B, color.A);

        if (type.IsArray)
            return WriteArray((Array)value, context, path, visiting, depth);

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
            return WriteList((IList)value, context, path, visiting, depth);

        if (TryGetDictionaryTypes(type, out Type keyType, out Type valueType))
        {
            if (keyType != typeof(string))
                throw Error(path, "only Dictionary<string, T> fields are supported");

            return WriteDictionary((IDictionary)value, context, path, visiting, depth);
        }

        return WriteComposite(value, type, context, path, visiting, depth);
    }

    private static JsonObject WriteEntity(
        GameObject gameObject,
        SerializationContext context,
        string path
    )
    {
        if (!context.TryGetLocalId(gameObject, out int localId))
            throw Error(path, $"entity '{gameObject.Id}' has no mapped local id");

        return new JsonObject { ["entity"] = JsonValue.Create(localId) };
    }

    private static JsonObject WriteComponent(
        Component component,
        SerializationContext context,
        string path
    )
    {
        JsonObject json = WriteEntity(component.GameObject, context, path);
        json["component"] = JsonValue.Create(component.GetType().Name);
        return json;
    }

    private static JsonObject WriteAsset(AssetGuid assetId, SerializationContext context)
    {
        context.CollectAssetReference(assetId);
        return new JsonObject { ["asset"] = JsonValue.Create(assetId.ToString()) };
    }

    private static JsonArray WriteArray(
        Array array,
        SerializationContext context,
        string path,
        HashSet<object> visiting,
        int depth
    )
    {
        if (!visiting.Add(array))
            throw Error(path, "reference cycle");

        var json = new JsonArray();
        try
        {
            for (int i = 0; i < array.Length; i++)
            {
                json.Add(
                    WriteValue(array.GetValue(i), context, $"{path}[{i}]", visiting, depth + 1)
                );
            }
        }
        finally
        {
            visiting.Remove(array);
        }

        return json;
    }

    private static JsonArray WriteList(
        IList list,
        SerializationContext context,
        string path,
        HashSet<object> visiting,
        int depth
    )
    {
        if (!visiting.Add(list))
            throw Error(path, "reference cycle");

        var json = new JsonArray();
        try
        {
            for (int i = 0; i < list.Count; i++)
            {
                json.Add(WriteValue(list[i], context, $"{path}[{i}]", visiting, depth + 1));
            }
        }
        finally
        {
            visiting.Remove(list);
        }

        return json;
    }

    private static JsonObject WriteDictionary(
        IDictionary dictionary,
        SerializationContext context,
        string path,
        HashSet<object> visiting,
        int depth
    )
    {
        if (!visiting.Add(dictionary))
            throw Error(path, "reference cycle");

        var json = new JsonObject();
        try
        {
            foreach (DictionaryEntry entry in dictionary)
            {
                string key = (string)entry.Key!;
                json[key] = WriteValue(entry.Value, context, $"{path}.{key}", visiting, depth + 1);
            }
        }
        finally
        {
            visiting.Remove(dictionary);
        }

        return json;
    }

    private static JsonObject WriteComposite(
        object value,
        Type type,
        SerializationContext context,
        string path,
        HashSet<object> visiting,
        int depth
    )
    {
        bool tracked = !type.IsValueType;
        if (tracked && !visiting.Add(value))
            throw Error(path, $"reference cycle at '{type.Name}'");

        var json = new JsonObject();
        try
        {
            foreach (FieldPlan plan in GetFields(type))
            {
                json[plan.Name] = WriteValue(
                    plan.GetValue(value),
                    context,
                    $"{path}.{plan.Name}",
                    visiting,
                    depth + 1
                );
            }
        }
        finally
        {
            if (tracked)
                visiting.Remove(value);
        }

        return json;
    }

    private static object? ReadValue(
        JsonNode? node,
        Type declaredType,
        SerializationContext context,
        string path,
        int depth
    )
    {
        if (depth > MaxDepth)
            throw Error(path, $"nesting exceeds {MaxDepth} levels");

        Type? nullableType = Nullable.GetUnderlyingType(declaredType);
        if (nullableType is not null)
            return node is null ? null : ReadValue(node, nullableType, context, path, depth);

        if (node is null)
        {
            if (declaredType.IsValueType)
                throw Error(path, $"null is not valid for '{declaredType.Name}'");

            return null;
        }

        if (declaredType == typeof(string))
            return ReadString(node, path);

        if (declaredType.IsEnum)
            return ReadEnum(node, declaredType, path);

        switch (Type.GetTypeCode(declaredType))
        {
            case TypeCode.Boolean:
                return ReadBoolean(node, path);
            case TypeCode.Byte:
                return ConvertInteger(node, declaredType, path);
            case TypeCode.SByte:
            case TypeCode.Int16:
            case TypeCode.UInt16:
            case TypeCode.Int32:
            case TypeCode.UInt32:
            case TypeCode.Int64:
            case TypeCode.UInt64:
                return ConvertInteger(node, declaredType, path);
            case TypeCode.Single:
                return ReadSingle(node, path);
            case TypeCode.Double:
                return ReadDouble(node, path);
            case TypeCode.Char:
                throw Error(path, "char fields are not supported");
        }

        if (declaredType == typeof(Guid))
        {
            string text = ReadString(node, path);
            if (!Guid.TryParse(text, out Guid guid))
                throw Error(path, $"'{text}' is not a GUID");

            return guid;
        }

        if (declaredType == typeof(AssetGuid))
            return ReadAssetGuid(node, context, path);

        if (typeof(IAssetRef).IsAssignableFrom(declaredType))
        {
            if (declaredType.IsInterface)
                throw Error(path, "IAssetRef fields must use AssetRef<T>");

            AssetGuid assetId = ReadAssetGuid(node, context, path);
            ConstructorInfo constructor = s_assetRefConstructors.GetOrAdd(
                declaredType,
                static type =>
                    type.GetConstructor(new[] { typeof(AssetGuid) })
                    ?? throw new NotSupportedException(
                        $"Asset reference type '{type.Name}' needs a public (AssetGuid) constructor."
                    )
            );

            return constructor.Invoke(new object[] { assetId });
        }

        if (declaredType == typeof(GameObject))
            return ReadGameObject(node, context, path);

        if (typeof(Component).IsAssignableFrom(declaredType))
            return ReadComponent(node, context, path);

        if (declaredType == typeof(Vector2))
        {
            float[] values = ReadFloats(node, 2, path);
            return new Vector2(values[0], values[1]);
        }

        if (declaredType == typeof(Vector3))
        {
            float[] values = ReadFloats(node, 3, path);
            return new Vector3(values[0], values[1], values[2]);
        }

        if (declaredType == typeof(Vector4))
        {
            float[] values = ReadFloats(node, 4, path);
            return new Vector4(values[0], values[1], values[2], values[3]);
        }

        if (declaredType == typeof(Quaternion))
        {
            float[] values = ReadFloats(node, 4, path);
            return new Quaternion(values[0], values[1], values[2], values[3]);
        }

        if (declaredType == typeof(Color))
        {
            float[] values = ReadFloats(node, 4, path);
            return new Color(values[0], values[1], values[2], values[3]);
        }

        if (declaredType.IsArray)
            return ReadArray(node, declaredType, context, path, depth);

        if (
            declaredType.IsGenericType
            && declaredType.GetGenericTypeDefinition() == typeof(List<>)
        )
            return ReadList(node, declaredType, context, path, depth);

        if (TryGetDictionaryTypes(declaredType, out Type keyType, out Type valueType))
        {
            if (keyType != typeof(string))
                throw Error(path, "only Dictionary<string, T> fields are supported");

            return ReadDictionary(node, declaredType, valueType, context, path, depth);
        }

        if (declaredType == typeof(object))
            throw Error(path, "object fields are not supported");

        JsonObject json = RequireObject(node, path);
        object instance = CreateComposite(declaredType, path);
        ReadComposite(instance, json, context, path, depth);
        return instance;
    }

    private static void ReadComposite(
        object instance,
        JsonObject data,
        SerializationContext context,
        string path,
        int depth
    )
    {
        foreach (FieldPlan plan in GetFields(instance.GetType()))
        {
            if (!TryGetProperty(data, plan.Name, out JsonNode? node))
                continue;

            string fieldPath = $"{path}.{plan.Name}";
            object? value = ReadValue(node, plan.FieldType, context, fieldPath, depth + 1);
            try
            {
                plan.SetValue(instance, value);
            }
            catch (Exception error)
                when (error is ArgumentException or InvalidOperationException or FieldAccessException)
            {
                throw Error(fieldPath, $"cannot assign the value: {error.Message}", error);
            }
        }
    }

    private static object CreateComposite(Type type, string path)
    {
        try
        {
            return Activator.CreateInstance(type)
                ?? throw Error(path, $"'{type.Name}' cannot be constructed");
        }
        catch (MissingMethodException error)
        {
            throw Error(
                path,
                $"'{type.Name}' needs a public parameterless constructor to be read",
                error
            );
        }
    }

    private static object? ReadGameObject(
        JsonNode node,
        SerializationContext context,
        string path
    )
    {
        int localId = ReadEntityId(node, path);
        if (localId < 0)
            return null;

        if (!context.TryGetEntity(localId, out GameObject entity))
            throw Error(path, $"entity {localId} is not instantiated");

        return entity;
    }

    private static object? ReadComponent(
        JsonNode node,
        SerializationContext context,
        string path
    )
    {
        JsonObject json = RequireObject(node, path);
        int localId = ReadEntityId(json, path);
        if (localId < 0)
            return null;

        if (
            !TryGetProperty(json, "component", out JsonNode? componentNode)
            || componentNode is null
        )
            throw Error(path, "component reference is missing 'component'");

        string typeName = ReadString(componentNode, $"{path}.component");
        if (!context.TryGetEntity(localId, out GameObject entity))
            throw Error(path, $"entity {localId} is not instantiated");

        return entity.FindComponent(typeName)
            ?? throw Error(path, $"entity {localId} has no component '{typeName}'");
    }

    private static int ReadEntityId(JsonNode node, string path)
    {
        JsonObject json = RequireObject(node, path);
        if (!TryGetProperty(json, "entity", out JsonNode? entityNode) || entityNode is null)
            throw Error(path, "entity reference is missing 'entity'");

        return ReadInt32(entityNode, $"{path}.entity");
    }

    private static AssetGuid ReadAssetGuid(
        JsonNode node,
        SerializationContext context,
        string path
    )
    {
        JsonObject json = RequireObject(node, path);
        if (!TryGetProperty(json, "asset", out JsonNode? assetNode) || assetNode is null)
            throw Error(path, "asset reference is missing 'asset'");

        string text = ReadString(assetNode, $"{path}.asset");
        if (!AssetGuid.TryParse(text, out AssetGuid assetId) || !assetId.IsValid)
            throw Error($"{path}.asset", $"'{text}' is not an asset GUID");

        context.CollectAssetReference(assetId);
        return assetId;
    }

    private static Array ReadArray(
        JsonNode node,
        Type arrayType,
        SerializationContext context,
        string path,
        int depth
    )
    {
        Type elementType =
            arrayType.GetElementType()
            ?? throw Error(path, $"'{arrayType.Name}' has no element type");
        JsonArray array = RequireArray(node, path);
        var result = Array.CreateInstance(elementType, array.Count);
        for (int i = 0; i < array.Count; i++)
        {
            result.SetValue(
                ReadValue(array[i], elementType, context, $"{path}[{i}]", depth + 1),
                i
            );
        }

        return result;
    }

    private static object ReadList(
        JsonNode node,
        Type listType,
        SerializationContext context,
        string path,
        int depth
    )
    {
        Type elementType =
            listType.GetGenericArguments()[0];
        JsonArray array = RequireArray(node, path);
        var list = (IList)CreateComposite(listType, path);
        for (int i = 0; i < array.Count; i++)
        {
            list.Add(ReadValue(array[i], elementType, context, $"{path}[{i}]", depth + 1));
        }

        return list;
    }

    private static object ReadDictionary(
        JsonNode node,
        Type dictionaryType,
        Type valueType,
        SerializationContext context,
        string path,
        int depth
    )
    {
        JsonObject json = RequireObject(node, path);
        var dictionary = (IDictionary)CreateComposite(dictionaryType, path);
        foreach (KeyValuePair<string, JsonNode?> property in json)
        {
            dictionary[property.Key] = ReadValue(
                property.Value,
                valueType,
                context,
                $"{path}.{property.Key}",
                depth + 1
            );
        }

        return dictionary;
    }

    private static IEnumerable<FieldPlan> GetFields(Type type) =>
        s_fields.GetOrAdd(type, BuildFields);

    private static FieldPlan[] BuildFields(Type type)
    {
        var hierarchy = new Stack<Type>();
        for (
            Type? current = type;
            current is not null && current != typeof(object);
            current = current.BaseType
        )
            hierarchy.Push(current);

        var plans = new List<FieldPlan>();
        while (hierarchy.Count > 0)
        {
            Type current = hierarchy.Pop();
            foreach (
                FieldInfo field in current.GetFields(
                    BindingFlags.Instance
                        | BindingFlags.Public
                        | BindingFlags.NonPublic
                        | BindingFlags.DeclaredOnly
                )
            )
            {
                if (
                    field.IsStatic
                    || field.IsDefined(typeof(NonSerializedAttribute), inherit: false)
                    || field.IsInitOnly
                )
                    continue;

                if (
                    !field.IsPublic
                    && !field.IsDefined(typeof(SerializeFieldAttribute), inherit: true)
                )
                    continue;

                plans.Add(new FieldPlan(field, JsonNamingPolicy.CamelCase.ConvertName(field.Name)));
            }
        }

        return plans.ToArray();
    }

    private static bool TryGetDictionaryTypes(
        Type type,
        out Type keyType,
        out Type valueType
    )
    {
        keyType = default!;
        valueType = default!;
        if (
            !type.IsGenericType
            || type.GetGenericTypeDefinition() != typeof(Dictionary<,>)
        )
            return false;

        Type[] arguments = type.GetGenericArguments();
        keyType = arguments[0];
        valueType = arguments[1];
        return true;
    }

    private static JsonNode? WriteNumber(float value, string path) =>
        float.IsFinite(value)
            ? JsonValue.Create(value)
            : throw Error(path, "NaN and Infinity cannot be represented in JSON");

    private static JsonNode? WriteNumber(double value, string path) =>
        double.IsFinite(value)
            ? JsonValue.Create(value)
            : throw Error(path, "NaN and Infinity cannot be represented in JSON");

    private static JsonArray WriteFloats(params float[] values)
    {
        var json = new JsonArray();
        foreach (float value in values)
            json.Add(JsonValue.Create(value));
        return json;
    }

    private static float[] ReadFloats(JsonNode node, int count, string path)
    {
        JsonArray array = RequireArray(node, path);
        if (array.Count != count)
            throw Error(path, $"expected {count} components, found {array.Count}");

        var values = new float[count];
        for (int i = 0; i < count; i++)
        {
            JsonNode element =
                array[i] ?? throw Error($"{path}[{i}]", "component is missing");
            values[i] = ReadSingle(element, $"{path}[{i}]");
        }

        return values;
    }

    private static bool ReadBoolean(JsonNode node, string path)
    {
        if (node is JsonValue value && value.TryGetValue(out bool result))
            return result;

        throw Error(path, "expected true or false");
    }

    private static object ConvertInteger(JsonNode node, Type type, string path)
    {
        if (node is not JsonValue value)
            throw Error(path, "expected an integer");

        if (type == typeof(ulong))
        {
            if (value.TryGetValue(out ulong unsigned))
                return unsigned;
            if (TryGetSigned(value, out long signed) && signed >= 0)
                return (ulong)signed;
        }
        else if (TryGetSigned(value, out long signedValue))
        {
            try
            {
                return Convert.ChangeType(signedValue, type, CultureInfo.InvariantCulture)!;
            }
            catch (OverflowException error)
            {
                throw Error(path, $"value {signedValue} is out of range for {type.Name}", error);
            }
        }
        else if (value.TryGetValue(out ulong unsignedValue))
        {
            try
            {
                return Convert.ChangeType(unsignedValue, type, CultureInfo.InvariantCulture)!;
            }
            catch (OverflowException error)
            {
                throw Error(path, $"value {unsignedValue} is out of range for {type.Name}", error);
            }
        }

        throw Error(path, "expected an integer");
    }

    // JsonValue.TryGetValue only succeeds for the exact boxed type, so a value created as int must not be asked
    // for a long directly; every numeric representation is tried instead.
    private static bool TryGetSigned(JsonValue value, out long result)
    {
        if (value.TryGetValue(out long int64))
        {
            result = int64;
            return true;
        }

        if (value.TryGetValue(out int int32))
        {
            result = int32;
            return true;
        }

        if (value.TryGetValue(out short int16))
        {
            result = int16;
            return true;
        }

        if (value.TryGetValue(out sbyte int8))
        {
            result = int8;
            return true;
        }

        if (value.TryGetValue(out uint uint32))
        {
            result = uint32;
            return true;
        }

        if (value.TryGetValue(out ushort uint16))
        {
            result = uint16;
            return true;
        }

        if (value.TryGetValue(out byte uint8))
        {
            result = uint8;
            return true;
        }

        if (value.TryGetValue(out ulong uint64) && uint64 <= long.MaxValue)
        {
            result = (long)uint64;
            return true;
        }

        if (
            value.TryGetValue(out decimal number)
            && number == decimal.Truncate(number)
            && number >= long.MinValue
            && number <= long.MaxValue
        )
        {
            result = (long)number;
            return true;
        }

        result = 0;
        return false;
    }

    private static int ReadInt32(JsonNode node, string path) =>
        (int)ConvertInteger(node, typeof(int), path);

    private static float ReadSingle(JsonNode node, string path)
    {
        double value = ReadDouble(node, path);
        float result = (float)value;
        if (!float.IsFinite(result))
            throw Error(path, $"value {value} is out of range for a float");

        return result;
    }

    private static double ReadDouble(JsonNode node, string path)
    {
        if (node is not JsonValue value)
            throw Error(path, "expected a number");

        if (value.TryGetValue(out double result))
            return result;
        if (value.TryGetValue(out float single))
            return single;
        if (value.TryGetValue(out int int32))
            return int32;
        if (value.TryGetValue(out long int64))
            return int64;
        if (value.TryGetValue(out uint uint32))
            return uint32;
        if (value.TryGetValue(out ulong uint64))
            return uint64;
        if (value.TryGetValue(out short int16))
            return int16;
        if (value.TryGetValue(out ushort uint16))
            return uint16;
        if (value.TryGetValue(out byte uint8))
            return uint8;
        if (value.TryGetValue(out sbyte int8))
            return int8;
        if (value.TryGetValue(out decimal number))
            return (double)number;

        throw Error(path, "expected a number");
    }

    private static string ReadString(JsonNode node, string path)
    {
        if (
            node is JsonValue value
            && value.TryGetValue(out string? text)
            && text is not null
        )
            return text;

        throw Error(path, "expected a string");
    }

    private static object ReadEnum(JsonNode node, Type type, string path)
    {
        if (node is not JsonValue value)
            throw Error(path, "expected an enum value");

        if (value.TryGetValue(out string? text) && text is not null)
        {
            try
            {
                return Enum.Parse(type, text, ignoreCase: true);
            }
            catch (ArgumentException error)
            {
                throw Error(path, $"'{text}' is not a value of {type.Name}", error);
            }
        }

        object raw = ConvertInteger(node, typeof(int), path);
        return Enum.ToObject(type, raw);
    }

    private static JsonObject RequireObject(JsonNode node, string path) =>
        node as JsonObject ?? throw Error(path, "expected a JSON object");

    private static JsonArray RequireArray(JsonNode node, string path) =>
        node as JsonArray ?? throw Error(path, "expected a JSON array");

    private static bool TryGetProperty(JsonObject json, string name, out JsonNode? node)
    {
        if (json.TryGetPropertyValue(name, out node))
            return true;

        foreach (KeyValuePair<string, JsonNode?> property in json)
        {
            if (string.Equals(property.Key, name, StringComparison.OrdinalIgnoreCase))
            {
                node = property.Value;
                return true;
            }
        }

        node = null;
        return false;
    }

    private static InvalidDataException Error(string path, string reason, Exception? inner = null) =>
        new($"Scene data at '{path}' is invalid: {reason}.", inner);

    private sealed class FieldPlan
    {
        private readonly FieldInfo _field;
        private readonly Func<object, object?> _getter;
        private readonly Action<object, object?>? _setter;

        internal FieldPlan(FieldInfo field, string name)
        {
            _field = field;
            Name = name;

            Type declaringType =
                field.DeclaringType
                ?? throw new InvalidOperationException($"Field '{field.Name}' has no declaring type.");

            ParameterExpression instance = Expression.Parameter(typeof(object), "instance");
            _getter = Expression
                .Lambda<Func<object, object?>>(
                    Expression.Convert(
                        Expression.Field(Expression.Convert(instance, declaringType), field),
                        typeof(object)
                    ),
                    instance
                )
                .Compile();

            // A value-type declaring type is mutated through the box (FieldInfo.SetValue); a reference type
            // gets a compiled setter so loading never pays reflection per field.
            if (!declaringType.IsValueType)
            {
                ParameterExpression value = Expression.Parameter(typeof(object), "value");
                _setter = Expression
                    .Lambda<Action<object, object?>>(
                        Expression.Assign(
                            Expression.Field(
                                Expression.Convert(instance, declaringType),
                                field
                            ),
                            Expression.Convert(value, field.FieldType)
                        ),
                        instance,
                        value
                    )
                    .Compile();
            }
        }

        internal string Name { get; }

        internal Type FieldType => _field.FieldType;

        internal object? GetValue(object instance) => _getter(instance);

        internal void SetValue(object instance, object? value)
        {
            if (_setter is not null)
                _setter(instance, value);
            else
                _field.SetValue(instance, value);
        }
    }
}
