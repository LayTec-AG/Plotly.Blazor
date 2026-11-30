namespace Plotly.Blazor.Interop
{
    /// <summary>
    ///     A single event can have multiple selected points.
    /// </summary>
    public class EventDataPoint
    {
        /// <summary>
        ///     The zero based index of the trace.
        /// </summary>
        public int TraceIndex { get; set; }

        /// <summary>
        ///     The zero based index as an object to be compatible to multiple data types.
        /// </summary>
        public object PointIndex { get; set; }

        /// <summary>
        ///     The zero-based point number. Can be used to identify the point in combination with CurveNumber.
        ///     Can be an array to in 3D charts.
        /// </summary>
        public object PointNumber { get; set; }

        /// <summary>
        ///     The zero-based point number. Can be used to identify the point in combination with PointNumber or PointIndex.
        /// </summary>
        public object CurveNumber { get; set; }

        /// <summary>
        ///     The text-value as an object to be compatible to multiple data types.
        /// </summary>
        public object Text { get; set; }

        /// <summary>
        ///     The X-Value as an object to be compatible to multiple data types.
        /// </summary>
        public object X { get; set; }

        /// <summary>
        ///     The Y-Value as an object to be compatible to multiple data types.
        /// </summary>
        public object Y { get; set; }

        /// <summary>
        ///     The Z-Value as an object to be compatible to multiple data types.
        /// </summary>
        public object Z { get; set; }

        /// <summary>
        ///     The Lat as an object to be compatible to multiple data types.
        /// </summary>
        public object Lat { get; set; }

        /// <summary>
        ///     The Lon as an object to be compatible to multiple data types.
        /// </summary>
        public object Lon { get; set; }

        /// <summary>
        ///     The label of the point, e.g. the slice of a pie or sunburst chart.
        /// </summary>
        public object Label { get; set; }

        /// <summary>
        ///     The value of the point, e.g. the size of a pie slice.
        /// </summary>
        public object Value { get; set; }

        /// <summary>
        ///     The customdata entry of the point, as given in the trace.
        /// </summary>
        public object CustomData { get; set; }
    }

    /// <summary>
    ///     A single event can have one selected point.
    /// </summary>
    public class LegendEventDataPoint
    {
        /// <summary>
        ///      The zero-based point number. Can be used to identify the trace.
        /// </summary>
        public object CurveNumber { get; set; }

        /// <summary>
        ///     The zero-based point number. Can be used to identify the expanded trace
        /// </summary>
        public object ExpandedIndex { get; set; }
    }
}
