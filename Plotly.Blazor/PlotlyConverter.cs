using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

#pragma warning disable 1591

namespace Plotly.Blazor
{
    public class PlotlyConverter : JsonConverterFactory
    {
        /// <inheritdoc />
        public override bool CanConvert(Type typeToConvert)
        {
            return !typeToConvert.IsPrimitive && !typeToConvert.IsEnum && typeToConvert != typeof(string);
        }

        /// <inheritdoc />
        public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
        {
            return (JsonConverter)Activator.CreateInstance(
                typeof(PlotlyConverter<>).MakeGenericType(typeToConvert),
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new object[] { },
                null);
        }
    }

#if PLOTLY_OPT1_PROPERTY_PLAN_CACHE
    internal enum PlotlyPropertyKind
    {
        Plain,
        Array,
        Subplot,

        // Carries both ArrayAttribute and SubplotAttribute.
        Unsupported
    }

    // Everything PlotlyConverter<T>.Write needs to know about one property.
    internal sealed class PlotlyPropertyEntry
    {
        public PropertyInfo Property { get; init; }

        // The JsonPropertyNameAttribute value, or the property name.
        public string JsonName { get; init; }

        public PlotlyPropertyKind Kind { get; init; }

        // For PlotlyPropertyKind.Array: the scalar counterpart that wins when it is set. Null when the
        // type is missing it, which PlotlyConverter<T>.Write reports.
        public PropertyInfo StandaloneProperty { get; init; }

        // Reads this property off an instance. OPT2 replaces reflection with a compiled delegate.
        public Func<object, object> Read { get; init; }

        // Reads the scalar counterpart. Null unless Kind is Array and StandaloneProperty exists.
        public Func<object, object> ReadStandalone { get; init; }

#if PLOTLY_OPT5_BINARY_DATA
        // True for the few plotly attributes that accept a long numeric list but do not decode the typed
        // array spec. A converter cannot know which property it is writing, so the decision is made here.
        public bool SuppressBinaryData { get; init; }
#endif
    }

    // Per-type property metadata for the write path, resolved once and reused.
    //
    // The generated classes are wide: Scatter declares 84 properties, Layout 93. Resolving attributes and
    // array counterparts on every write meant that cost was paid per object, not per type, and it showed
    // up on payloads with many traces rather than many points.
    internal static class PlotlyPropertyPlan
    {
        private static readonly ConcurrentDictionary<Type, PlotlyPropertyEntry[]> Cache = new();

        public static PlotlyPropertyEntry[] For(Type type) => Cache.GetOrAdd(type, Build);

        private static PlotlyPropertyEntry[] Build(Type type)
        {
            // Property order defines the order of the json properties, so it has to stay exactly as
            // GetProperties() reports it.
            var properties = type.GetProperties();
            var entries = new PlotlyPropertyEntry[properties.Length];

            for (var i = 0; i < properties.Length; i++)
            {
                var property = properties[i];
                var hasArrayAttribute = property.GetCustomAttribute<ArrayAttribute>() != null;
                var hasSubplotAttribute = property.GetCustomAttribute<SubplotAttribute>() != null;

                var kind = (hasArrayAttribute, hasSubplotAttribute) switch
                {
                    (true, true) => PlotlyPropertyKind.Unsupported,
                    (true, false) => PlotlyPropertyKind.Array,
                    (false, true) => PlotlyPropertyKind.Subplot,
                    _ => PlotlyPropertyKind.Plain
                };

                var standalone = kind == PlotlyPropertyKind.Array
                    ? type.GetProperty(property.Name.Replace("Array", ""))
                    : null;

                var jsonName = property.GetCustomAttribute<JsonPropertyNameAttribute>(true)?.Name ?? property.Name;

                entries[i] = new PlotlyPropertyEntry
                {
                    Property = property,
                    JsonName = jsonName,
                    Kind = kind,
                    StandaloneProperty = standalone,
                    Read = MakeReader(property),
                    ReadStandalone = standalone == null ? null : MakeReader(standalone)
#if PLOTLY_OPT5_BINARY_DATA
                    ,
                    SuppressBinaryData = BinaryDataScope.IsExcluded(jsonName)
#endif
                };
            }

            return entries;
        }

#if PLOTLY_OPT2_COMPILED_ACCESSORS
        // A compiled getter costs one Expression.Compile() per property per type, paid on the first write
        // of that type, and removes the reflection invoke from every write after that. Note the trade-off
        // for Blazor WebAssembly, where Compile() falls back to the interpreter: the one-off cost is
        // higher there and is paid on the first chart. Switch this step off (-p:PlotlyOptLevel=1) if that
        // matters more than steady-state throughput.
        private static Func<object, object> MakeReader(PropertyInfo property)
        {
            if (!property.CanRead)
            {
                // Preserves the previous behaviour, which threw for write-only properties.
                return instance => property.GetValue(instance, null);
            }

            var parameter = Expression.Parameter(typeof(object), "instance");
            var body = Expression.Convert(
                Expression.Property(Expression.Convert(parameter, property.DeclaringType!), property),
                typeof(object));

            return Expression.Lambda<Func<object, object>>(body, parameter).Compile();
        }
#else
        private static Func<object, object> MakeReader(PropertyInfo property) =>
            instance => property.GetValue(instance, null);
#endif
    }
#endif

