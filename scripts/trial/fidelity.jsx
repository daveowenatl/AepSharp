// AepSharp trial fidelity: which of the calls the trial probes make does this host's script model support?
// The caller prepends a header that sets TRIAL: { host, input, output }. Writes one line (in After Effects also
// <output>.json, and the report is the script's value),
//   TRIALFIDELITY {"open": {ok, error, value}, "walk": ..., "valueAtTime-post", "valueAtTime-pre", "keyTime", "save",
//                  "render-frame", "write-file"}
// ES3 only and no JSON (After Effects' ExtendScript), like dump.jsx.

(function () {
    function str(s) {
        var out = '"', i, c, code, hex;
        for (i = 0; i < s.length; i++) {
            c = s.charAt(i);
            code = s.charCodeAt(i);
            if (c === '"') out += '\\"';
            else if (c === '\\') out += '\\\\';
            else if (code < 32 || code === 0x2028 || code === 0x2029) {
                hex = code.toString(16);
                while (hex.length < 4) hex = '0' + hex;
                out += '\\u' + hex;
            } else out += c;
        }
        return out + '"';
    }

    function json(v) {
        var parts = [], k, i;
        if (v === null || v === undefined) return 'null';
        if (typeof v === 'number') return isFinite(v) ? String(v) : 'null';
        if (typeof v === 'boolean') return v ? 'true' : 'false';
        if (typeof v === 'string') return str(v);
        if (v instanceof Array) {
            for (i = 0; i < v.length; i++) parts.push(json(v[i]));
            return '[' + parts.join(',') + ']';
        }
        for (k in v) if (v.hasOwnProperty(k)) parts.push(str(k) + ':' + json(v[k]));
        return '{' + parts.join(',') + '}';
    }

    var report = {}, openFailed = null;
    function probe(call, f) {
        // After a failed open another project may be open: nothing may run on it (least of all save).
        if (openFailed !== null) {
            report[call] = { ok: false, error: 'open failed: ' + openFailed, value: null };
            return;
        }
        try {
            var value = f();
            report[call] = { ok: true, error: null, value: value === undefined ? null : value };
        } catch (e) {
            report[call] = { ok: false, error: String(e) || 'failed without a message', value: null };
        }
    }

    function comp(prefix) {
        var i, it;
        for (i = 1; i <= app.project.numItems; i++) {
            it = app.project.item(i);
            if (it instanceof CompItem && it.name.indexOf(prefix) === 0) return it;
        }
        throw new Error('no composition starting ' + prefix);
    }

    function opacity() { return comp('060-').layer(1).property('ADBE Transform Group').property('ADBE Opacity'); }

    // After Effects' way first; if the host can't open a project that way, EffectCraft's import keeps the rest testable.
    // A modal dialog would stop an unattended run: After Effects is asked to suppress them.
    if (typeof app.beginSuppressDialogs === 'function') app.beginSuppressDialogs();
    probe('open', function () {
        if (!app.open(new File(TRIAL.input))) throw new Error('did not open ' + TRIAL.input);
        return app.project.numItems;
    });
    if (!report.open.ok) {
        if (TRIAL.host === 'effectcraft') {
            try { app.run('file.importAep', { path: TRIAL.input, allowLosses: true }); }
            catch (e) { openFailed = 'import: ' + e; }
        } else openFailed = report.open.error;
    }

    probe('walk', function () {
        var comps = 0, layers = 0, i, it;
        for (i = 1; i <= app.project.numItems; i++) {
            it = app.project.item(i);
            if (it instanceof CompItem) { comps++; layers += it.numLayers; }
        }
        return [comps, layers];
    });
    probe('valueAtTime-post', function () { return opacity().valueAtTime(0.5, false); });
    probe('valueAtTime-pre', function () { return opacity().valueAtTime(0.5, true); });
    probe('keyTime', function () {
        var p = comp('641-').layer(1).property('ADBE Transform Group').property('ADBE Position');
        return [p.keyTime(1), p.keyTime(2)];
    });
    probe('save', function () {
        var f = new File(TRIAL.output + '.aep');
        // A file left by an earlier run at the same path must not pass a save that wrote nothing.
        if (f.exists && !f.remove()) throw new Error('could not remove an earlier ' + f.fsName);
        app.project.save(f);
        if (!f.exists) throw new Error('save reported no error but wrote no file');
        return f.fsName.length > 0;
    });
    probe('render-frame', function () {
        // Only the probe's own item renders: a project saved with queued jobs would write to their own outputs.
        var queue = app.project.renderQueue, c = comp('641-'), held = [], i, item, f,
            names = ['.png', '_00000.png', '00000.png', '_0.png'];
        // Frames left by an earlier run at the same path must not pass a render that wrote nothing.
        for (i = 0; i < names.length; i++) {
            f = new File(TRIAL.output + names[i]);
            if (f.exists && !f.remove()) throw new Error('could not remove an earlier ' + f.fsName);
        }
        try {
            for (i = 1; i <= queue.numItems; i++) {
                if (queue.item(i).render) { held.push(queue.item(i)); queue.item(i).render = false; }
            }
            item = queue.items.add(c);
            item.timeSpanStart = 0;
            item.timeSpanDuration = c.frameDuration;
            item.outputModule(1).file = new File(TRIAL.output + '.png');
            queue.render();
        } finally {
            // The queue as it was: the jobs held back go back on, and the probe's own item goes.
            for (i = 0; i < held.length; i++) held[i].render = true;
            if (item) item.remove();
        }
        // One frame may be written as the named file or as the first of a numbered sequence.
        for (i = 0; i < names.length; i++) {
            f = new File(TRIAL.output + names[i]);
            if (f.exists) return true;
        }
        throw new Error('render reported no error but wrote no file named ' + TRIAL.output + '[_00000].png');
    });
    probe('write-file', function () {
        var f = new File(TRIAL.output + '.txt');
        f.encoding = 'UTF-8';
        if (!f.open('w')) throw new Error('open for writing failed: ' + f.error);
        if (!f.write('fidelity')) throw new Error('write failed: ' + f.error);
        if (!f.close()) throw new Error('close failed: ' + f.error);
        return f.exists;
    });

    if (typeof app.endSuppressDialogs === 'function') app.endSuppressDialogs(false);
    var text = json(report), out;
    writeLn('TRIALFIDELITY ' + text);
    // After Effects has no standard output: the report also goes to <output>.json (EffectCraft can't write files).
    if (TRIAL.host === 'aftereffects') {
        out = new File(TRIAL.output + '.json');
        out.encoding = 'UTF-8';
        if (!out.open('w') || !out.write(text) || !out.close())
            throw new Error('could not write ' + out.fsName + ': ' + out.error);
    }
    return text;
})();
