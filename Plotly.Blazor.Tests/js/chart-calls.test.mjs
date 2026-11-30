// Run with: node --test Plotly.Blazor.Tests/js/*.test.mjs
// What each interop export hands to plotly.js, and what the event subscriptions send back to .NET.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readdirSync } from 'node:fs';

const elements = new Map();
const scripts = [];
globalThis.window = {};
globalThis.document = {
    getElementById: id => elements.get(id) ?? null,
    createElement: () => ({ dataset: {}, remove() { elements.delete(this.id); } }),
    head: { appendChild: script => { elements.set(script.id, script); scripts.push(script); } }
};
const wwwroot = new URL('../../Plotly.Blazor/wwwroot/', import.meta.url);
const interop = await import(new URL(readdirSync(wwwroot).find(f => /^plotly-interop-.*\.js$/.test(f)), wwwroot));

// window.Plotly records every call as [name, ...args]
const calls = [];
window.Plotly = new Proxy({}, { get: (_, name) => (...args) => { calls.push([name, ...args]); return `${String(name)}-result`; } });
const take = () => calls.splice(0);
const plot = (id, data) => { const div = { data, handlers: {}, on(name, handler) { this.handlers[name] = handler; } }; elements.set(id, div); return div; };
const spec = (Type, values) => ({ dtype: { Float64Array: 'f8', Int32Array: 'i4' }[Type.name], bdata: Buffer.from(new Type(values).buffer).toString('base64') });

test('calls made before plotly.js has loaded run in order once it has', async () => {
    plot('early');
    const loading = interop.importScript('plotly-import', 'plotly.js');
    interop.relayout('early', { width: 1 });
    interop.purge('early');
    assert.deepEqual(calls, [], 'nothing may reach plotly before the script is there');

    await new Promise(resolve => setTimeout(resolve)); // the script tag is added after earlier loads settle
    scripts.at(-1).onload();
    await loading;
    assert.deepEqual(take(), [['relayout', 'early', { width: 1 }], ['purge', 'early']]);

    await interop.importScript('plotly-import', 'plotly.js');
    assert.equal(scripts.length, 1, 'a loaded script is not added again');
});

test('calls for a plot that is no longer on the page are dropped', () => {
    interop.relayout('gone', {});
    interop.extendTraces('gone', [[1]], null, [0]);
    assert.deepEqual(take(), []);
});

test('trace and frame calls pass their arguments through, leaving out what was not given', () => {
    plot('p');
    interop.addTrace('p', { name: 'a' });
    interop.addTrace('p', { name: 'b' }, 1);
    interop.deleteTrace('p', 2);
    interop.addTraces('p', [{}, {}]);
    interop.addTraces('p', [{}], [0]);
    interop.deleteTraces('p', [0, 1]);
    interop.moveTraces('p', [0]);
    interop.moveTraces('p', [0], [1]);
    interop.addFrames('p', [{ name: 'f' }]);
    interop.animate('p', ['f']);
    interop.animate('p', null, { mode: 'next' });
    interop.restyle('p', { opacity: 0.5 }, [0]);

    assert.deepEqual(take(), [
        ['addTraces', 'p', [{ name: 'a' }]],
        ['addTraces', 'p', [{ name: 'b' }], [1]],
        ['deleteTraces', 'p', 2],
        ['addTraces', 'p', [{}, {}]],
        ['addTraces', 'p', [{}], [0]],
        ['deleteTraces', 'p', [0, 1]],
        ['moveTraces', 'p', [0]],
        ['moveTraces', 'p', [0], [1]],
        ['addFrames', 'p', [{ name: 'f' }]],
        ['animate', 'p', ['f'], {}],
        ['animate', 'p', null, { mode: 'next' }],
        ['restyle', 'p', { opacity: 0.5 }, [0]]
    ]);
});

test('update sends empty objects for missing parts and leaves out missing indices', () => {
    plot('u');
    interop.update('u', null, null, null);
    interop.update('u', { opacity: 1 }, { width: 2 }, [0]);
    assert.deepEqual(take(), [['update', 'u', {}, {}], ['update', 'u', { opacity: 1 }, { width: 2 }, [0]]]);
});