    public class PlotlyConverter<T> : JsonConverter<T>
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
		{
		    if (reader.TokenType != JsonTokenType.StartObject)
		    {
		        throw new JsonException("Expected startObject.");
		    }

		    var allProperties = typeToConvert
		        .GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.FlattenHierarchy)
		        .Where(p => p.CanWrite)
		        .ToList();

		    var arrayProperties = allProperties
		        .Where(p => p.GetCustomAttribute<ArrayAttribute>() != null)
		        .ToArray();
		    var subplotProperties = allProperties
		        .Where(p => p.GetCustomAttribute<SubplotAttribute>() != null && 
		                    p.PropertyType.GetGenericTypeDefinition() == typeof(IList<>))
		        .ToArray();
		    var otherProperties = allProperties
		        .Where(p => p.GetCustomAttribute<SubplotAttribute>() == null && 
		                    p.GetCustomAttribute<ArrayAttribute>() == null)
		        .ToArray();

		    var result = (T)Activator.CreateInstance(typeToConvert);

		    while (reader.Read())
		    {
		        if (reader.TokenType == JsonTokenType.EndObject)
		        {
		            return result;
		        }

		        if (reader.TokenType != JsonTokenType.PropertyName)
		        {
		            throw new JsonException("Expected propertyName.");
		        }

		        var propertyName = reader.GetString()!;
		        
		        // Advance to the property's value
		        reader.Read(); 

		        var arrayProperty = arrayProperties.FirstOrDefault(p =>
		            string.Equals(p.Name, $"{propertyName}Array", StringComparison.OrdinalIgnoreCase));

		        var subplotProperty = subplotProperties.FirstOrDefault(p =>
		            Regex.IsMatch(propertyName, $"^{p.Name}\\d*", RegexOptions.IgnoreCase));

		        var otherProperty = otherProperties.FirstOrDefault(p =>
		            string.Equals(p.Name, propertyName, StringComparison.OrdinalIgnoreCase));

                // Determine if it's an "array" property which could be either a single value or an array
		        if (arrayProperty != null)
		        {
		            if (reader.TokenType == JsonTokenType.StartArray)
		            {
		                var type = arrayProperty.PropertyType;
		                arrayProperty.SetValue(result, JsonSerializer.Deserialize(ref reader, type, options));
		            }
		            
		            // Otherwise, find and set the scalar version of the property
		            else
		            {
		                var standalonePropertyName = Regex.Match(arrayProperty.Name, "(.*?)Array").Groups[1].Value;
		                var standaloneProperty = otherProperties.FirstOrDefault(p =>
		                    string.Equals(standalonePropertyName, p.Name, StringComparison.OrdinalIgnoreCase));
		                if (standaloneProperty == null)
		                    throw new JsonException("The array property is missing its single counterpart.");

		                var type = standaloneProperty.PropertyType;
		                standaloneProperty.SetValue(result, JsonSerializer.Deserialize(ref reader, type, options));
		            }
		        }
		        else if (subplotProperty != null)
		        {
		            // Get the current index
		            var match = Regex.Match(propertyName, $"{subplotProperty.Name}(\\d*)", RegexOptions.IgnoreCase);
		            int index = int.TryParse(match.Groups[1].Value, out int parsedIndex) ? parsedIndex - 1 : 0;

                    // Create a list, if a list does not exist yet
		            if (subplotProperty.GetValue(result) == null)
		            {
		                var constructedListType = typeof(List<>).MakeGenericType(subplotProperty.PropertyType.GenericTypeArguments[0]);
		                subplotProperty.SetValue(result, Activator.CreateInstance(constructedListType));
		            }

		            var list = (IList)subplotProperty.GetValue(result);
		            var underlyingType = subplotProperty.PropertyType.GetGenericArguments()[0];

                    // Fill the list with nulls, if not enough elements are present
		            while (list.Count <= index)
		            {
		                list.Add(null);
		            }

		            list[index] = JsonSerializer.Deserialize(ref reader, underlyingType, options);
		        }
		        else if (otherProperty != null)
		        {
		            var type = otherProperty.PropertyType;
		            otherProperty.SetValue(result, JsonSerializer.Deserialize(ref reader, type, options));
		        }
		        else
		        {
		            // ignore unknown/read-only properties
		            reader.Skip();
		        }
		    }

