using System;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
#pragma warning disable 1591

namespace Plotly.Blazor
{
    public class DateTimeConverter : JsonConverter<DateTime>
    {
        // FFFFFFF keeps sub-second parts for plotly.js and drops the point when there are none
        internal const string DateTimeFormat = "yyyy-MM-dd HH:mm:ss.FFFFFFF";
        internal static readonly string[] Formats = [DateTimeFormat, "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd"];

        public override DateTime Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options) =>
            DateTime.ParseExact(reader.GetString(), Formats, CultureInfo.InvariantCulture, DateTimeStyles.None);

        public override void Write(
            Utf8JsonWriter writer,
            DateTime dateTimeValue,
            JsonSerializerOptions options)
        {
            if (dateTimeValue.TimeOfDay == TimeSpan.Zero)
            {
                writer.WriteStringValue(dateTimeValue.ToString(
                    "yyyy-MM-dd", CultureInfo.InvariantCulture));
            }
            else
            {
                writer.WriteStringValue(dateTimeValue.ToString(
                    DateTimeConverter.DateTimeFormat, CultureInfo.InvariantCulture));
            }
        }
    }

    public class DateTimeOffsetConverter : JsonConverter<DateTimeOffset>
    {
        public override DateTimeOffset Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options) =>
            DateTimeOffset.ParseExact(reader.GetString(), DateTimeConverter.Formats, CultureInfo.InvariantCulture, DateTimeStyles.None);

        public override void Write(
            Utf8JsonWriter writer,
            DateTimeOffset dateTimeValue,
            JsonSerializerOptions options)
        {
            if (dateTimeValue.TimeOfDay == TimeSpan.Zero)
            {
                writer.WriteStringValue(dateTimeValue.ToString(
                    "yyyy-MM-dd", CultureInfo.InvariantCulture));
            }
            else
            {
                writer.WriteStringValue(dateTimeValue.ToString(
                    DateTimeConverter.DateTimeFormat, CultureInfo.InvariantCulture));
            }
        }

    }
}