test('extend and prepend send only the given axes, and max only when set', () => {
    plot('e', [{ x: [0], y: [0], z: [0] }]);
    interop.extendTraces('e', [[1]], [[2]], [0]);
    interop.extendTraces('e', null, [[3]], [0], 5);
    interop.extendTraces3D('e', [[1]], null, [[4]], [0]);
    interop.extendTraces3D('e', null, [[2]], null, [0], 9);
    interop.prependTraces('e', [[1]], null, [0]);
    interop.prependTraces('e', null, [[1]], [0], 3);
    interop.prependTraces3D('e', null, null, [[7]], [0]);
    interop.prependTraces3D('e', [[1]], [[1]], null, [0], 2);

    assert.deepEqual(take(), [
        ['extendTraces', 'e', { x: [[1]], y: [[2]] }, [0]],
        ['extendTraces', 'e', { y: [[3]] }, [0], 5],
        ['extendTraces', 'e', { x: [[1]], z: [[4]] }, [0]],
        ['extendTraces', 'e', { y: [[2]] }, [0], 9],
        ['prependTraces', 'e', { x: [[1]] }, [0]],
        ['prependTraces', 'e', { y: [[1]] }, [0], 3],
        ['prependTraces', 'e', { z: [[7]] }, [0]],
        ['prependTraces', 'e', { x: [[1]], y: [[1]] }, [0], 2]
    ]);
});

test('extending a trace that was sent as a typed array spec decodes it once and matches the new points to it', () => {
    const div = plot('typed', [{ x: spec(Float64Array, [1, 2]), y: [1, 2] }, { x: spec(Int32Array, [5]) }]);

    interop.extendTraces('typed', [[3, null]], [[3, 4]], [0]);
    interop.extendTraces3D('typed', [[6]], null, null, [-1]);

    assert.ok(div.data[0].x instanceof Float64Array, 'decoded and written back into the plot data');
    assert.deepEqual([...div.data[0].x], [1, 2]);
    assert.ok(div.data[1].x instanceof Int32Array, 'a negative index addresses the last trace');
    const [[, , first], [, , second]] = take();
    assert.ok(first.x[0] instanceof Float64Array);
    assert.deepEqual([...first.x[0]], [3, NaN], 'a gap stays a gap (NaN), it does not become 0');
    assert.deepEqual(first.y, [[3, 4]], 'plain arrays on both sides stay as they are');
    assert.ok(second.x[0] instanceof Int32Array);
});

test('a spec with an unknown dtype and a new typed array next to a plain trace are handled without loss', () => {
    const div = plot('odd', [{ x: { dtype: 'c16', bdata: 'AAAA' } }, { x: [1] }]);
    const inserted = spec(Float64Array, [2]);

    interop.extendTraces('odd', [[1]], null, 0);
    interop.prependTraces('odd', [inserted], null, [1]);

    assert.deepEqual(div.data[0].x, { dtype: 'c16', bdata: 'AAAA' }, 'left for plotly to report');
    const [, [, , second]] = take();
    assert.ok(Array.isArray(second.x[0]), 'decoded, then turned into a plain array like the target');
    assert.deepEqual(second.x[0], [2]);
});

test('images resolve with what plotly returns, also for a figure that is not on the page', async () => {
    plot('img');
    assert.equal(await interop.toImage('img', 'png', 1, 2), 'toImage-result');
    assert.equal(await interop.downloadImage('img', 'svg', 3, 4, 'name'), 'downloadImage-result');
    assert.equal(await interop.toImageFromChartData({ data: [] }, 'jpeg', 5, 6), 'toImage-result');
    assert.deepEqual(take(), [
        ['toImage', 'img', { format: 'png', height: 1, width: 2 }],
        ['downloadImage', 'img', { format: 'svg', height: 3, width: 4, filename: 'name' }],
        ['toImage', { data: [] }, { format: 'jpeg', height: 5, width: 6 }]
    ]);
});

