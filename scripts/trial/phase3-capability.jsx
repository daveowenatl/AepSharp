// AepSharp trial, phase 3 capability: can EffectCraft make one change through its object model and export it?
// The caller prepends a header that sets TRIAL: { input, output, baseline, op, comp, layer }. The script imports the
// input with losses allowed, exports it unedited to TRIAL.baseline, makes the change, exports to TRIAL.output, and writes
//   TRIALCAP {"op", "ok", "error", "baselineLosses", "exportLosses", "addedLosses"}
// ok is true only when the export's loss details equal the baseline's as multisets, after a removal drops the details
// that name what it removed (R2, D3; R13, D14). EffectCraft only, so JSON is available.

(function () {
    var result = { op: TRIAL.op, ok: false, error: null, baselineLosses: [], exportLosses: [], addedLosses: [] };

    function details(exported) {
        var out = [], i, j, losses = exported && exported.report ? exported.report.losses : null;
        if (!losses) return out;
        // A loss of another shape (another build) is kept as text, so it still counts and never throws.
        for (i = 0; i < losses.length; i++) {
            if (!losses[i] || !(losses[i].details instanceof Array)) { out.push('a loss with no details: ' + JSON.stringify(losses[i])); continue; }
            for (j = 0; j < losses[i].details.length; j++)
                out.push(typeof losses[i].details[j] === 'string' ? losses[i].details[j] : 'a loss detail of another shape: ' + JSON.stringify(losses[i].details[j]));
        }
        return out;
    }

    function comp(name) {
        var i, it;
        for (i = 1; i <= app.project.numItems; i++) {
            it = app.project.item(i);
            if (it instanceof CompItem && (name === '' || it.name === name)) return it;
        }
        throw new Error('no composition ' + name);
    }

    function footage() {
        var i, it;
        for (i = 1; i <= app.project.numItems; i++) {
            it = app.project.item(i);
            if (it instanceof FootageItem && it.file) return it;
        }
        throw new Error('no file footage');
    }

    function effect(layer, n) { return layer.property('ADBE Effect Parade').property(n); }

    // Each op changes the project and returns the text a removed object's loss details contain (or null).
    var ops = {
        'add-marker': function (c, l) { l.property('ADBE Marker').setValueAtTime(0.5, new MarkerValue('Added')); return null; },
        'remove-marker': function (c, l) { l.property('ADBE Marker').removeKey(1); return null; },
        'add-hold-key-checkbox': function (c, l) {
            var p = effect(l, 1).property(1);
            p.setValueAtTime(0, 1);
            p.setValueAtTime(1, 0);
            p.setInterpolationTypeAtKey(1, KeyframeInterpolationType.HOLD);
            return null;
        },
        'add-hold-key-popup': function (c, l) {
            var p = effect(l, 1).property('ADBE HUE SATURATION-0002');
            p.setValueAtTime(0, 1);
            p.setValueAtTime(1, 2);
            p.setInterpolationTypeAtKey(1, KeyframeInterpolationType.HOLD);
            return null;
        },
        'remove-key': function (c, l) { l.property('ADBE Transform Group').property('ADBE Position').removeKey(1); return null; },
        'add-mask': function (c, l) {
            var m = l.property('ADBE Mask Parade').addProperty('ADBE Mask Atom'), s = new Shape();
            s.vertices = [[0, 0], [100, 0], [100, 100], [0, 100]];
            s.closed = true;
            m.property('ADBE Mask Shape').setValue(s);
            return null;
        },
        'remove-mask': function (c, l) { l.property('ADBE Mask Parade').property(1).remove(); return null; },
        'add-effect': function (c, l) { l.property('ADBE Effect Parade').addProperty('ADBE Slider Control'); return null; },
        'add-repeat-effect': function (c, l) { l.property('ADBE Effect Parade').addProperty('ADBE Slider Control'); return null; },
        'remove-effect': function (c, l) {
            var name = effect(l, 1).name;
            effect(l, 1).remove();
            return c.name + ": '" + l.name + "' has the effect '" + name + "'";
        },
        'add-solid-layer': function (c) { c.layers.addSolid([0, 0.5, 1], 'Added Solid', 100, 100, 1); return null; },
        'add-null-layer': function (c) { c.layers.addNull(); return null; },
        'add-text-layer': function (c) { c.layers.addText('Added'); return null; },
        'add-footage-layer': function (c) { c.layers.add(footage()); return null; },
        'remove-layer': function (c, l) { var removed = c.name + ": '" + l.name + "'"; l.remove(); return removed; },
        'add-composition': function () { app.project.items.addComp('Added', 640, 360, 1, 5, 25); return null; },
        'remove-composition': function (c) { var removed = c.name + ':'; c.remove(); return removed; }
    };

    try {
        app.run('file.importAep', { path: TRIAL.input, allowLosses: true });
        result.baselineLosses = details(app.run('file.exportAep', { path: TRIAL.baseline, allowLosses: true }));
        if (!ops[TRIAL.op]) throw new Error('unknown op ' + TRIAL.op);
        var c = TRIAL.op === 'add-composition' ? null : comp(TRIAL.comp);
        var removed = ops[TRIAL.op](c, c && TRIAL.layer > 0 ? c.layer(TRIAL.layer) : null);
        result.exportLosses = details(app.run('file.exportAep', { path: TRIAL.output, allowLosses: true }));

        var expected = [], i, k, rest;
        for (i = 0; i < result.baselineLosses.length; i++)
            if (!removed || result.baselineLosses[i].indexOf(removed) !== 0) expected.push(result.baselineLosses[i]);
        rest = result.exportLosses.slice(0);
        for (i = 0; i < expected.length; i++) {
            k = rest.indexOf(expected[i]);
            if (k < 0) throw new Error('a loss of the unedited export is missing: ' + expected[i]);
            rest.splice(k, 1);
        }
        result.addedLosses = rest;
        if (rest.length) throw new Error('the change added losses: ' + rest.join(' | '));
        result.ok = true;
    } catch (e) {
        result.error = String(e);
    }
    writeLn('TRIALCAP ' + JSON.stringify(result));
})();
