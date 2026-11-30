const scriptCache = new Map();
let plotlyReady = false;
const plotlyReadyCallbacks = [];

export async function importScript(id, scriptUrl) {
    return new Promise((resolve, reject) => {
        var existingElement = document.getElementById(id);
        if (existingElement) {
            if (existingElement.dataset.originalSrc === scriptUrl) {
                resolve();
                return;
            } else {
                existingElement.remove();
            }
        }

        // Temporarily disable AMD
        const originalDefine = window.define;
        window.define = undefined;

        const script = document.createElement('script');
        script.id = id;
        script.src = scriptUrl;
        script.dataset.originalSrc = scriptUrl;
        script.type = 'text/javascript';
        script.async = true;

        script.onload = () => {
            window.define = originalDefine; //restore AMD
            scriptCache.set(id, scriptUrl);
            plotlyReady = true;
            plotlyReadyCallbacks.forEach(callback => callback());
            plotlyReadyCallbacks.length = 0;
            resolve();
        };
        script.onerror = (error) => {
            window.define = originalDefine; //restore AMD
            reject(new Error(`Failed to load script ${scriptUrl}: ${error.message}`));
        };
        document.head.appendChild(script);
    });
}

function onPlotlyReady(divId, callback) {
    //check the plot has not been derendered before attempting to do anything
    if (divId != null && document.getElementById(divId) == null) {
        return;
    }
    else if (plotlyReady) {
        callback();
    } else {
        plotlyReadyCallbacks.push(callback);
    }
}

export function newPlot(id, data = [], layout = {}, config = {}, frames = []) {
    onPlotlyReady(id, () => {
        window.Plotly.newPlot(id, data, layout, config, frames);
    });
}

export function react(id, data = [], layout = {}, config = {}, frames = []) {
    onPlotlyReady(id, () => {
        window.Plotly.react(id, data, layout, config, frames);
    });
}

export function update(id, dataUpdate, layoutUpdate, indices) {
    onPlotlyReady(id, () => {
        if (layoutUpdate == null) {
            layoutUpdate = {};
        }
        if (dataUpdate == null) {
            dataUpdate == {};
        }
        if (indices == null) {
            window.Plotly.update(id, dataUpdate, layoutUpdate);
        } else {
            window.Plotly.update(id, dataUpdate, layoutUpdate, indices);
        }
    });
}

// NOTE: this file's name carries the package version by convention (see InteropPath in
// PlotlyJsInterop.cs), which is what keeps cached clients from picking up a mismatched module. The
// normalization below changes behaviour, so releasing it requires renaming this file to the new version
// and updating that constant.

// plotly's typed array spec, {dtype, bdata}, is decoded only while attributes are being coerced.
// Plotly.newPlot and Plotly.react go through coercion; Plotly.extendTraces and Plotly.prependTraces do not.
// Two things therefore break as soon as a trace was sent in encoded form:
//
//   1. gd.data[i].x IS the spec object. gd.data holds the untouched input - the decoded array only exists
//      in gd._fullData - and extendTraces takes its append target from gd.data and validates
//      isArrayOrTypedArray on it, throwing "cannot extend missing or non-array attribute: x".
//   2. extendTraces additionally requires target.constructor === insert.constructor, so even a decoded
//      Float64Array target rejects a plain Array of new points.
//
// normalizeForExtend fixes both in place before delegating. It is a no-op for payloads that contain no
// spec and whose types already match, so it is safe no matter how the payload was produced.
const typedArrayConstructors = {
    f8: Float64Array,
    f4: Float32Array,
    i4: Int32Array,
    i2: Int16Array,
    i1: Int8Array,
    u4: Uint32Array,
    u2: Uint16Array,
    u1: Uint8Array
};

function isTypedArraySpec(value) {
    return value != null
        && typeof value === 'object'
        && !Array.isArray(value)
        && typeof value.dtype === 'string'
        && typeof value.bdata === 'string';
}

function decodeTypedArraySpec(spec) {
    const constructor = typedArrayConstructors[spec.dtype];
    if (constructor == null) {
        return null;
    }

    const binary = atob(spec.bdata);
    const bytes = new Uint8Array(binary.length);
    for (let i = 0; i < binary.length; i++) {
        bytes[i] = binary.charCodeAt(i);
    }

    return new constructor(bytes.buffer);
}

