// Run with: node --test Plotly.Blazor.Tests/js/*.test.mjs
// The interop script in a fake DOM: script tags load when the test says so.
import test from 'node:test';
import assert from 'node:assert/strict';

const elements = new Map();
const scripts = [];
globalThis.window = {};
globalThis.document = {
    getElementById: id => elements.get(id) ?? null,
    createElement: () => ({ dataset: {}, remove() { elements.delete(this.id); } }),
    head: { appendChild: script => { elements.set(script.id, script); scripts.push(script); } }
};
const interop = await import(new URL('../../Plotly.Blazor/wwwroot/plotly-interop-8.0.0.js', import.meta.url));
const tick = () => new Promise(r => setTimeout(r));
const settled = promise => Promise.race([promise.then(() => true, () => true), new Promise(r => setTimeout(() => r(false), 20))]);

test('a failed load rejects and the next chart tries again', async () => {
    const first = interop.importScript('plotly-import', 'plotly.js');
    await tick();
    scripts.at(-1).onerror({ message: '404' });
    await assert.rejects(first, /Failed to load script plotly.js/);
    assert.equal(document.getElementById('plotly-import'), null);
});

test('a second chart waits while the script still loads, so its newPlot finds Plotly', async () => {
    const first = interop.importScript('plotly-import', 'plotly.js');
    const second = interop.importScript('plotly-import', 'plotly.js');
    assert.equal(await settled(second), false, 'must not report ready while the tag still loads');

    const plotted = [];
    window.Plotly = { newPlot: (id, figure) => plotted.push([id, figure]) };
    elements.set('chart', {});
    scripts.at(-1).onload();
    await Promise.all([first, second]);
    interop.newPlot('chart', [{ y: [1] }], {}, {}, [{ name: 'f', data: { y: [2] } }]);
    assert.equal(plotted.length, 1, 'newPlot runs right in the awaited call, not later from a queue');
    // plotly.js reads frames only from a figure object, and each frame's data as a list
    assert.deepEqual(plotted[0], ['chart', { data: [{ y: [1] }], layout: {}, config: { showSendToCloud: false }, frames: [{ name: 'f', data: [{ y: [2] }] }] }]);
});

test('a second bundle starts loading only after the first one is done', async () => {
    const before = scripts.length;
    const full = interop.importScript('plotly-import', 'plotly-full.js');
    const basic = interop.importScript('plotly-import', 'plotly-basic.js');
    await tick();
    assert.equal(scripts.length, before + 1, 'the basic bundle waits');
    scripts.at(-1).onload();
    await full;
    await tick();
    assert.equal(scripts.length, before + 2);
    scripts.at(-1).onload();
    await basic;
});

test('an image of a removed plot settles instead of holding the chart', async () => {
    assert.equal(await settled(interop.toImage('gone', 'png', 1, 1)), true);
    assert.equal(await settled(interop.downloadImage('gone', 'png', 1, 1, 'f')), true);
});

test('event points carry label, value and customdata, and a cleared selection sends no points', async () => {
    const handlers = {};
    elements.set('events', { on: (name, handler) => { handlers[name] = handler; } });
    const sent = [];
    const dotNet = { invokeMethodAsync: (method, points) => sent.push([method, points]) };
    interop.subscribeSelectedEvent(dotNet, 'events');
    interop.subscribeUnhoverEvent(dotNet, 'events');
    interop.subscribeDoubleClickEvent(dotNet, 'events');

    handlers.plotly_selected(undefined);
    handlers.plotly_unhover({ points: [{ fullData: { index: 1 }, label: 'slice', value: 3, customdata: { id: 7 } }] });
    handlers.plotly_doubleclick();

    assert.deepEqual(sent[0], ['SelectedEvent', []]);
    assert.equal(sent[1][0], 'UnhoverEvent');
    assert.deepEqual([sent[1][1][0].TraceIndex, sent[1][1][0].Label, sent[1][1][0].Value, sent[1][1][0].CustomData], [1, 'slice', 3, { id: 7 }]);
    assert.deepEqual(sent[2], ['DoubleClickEvent', undefined]);
});

test('the share-to-cloud button stays off unless the config asks for it', () => {
    const configs = [];
    window.Plotly = { newPlot: (id, figure) => configs.push(figure.config), react: (id, figure) => configs.push(figure.config) };
    elements.set('cloud', {});
    interop.newPlot('cloud', [], {}, { responsive: true });
    interop.react('cloud', [], {}, null);
    interop.newPlot('cloud', [], {}, { showSendToCloud: true });
    assert.deepEqual(configs, [{ showSendToCloud: false, responsive: true }, { showSendToCloud: false }, { showSendToCloud: true }]);
});