		    throw new JsonException();
		}
        
#if !PLOTLY_OPT1_PROPERTY_PLAN_CACHE
        // OPT0: v7.2.0. Resolves every property's metadata again for every object written.
        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
        {
            var type = value.GetType();
            var properties = type.GetProperties().ToArray();

            writer.WriteStartObject();

            foreach (var property in properties)
            {
                string propertyName;
                var propertyValue = type.GetProperty(property.Name)?.GetValue(value, null);

                var nameAttributeValue = property.GetCustomAttribute<JsonPropertyNameAttribute>(true)?.Name;
                if (options.PropertyNamingPolicy == null)
                {
                    propertyName = nameAttributeValue ?? property.Name;
                }
                else
                {
                    propertyName = options.PropertyNamingPolicy.ConvertName(nameAttributeValue ?? property.Name);
                }

                var containsSubplotAttr = property.GetCustomAttribute(typeof(SubplotAttribute)) != null;
                var containsArrayAttr = property.GetCustomAttribute(typeof(ArrayAttribute)) != null;

                if (containsSubplotAttr && containsArrayAttr)
                {
                    throw new NotSupportedException($"{nameof(SubplotAttribute)} and {nameof(ArrayAttribute)} are currently not supported at the same time.");
                }

                if (!containsArrayAttr && !containsSubplotAttr)
                {
                    if (propertyValue == null)
                    {
                        if (!options.DefaultIgnoreCondition.HasFlag(JsonIgnoreCondition.WhenWritingNull))
                        {
                            writer.WritePropertyName(propertyName);
                            writer.WriteNullValue();
                        }
                        continue;
                    }
                    writer.WritePropertyName(propertyName);
                    JsonSerializer.Serialize(writer, propertyValue, options);
                }
                else if (containsArrayAttr)
                {
                    if (propertyValue == null && options.DefaultIgnoreCondition.HasFlag(JsonIgnoreCondition.WhenWritingNull))
                    {
                        continue;
                    }

                    var standaloneProperty = type.GetProperty(property.Name.Replace("Array", ""));
                    if (standaloneProperty == null)
                    {
                        throw new ArgumentException($"Didn't found a matching property for array property {property.Name} ");
                    }

                    var standaloneValue = type.GetProperty(standaloneProperty.Name)?.GetValue(value, null);

                    if (standaloneValue != null)
                    {
                        continue;
                    }

                    writer.WritePropertyName(propertyName);
                    JsonSerializer.Serialize(writer, propertyValue, options);
                }
                else
                {
                    if (propertyValue == null)
                    {
                        if (!options.DefaultIgnoreCondition.HasFlag(JsonIgnoreCondition.WhenWritingNull))
                        {
                            writer.WritePropertyName(propertyName);
                            writer.WriteNullValue();
                        }
                        continue;
                    }

                    if (propertyValue is not IEnumerable asEnumerable)
                    {
                        throw new NotSupportedException(
                            $"{nameof(SubplotAttribute)} is only supported for IEnumerables.");
                    }

                    var index = 0;

                    foreach (var current in asEnumerable)
                    {
                        writer.WritePropertyName(index == 0 ? propertyName : $"{propertyName}{index + 1}");
                        JsonSerializer.Serialize(writer, current, options);
                        index++;
                    }
                }
            }

            writer.WriteEndObject();
        }