function subscribed(id) {
    const div = plot(id);
    const sent = [];
    const dotNet = { invokeMethodAsync: (method, payload) => sent.push([method, payload]) };
    return { div, sent, dotNet };
}

test('click, hover and legend click send the point data .NET expects', () => {
    const { div, sent, dotNet } = subscribed('ev');
    interop.subscribeClickEvent(dotNet, 'ev');
    interop.subscribeHoverEvent(dotNet, 'ev');
    interop.subscribeLegendClickEvent(dotNet, 'ev');
    const point = { fullData: { index: 2 }, pointIndex: 3, pointNumber: 4, curveNumber: 2, text: 't', x: 1, y: 2, z: 3, lat: 50, lon: 8 };

    div.handlers.plotly_click({ points: [point] });
    div.handlers.plotly_hover({ points: [{}] });
    div.handlers.plotly_legendclick({ curveNumber: 1, expandedIndex: 5 });

    assert.deepEqual(sent[0], ['ClickEvent', [{
        TraceIndex: 2, PointIndex: 3, PointNumber: 4, CurveNumber: 2, Text: 't', X: 1, Y: 2, Z: 3, Lat: 50, Lon: 8,
        Label: undefined, Value: undefined, CustomData: undefined
    }]]);
    assert.equal(sent[1][0], 'HoverEvent');
    assert.equal(sent[1][1][0].TraceIndex, undefined, 'a point without trace data does not throw');
    assert.deepEqual(sent[2], ['LegendClickEvent', { CurveNumber: 1, ExpandedIndex: 5 }]);
});

test('relayout reports the axis ranges in every form plotly uses, plus the raw data', () => {
    const { div, sent, dotNet } = subscribed('rl');
    interop.subscribeRelayoutEvent(dotNet, 'rl');

    div.handlers.plotly_relayout({ 'xaxis.range': [1, 2], yaxis: { range: [3, 4] }, 'zaxis.range[0]': 5, 'zaxis.range[1]': 6 });
    div.handlers.plotly_relayout({ 'xaxis.range[0]': 1, 'xaxis.range[1]': 2, 'yaxis.range[0]': 3, 'yaxis.range[1]': 4, zaxis: { range: [5, 6] } });
    div.handlers.plotly_relayout({ 'zaxis.range': [7, 8], width: 100 });

    assert.deepEqual(sent.map(([, r]) => [r.XRange, r.YRange, r.ZRange]), [
        [[1, 2], [3, 4], [5, 6]],
        [[1, 2], [3, 4], [5, 6]],
        [undefined, undefined, [7, 8]]
    ]);
    assert.deepEqual(sent[2][1].RawData, { 'zaxis.range': [7, 8], width: 100 });
    assert.ok(sent.every(([method]) => method === 'RelayoutEvent'));
});

test('a relayout the page marks as its own is not sent to .NET', () => {
    const { div, sent, dotNet } = subscribed('own');
    div.__ignoreRelayout = eventData => eventData.mine === true;
    interop.subscribeRelayoutEvent(dotNet, 'own');

    div.handlers.plotly_relayout({ mine: true });
    div.handlers.plotly_relayout({ mine: false });

    assert.equal(sent.length, 1);
});

test('a zoomed range that starts at 0 is reported', () => {
    const { div, sent, dotNet } = subscribed('zero');
    interop.subscribeRelayoutEvent(dotNet, 'zero');

    div.handlers.plotly_relayout({ 'xaxis.range[0]': 0, 'xaxis.range[1]': 10 });

    assert.deepEqual(sent[0][1].XRange, [0, 10]);
});

test('restyle sends the changes and the trace indices', () => {
    const { div, sent, dotNet } = subscribed('rs');
    interop.subscribeRestyleEvent(dotNet, 'rs');

    div.handlers.plotly_restyle([{ opacity: [0.5] }, [1]]);

    assert.deepEqual(sent, [['RestyleEvent', { Changes: { opacity: [0.5] }, Indices: [1] }]]);
});
