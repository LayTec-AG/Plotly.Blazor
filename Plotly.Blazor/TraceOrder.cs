using System.Collections.Generic;
using System.Linq;

namespace Plotly.Blazor
{
    /// <summary>
    ///     Keeps <see cref="PlotlyChart.Data" /> in the order plotly.js gives its traces, so .NET and the browser agree after
    ///     addTraces/moveTraces. The rules follow plotly.js (src/plot_api/plot_api.js, moveTraces and positivifyIndices).
    /// </summary>
    internal static class TraceOrder
    {
        /// <summary>Negative indices count from the end: -1 is the last of <paramref name="count" /> items.</summary>
        public static IEnumerable<int> Positive(IEnumerable<int> indices, int count) => indices.Select(i => i < 0 ? count + i : i);

        /// <summary>
        ///     The indices made positive; throws like plotly.js, which rejects the whole call, when one is outside the
        ///     <paramref name="count" /> items or two name the same item.
        /// </summary>
        public static int[] Checked(IEnumerable<int> indices, int count, string parameterName)
        {
            var positive = Positive(indices, count).ToArray();
            if (positive.Any(i => i < 0 || i >= count))
            {
                throw new System.ArgumentOutOfRangeException(parameterName, $"Each index must be within the {count} traces (negative ones count from the end).");
            }

            if (positive.Distinct().Count() != positive.Length)
            {
                throw new System.ArgumentException("Each index may appear only once.", parameterName);
            }

            return positive;
        }

        /// <summary>
        ///     Moves the items at <paramref name="current" /> so that item current[i] ends up at target[i]; without targets they go
        ///     to the end in the given order.
        /// </summary>
        public static void Move<T>(IList<T> items, IReadOnlyList<int> current, IReadOnlyList<int> target)
        {
            target ??= Enumerable.Range(0, current.Count).Select(i => i - current.Count).ToArray();
            var from = Positive(current, items.Count).ToArray();
            var to = Positive(target, items.Count).ToArray();

            var moving = from.Select((index, i) => (NewIndex: to[i], Item: items[index])).OrderBy(m => m.NewIndex).ToList();
            var staying = items.Where((_, index) => !from.Contains(index)).ToList();
            foreach (var (newIndex, item) in moving)
            {
                staying.Insert(newIndex, item);
            }

            items.Clear();
            foreach (var item in staying)
            {
                items.Add(item);
            }
        }
    }
}