function normalizeForExtend(id, data, indices) {
    const plot = document.getElementById(id);
    if (plot == null || !Array.isArray(plot.data)) {
        return;
    }

    const targetIndices = Array.isArray(indices) ? indices : [indices];

    Object.keys(data).forEach(attribute => {
        const inserts = data[attribute];
        if (!Array.isArray(inserts)) {
            return;
        }

        targetIndices.forEach((rawIndex, position) => {
            // Plotly accepts negative indices as offsets from the end.
            const traceIndex = rawIndex < 0 ? plot.data.length + rawIndex : rawIndex;
            const trace = plot.data[traceIndex];
            if (trace == null) {
                return;
            }

            let target = trace[attribute];
            if (isTypedArraySpec(target)) {
                const decoded = decodeTypedArraySpec(target);
                if (decoded == null) {
                    return;
                }
                // Written back so the next extend finds a real array and this runs once per trace.
                trace[attribute] = decoded;
                target = decoded;
            }

            let insert = inserts[position];
            if (isTypedArraySpec(insert)) {
                const decoded = decodeTypedArraySpec(insert);
                if (decoded != null) {
                    insert = decoded;
                }
            }

            if (target != null && insert != null && target.constructor !== insert.constructor) {
                // null marks a gap in a plain array; a typed array would turn it into 0, NaN keeps the gap.
                insert = ArrayBuffer.isView(target)
                    ? target.constructor.from(insert, value => value == null ? NaN : value)
                    : Array.from(insert);
            }

            inserts[position] = insert;
        });
    });
}

export function extendTraces(id, x, y, indices, max) {
    onPlotlyReady(id, () => {
        var data = {};
        if (x != null) {
            data["x"] = x;
        }
        if (y != null) {
            data["y"] = y;
        }
        normalizeForExtend(id, data, indices);
        if (max != null) {
            window.Plotly.extendTraces(id, data, indices, max);
        } else {
            window.Plotly.extendTraces(id, data, indices);
        }
    });
}

export function extendTraces3D(id, x, y, z, indices, max) {
    onPlotlyReady(id, () => {
        var data = {};
        if (x != null) {
            data["x"] = x;
        }
        if (y != null) {
            data["y"] = y;
        }
        if (z != null) {
            data["z"] = z;
        }

        normalizeForExtend(id, data, indices);
        if (max != null) {
            window.Plotly.extendTraces(id, data, indices, max);
        } else {
            window.Plotly.extendTraces(id, data, indices);
        }
    });
}

export function prependTraces(id, x = null, y = null, indices = [0], max) {
    onPlotlyReady(id, () => {
        var data = {};
        if (x != null) {
            data["x"] = x;
        }
        if (y != null) {
            data["y"] = y;
        }
        normalizeForExtend(id, data, indices);
        if (max != null) {
            window.Plotly.prependTraces(id, data, indices, max);
        }
        else {
            window.Plotly.prependTraces(id, data, indices);
        }
    });
}

export function prependTraces3D(id, x = null, y = null, z = null, indices = [0], max) {
    onPlotlyReady(id, () => {
        var data = {};
        if (x != null) {
            data["x"] = x;
        }
        if (y != null) {
            data["y"] = y;
        }
        if (z != null) {
            data["z"] = z;
        }

        normalizeForExtend(id, data, indices);
        if (max != null) {
            window.Plotly.prependTraces(id, data, indices, max);
        }
        else {
            window.Plotly.prependTraces(id, data, indices);
        }
    });
}

export function addTrace(id, data = {}, index = null) {
    onPlotlyReady(id, () => {
        if (index != null) {
            window.Plotly.addTraces(id, [data], [index]);
        } else {
            window.Plotly.addTraces(id, [data]);
        }
    });
}

export function deleteTrace(id, index) {
    onPlotlyReady(id, () => {
        window.Plotly.deleteTraces(id, index);
    });
}

export function purge(id) {
    onPlotlyReady(id, () => {
        window.Plotly.purge(id);
    });
}

export function relayout(id, layout = {}) {
    onPlotlyReady(id, () => {
        window.Plotly.relayout(id, layout);
    });
}

export function restyle(id, data, indices) {
    onPlotlyReady(id, () => {
        window.Plotly.restyle(id, data, indices);
    });
}

export function toImage(id, format, height, width) {
    return new Promise((resolve) => {
        onPlotlyReady(id, () => {
            resolve(window.Plotly.toImage(id, { format: format, height: height, width: width }));
        });
    });
}

export function toImageFromChartData(chartData, format, height, width) {
    return new Promise((resolve) => {
        onPlotlyReady(null, () => {
            resolve(window.Plotly.toImage(chartData, { format: format, height: height, width: width }));
        });
    });
}

