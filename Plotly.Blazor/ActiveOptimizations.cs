using System.Collections.Generic;

namespace Plotly.Blazor
{
    // Reports which of the staged performance optimizations this assembly was compiled with.
    //
    // Exists so that a benchmark run can prove what it measured. The optimization steps are compile-time
    // switches (see PlotlyOptLevel in the project file), which means a build at the wrong level produces
    // perfectly plausible numbers for the wrong code.
    internal static class ActiveOptimizations
    {
        public static IReadOnlyList<string> All { get; } = Collect();

        public static string Describe() => All.Count == 0 ? "none (baseline)" : string.Join(", ", All);

        // Identifies the wire format this build produces. Steps 1 and 2 are byte-identical to v7.2.0 and
        // therefore share the baseline variant; every step from 3 on has its own. The golden tests use this
        // to pick their set of expected files, so one test suite covers every level.
        public static string WireFormatVariant =>
#if PLOTLY_OPT5_BINARY_DATA
            "opt5";
#elif PLOTLY_OPT4_PRESERIALIZED_TRANSPORT
            "opt4";
#elif PLOTLY_OPT3_JSON_ELEMENT_PASSTHROUGH
            "opt3";
#else
            "baseline";
#endif

        private static string[] Collect()
        {
            var active = new List<string>();

#if PLOTLY_OPT1_PROPERTY_PLAN_CACHE
            active.Add("OPT1_PROPERTY_PLAN_CACHE");
#endif
#if PLOTLY_OPT2_COMPILED_ACCESSORS
            active.Add("OPT2_COMPILED_ACCESSORS");
#endif
#if PLOTLY_OPT3_JSON_ELEMENT_PASSTHROUGH
            active.Add("OPT3_JSON_ELEMENT_PASSTHROUGH");
#endif
#if PLOTLY_OPT4_PRESERIALIZED_TRANSPORT
            active.Add("OPT4_PRESERIALIZED_TRANSPORT");
#endif
#if PLOTLY_OPT5_BINARY_DATA
            active.Add("OPT5_BINARY_DATA");
#endif

            return active.ToArray();
        }
    }
}