#else
        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
        {
            // OPT1: the per-property metadata (json name, attributes, array counterpart) only depends on
            // the type, so it is resolved once and cached. Doing it per call meant one GetProperties()
            // array, plus a GetProperty() lookup and two GetCustomAttribute() calls for every declared
            // property of every object written - Scatter declares 84, Layout 93, set or not.
            var entries = PlotlyPropertyPlan.For(value.GetType());
            var ignoreNullValues = options.DefaultIgnoreCondition.HasFlag(JsonIgnoreCondition.WhenWritingNull);
            var namingPolicy = options.PropertyNamingPolicy;

            writer.WriteStartObject();

            foreach (var entry in entries)
            {
                if (entry.Kind == PlotlyPropertyKind.Unsupported)
                {
                    throw new NotSupportedException($"{nameof(SubplotAttribute)} and {nameof(ArrayAttribute)} are currently not supported at the same time.");
                }

                var propertyName = namingPolicy == null ? entry.JsonName : namingPolicy.ConvertName(entry.JsonName);
                var propertyValue = entry.Read(value);

                if (entry.Kind == PlotlyPropertyKind.Plain)
                {
                    if (propertyValue == null)
                    {
                        if (!ignoreNullValues)
                        {
                            writer.WritePropertyName(propertyName);
                            writer.WriteNullValue();
                        }
                        continue;
                    }
                    writer.WritePropertyName(propertyName);
                    WriteValue(writer, entry, propertyValue, options);
                }
                else if (entry.Kind == PlotlyPropertyKind.Array)
                {
                    if (propertyValue == null && ignoreNullValues)
                    {
                        continue;
                    }

                    // The standalone counterpart is resolved lazily, exactly where the uncached version
                    // did it: a broken [Array] property whose value is null must keep going unnoticed.
                    if (entry.StandaloneProperty == null)
                    {
                        throw new ArgumentException($"Didn't found a matching property for array property {entry.Property.Name} ");
                    }

                    var standaloneValue = entry.ReadStandalone(value);

                    if (standaloneValue != null)
                    {
                        continue;
                    }

                    writer.WritePropertyName(propertyName);
                    WriteValue(writer, entry, propertyValue, options);
                }
                else
                {
                    if (propertyValue == null)
                    {
                        // Note: this writes a bare null without a preceding property name, which the writer
                        // rejects. Unreachable with the library's own options (they set WhenWritingNull) and
                        // left as-is here, because this change is not allowed to alter behaviour.
                        if (!ignoreNullValues)
                        {
                            writer.WriteNullValue();
                        }
                        continue;
                    }

                    if (propertyValue is not IEnumerable asEnumerable)
                    {
                        throw new NotSupportedException(
                            $"{nameof(SubplotAttribute)} is only supported for IEnumerables.");
                    }

                    var index = 0;

                    foreach (var current in asEnumerable)
                    {
                        writer.WritePropertyName(index == 0 ? propertyName : $"{propertyName}{index + 1}");
                        JsonSerializer.Serialize(writer, current, options);
                        index++;
                    }
                }
            }

            writer.WriteEndObject();
        }

        private static void WriteValue(
            Utf8JsonWriter writer,
            PlotlyPropertyEntry entry,
            object propertyValue,
            JsonSerializerOptions options)
        {
#if PLOTLY_OPT5_BINARY_DATA
            if (entry.SuppressBinaryData)
            {
                BinaryDataScope.Enter();
                try
                {
                    JsonSerializer.Serialize(writer, propertyValue, options);
                }
                finally
                {
                    BinaryDataScope.Exit();
                }

                return;
            }
#endif
            JsonSerializer.Serialize(writer, propertyValue, options);
        }
#endif
    }
}