export function downloadImage(id, format, height, width, filename) {
    return new Promise((resolve) => {
        onPlotlyReady(id, () => {
            resolve(window.Plotly.downloadImage(id, { format: format, height: height, width: width, filename: filename }));
        });
    });
}

export function subscribeLegendClickEvent(dotNetObj, id) {
    onPlotlyReady(id, () => {
        var plot = document.getElementById(id);
        plot.on('plotly_legendclick', function (data) {
            dotNetObj.invokeMethodAsync('LegendClickEvent', {
                CurveNumber: data.curveNumber,
                ExpandedIndex: data.expandedIndex
            });
        });
    });
}

export function subscribeSelectedEvent(dotNetObj, id) {
    onPlotlyReady(id, () => {
        var plot = document.getElementById(id);
        plot.on('plotly_selected', function (data) {
            dotNetObj.invokeMethodAsync('SelectedEvent',
                data.points.map(function (d) {
                    return {
                        TraceIndex: d.fullData.index,
                        PointIndex: d.pointIndex,
                        PointNumber: d.pointNumber,
                        CurveNumber: d.curveNumber,
                        Text: d.text,
                        X: d.x,
                        Y: d.y,
                        Z: d.z,
                        Lat: d.lat,
                        Lon: d.lon
                    };
                }));
        });
    });
}

export function subscribeClickEvent(dotNetObj, id) {
    onPlotlyReady(id, () => {
        var plot = document.getElementById(id);
        plot.on('plotly_click', function (data) {
            dotNetObj.invokeMethodAsync('ClickEvent',
                data.points.map(function (d) {
                    return {
                        TraceIndex: d.fullData.index,
                        PointIndex: d.pointIndex,
                        PointNumber: d.pointNumber,
                        CurveNumber: d.curveNumber,
                        Text: d.text,
                        X: d.x,
                        Y: d.y,
                        Z: d.z,
                        Lat: d.lat,
                        Lon: d.lon
                    };
                }));
        });
    });
}

export function subscribeHoverEvent(dotNetObj, id) {
    onPlotlyReady(id, () => {
        var plot = document.getElementById(id);
        plot.on('plotly_hover', function (data) {
            dotNetObj.invokeMethodAsync('HoverEvent',
                data.points.map(function (d) {
                    return {
                        TraceIndex: d.fullData.index,
                        PointIndex: d.pointIndex,
                        PointNumber: d.pointNumber,
                        CurveNumber: d.curveNumber,
                        Text: d.text,
                        X: d.x,
                        Y: d.y,
                        Z: d.z,
                        Lat: d.lat,
                        Lon: d.lon
                    };
                }));
        });
    });
}

export function subscribeRelayoutEvent(dotNetObj, id) {
    onPlotlyReady(id, () => {
        var plot = document.getElementById(id);

        plot.on('plotly_relayout', function (eventdata) {
            // A script that moves the range itself, e.g. every animation frame, marks its own relayouts so .NET is not called for each.
            if (typeof plot.__ignoreRelayout === 'function' && plot.__ignoreRelayout(eventdata)) return;
            var x = eventdata["xaxis.range"] ?? eventdata.xaxis?.range;
            var x1 = eventdata["xaxis.range[0]"];
            var x2 = eventdata["xaxis.range[1]"];

            var y = eventdata["yaxis.range"] ?? eventdata.yaxis?.range;
            var y1 = eventdata["yaxis.range[0]"] 
            var y2 = eventdata["yaxis.range[1]"];

            var z = eventdata["zaxis.range"] ?? eventdata.zaxis?.range;
            var z1 = eventdata["zaxis.range[0]"];
            var z2 = eventdata["zaxis.range[1]"];

            var result = {};

            if (x) {
                result.XRange = x;
            } else if (x1 && x2) {
                result.XRange = [x1, x2];
            }

            if (y) {
                result.YRange = y;
            } else if (y1 && y2) {
                result.YRange = [y1, y2];
            }

            if (z) {
                result.ZRange = z;
            } else if (z1 && z2) {
                result.ZRange = [z1, z2];
            }

            result.RawData = eventdata;

            dotNetObj.invokeMethodAsync('RelayoutEvent', result);
        });
    });
}

export function subscribeRestyleEvent(dotNetObj, id) {
    onPlotlyReady(id, () => {
        var plot = document.getElementById(id);
        plot.on('plotly_restyle', function (eventdata) {
            var result = {};
            result.Changes = eventdata[0];
            result.Indices = eventdata[1];

            dotNetObj.invokeMethodAsync('RestyleEvent', result);
        });
    });
}
