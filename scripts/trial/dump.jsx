// AepSharp trial dump: walks an open project through the After Effects scripting model and reports what the host
// reads, as one JSON document. The caller prepends a header that sets TRIAL:
//   { host: "effectcraft" | "aftereffects", input: path, output: path | null, samples: [{ comp, layer, path, time, mode }] }
// ES3 only (After Effects' ExtendScript): no let, const, arrow functions or JSON. Times are reported exactly as the
// scripting model gives them (composition time); AepSharp's tests convert them.

(function () {
    // ---- JSON writer (ExtendScript has no JSON object) ----
    function str(s) {
        var out = '"', i, c, code, hex;
        for (i = 0; i < s.length; i++) {
            c = s.charAt(i);
            code = s.charCodeAt(i);
            if (c === '"') out += '\\"';
            else if (c === '\\') out += '\\\\';
            else if (c === '\n') out += '\\n';
            else if (c === '\r') out += '\\r';
            else if (c === '\t') out += '\\t';
            else if (code < 32 || code === 0x2028 || code === 0x2029) {
                hex = code.toString(16);
                while (hex.length < 4) hex = '0' + hex;
                out += '\\u' + hex;
            } else out += c;
        }
        return out + '"';
    }

    function json(v) {
        var parts, k, i;
        if (v === null || v === undefined) return 'null';
        if (typeof v === 'number') return isFinite(v) ? String(v) : 'null';
        if (typeof v === 'boolean') return v ? 'true' : 'false';
        if (typeof v === 'string') return str(v);
        if (v instanceof Array) {
            parts = [];
            for (i = 0; i < v.length; i++) parts.push(json(v[i]));
            return '[' + parts.join(',') + ']';
        }
        parts = [];
        for (k in v) if (v.hasOwnProperty(k)) parts.push(str(k) + ':' + json(v[k]));
        return '{' + parts.join(',') + '}';
    }

    // ---- reading values ----
    function plain(v) {
        var i, out;
        if (v === null || v === undefined) return null;
        if (typeof v === 'number') return [v];
        if (typeof v === 'boolean') return [v ? 1 : 0];
        if (v instanceof Array) {
            out = [];
            for (i = 0; i < v.length; i++) {
                if (typeof v[i] !== 'number') return null;
                out.push(v[i]);
            }
            return out;
        }
        if (typeof v.text === 'string') return v.text; // a text document
        return null;
    }

    function attempt(f, record, field) {
        try { return f(); } catch (e) { record.error = (record.error ? record.error + '; ' : '') + field + ': ' + e; return null; }
    }

    var REPEATABLE = {
        'ADBE Effect Parade': true, 'ADBE Mask Parade': true, 'ADBE Text Animators': true,
        'ADBE Root Vectors Group': true, 'ADBE Vectors Group': true
    };
    // The host's own numbers: After Effects' PropertyType is 6812-6814, EffectCraft's 6212-6214.
    var HAS_TYPES = typeof PropertyType !== 'undefined';
    var PROPERTY = HAS_TYPES ? PropertyType.PROPERTY : 6812, INDEXED_GROUP = HAS_TYPES ? PropertyType.INDEXED_GROUP : 6813;

    function isRepeatable(group) {
        try { return REPEATABLE[group.matchName] === true || group.propertyType === INDEXED_GROUP; } catch (e) { return false; }
    }

    // Every host call a property can throw on is guarded: a failure is recorded on the owner (the layer for a child
    // it can't reach, the property for a read) and the walk goes on with the next child.
    function walk(group, prefix, props, owner) {
        var n = 0, i, child, segment, path, rec, k, leaf;
        n = attempt(function () { return group.numProperties || 0; }, owner, (prefix || 'layer') + ' numProperties') || 0;
        for (i = 1; i <= n; i++) {
            child = attempt(function () { return group.property(i); }, owner, (prefix || 'layer') + ' property ' + i);
            if (!child) continue;
            rec = { path: null, matchName: null, value: null, numKeys: 0, keys: [], expression: null,
                    expressionEnabled: false, enabled: true };
            rec.matchName = attempt(function () { return child.matchName; }, owner, (prefix || 'layer') + ' property ' + i + ' matchName');
            if (rec.matchName === null) continue;
            segment = prefix && isRepeatable(group) ? '#' + i : rec.matchName; // a layer itself reports as an indexed group
            path = prefix ? prefix + '/' + segment : segment;
            rec.path = path;
            rec.enabled = attempt(function () { return child.enabled; }, rec, 'enabled') !== false;
            leaf = attempt(function () { return child.numProperties === undefined || child.propertyType === PROPERTY; }, rec, 'propertyType');
            if (leaf === null) { props.push(rec); continue; }
            if (leaf) {
                // .value is after expressions; the stored value is the pre-expression one (time 0: a static value
                // is the same at every time, and an animated one is compared through its keys).
                rec.value = attempt(function () {
                    return plain(typeof child.valueAtTime === 'function' ? child.valueAtTime(0, true) : child.value);
                }, rec, 'value');
                rec.numKeys = attempt(function () { return child.numKeys || 0; }, rec, 'numKeys') || 0;
                for (k = 1; k <= rec.numKeys; k++) {
                    rec.keys.push({
                        time: attempt(function () { return child.keyTime(k); }, rec, 'keyTime'),
                        value: attempt(function () { return plain(child.keyValue(k)); }, rec, 'keyValue')
                    });
                }
                rec.expression = attempt(function () { return child.expression || null; }, rec, 'expression');
                rec.expressionEnabled = attempt(function () { return !!child.expressionEnabled; }, rec, 'expressionEnabled') === true;
                props.push(rec);
            } else {
                props.push(rec);
                walk(child, path, props, owner);
            }
        }
    }

    function markers(property) {
        var out = [], i, m;
        if (!property) return out;
        for (i = 1; i <= property.numKeys; i++) {
            m = property.keyValue(i);
            out.push({ time: property.keyTime(i), duration: m.duration, comment: m.comment });
        }
        return out;
    }

    function textOf(layer, rec) {
        var doc, td, runs = [], i, r, len;
        doc = attempt(function () { return layer.property('ADBE Text Properties').property('ADBE Text Document'); }, rec, 'text');
        if (!doc) return null;
        td = attempt(function () { return doc.value; }, rec, 'text');
        if (!td) return null;
        len = td.text.length;
        // After Effects throws reading a style a run doesn't have (a fill when there is none): the read is recorded
        // on the layer and the run keeps null, so one text layer can't stop the dump.
        function style(source, name) { return attempt(function () { return source[name]; }, rec, 'text ' + name); }
        function run(source, start, length) {
            return { start: start, length: length, font: style(source, 'font'), size: style(source, 'fontSize'),
                     fill: plain(style(source, 'fillColor')) };
        }
        if (typeof td.characterRange === 'function') {
            for (i = 0; i < len; i++) {
                r = attempt(function () { return run(td.characterRange(i, i + 1), i, 1); }, rec, 'text run');
                if (!r) break;
                if (runs.length && runs[runs.length - 1].font === r.font && runs[runs.length - 1].size === r.size &&
                    String(runs[runs.length - 1].fill) === String(r.fill)) runs[runs.length - 1].length++;
                else runs.push(r);
            }
            return { string: td.text, runsSource: 'characters', runs: runs };
        }
        return { string: td.text, runsSource: 'document', runs: [run(td, 0, len)] };
    }

    function layerOf(layer) {
        var rec = { index: layer.index, name: layer.name, enabled: true, startTime: null, stretch: null, source: null,
                    markers: [], text: null, props: [] };
        rec.enabled = attempt(function () { return layer.enabled; }, rec, 'enabled') !== false;
        rec.startTime = attempt(function () { return layer.startTime; }, rec, 'startTime');
        rec.stretch = attempt(function () { return layer.stretch; }, rec, 'stretch');
        rec.source = attempt(function () { return layer.source ? layer.source.name : null; }, rec, 'source');
        rec.markers = attempt(function () { return markers(layer.property('ADBE Marker')); }, rec, 'markers') || [];
        if (layer.matchName === 'ADBE Text Layer') rec.text = attempt(function () { return textOf(layer, rec); }, rec, 'text');
        walk(layer, '', rec.props, rec);
        return rec;
    }

    function itemOf(item) {
        var rec = { id: item.id, name: item.name, type: item.typeName, solidColor: null, sourcePath: null, size: null };
        rec.solidColor = attempt(function () { return item.mainSource && item.mainSource.color ? plain(item.mainSource.color) : null; }, rec, 'solidColor');
        rec.sourcePath = attempt(function () { return item.file ? item.file.fsName : null; }, rec, 'sourcePath');
        rec.size = attempt(function () { return item instanceof FolderItem ? null : [item.width, item.height]; }, rec, 'size');
        return rec;
    }

    function resolve(layer, path) {
        var parts = path.split('/'), p = layer, i;
        for (i = 0; i < parts.length && p; i++)
            p = parts[i].charAt(0) === '#' ? p.property(parseInt(parts[i].substring(1), 10)) : p.property(parts[i]);
        return p;
    }

    // ---- open ----
    var result = { host: TRIAL.host, version: app.version, losses: [], items: [], comps: [], samples: [] };
    var report, i, j, k, n, item, comp, layer, opened, comps = {};
    function restoreDialogs() { if (typeof app.endSuppressDialogs === 'function') app.endSuppressDialogs(false); }
    if (TRIAL.host === 'effectcraft') {
        report = app.run('file.importAep', { path: TRIAL.input, allowLosses: true });
        if (report && report.report && report.report.losses)
            for (i = 0; i < report.report.losses.length; i++) {
                // A loss of another shape (another build) is still listed, so the comparison sees it.
                if (!report.report.losses[i] || !(report.report.losses[i].details instanceof Array)) {
                    result.losses.push('a loss with no details: ' + json(report.report.losses[i]));
                    continue;
                }
                for (j = 0; j < report.report.losses[i].details.length; j++) {
                    k = report.report.losses[i].details[j];
                    result.losses.push(typeof k === 'string' ? k : 'a loss detail of another shape: ' + json(k));
                }
            }
    } else {
        // A modal dialog would stop an unattended run, and a failed open would leave another project to walk.
        if (typeof app.beginSuppressDialogs === 'function') app.beginSuppressDialogs();
        try { opened = app.open(new File(TRIAL.input)); } finally { restoreDialogs(); }
        if (!opened) throw new Error('the project did not open: ' + TRIAL.input);
    }

    // ---- walk ----
    // A layer that throws is recorded on its composition and the walk goes on; an item's own reads (id, name, type)
    // and a composition's (name, size) are not guarded: without them nothing can be addressed.
    for (i = 1; i <= app.project.numItems; i++) {
        item = app.project.item(i);
        result.items.push(itemOf(item));
        if (!(item instanceof CompItem)) continue;
        comp = { name: item.name, width: item.width, height: item.height, markers: [], layers: [] };
        comp.markers = attempt(function () { return markers(item.markerProperty); }, comp, 'markers') || [];
        n = attempt(function () { return item.numLayers; }, comp, 'numLayers') || 0;
        for (j = 1; j <= n; j++) {
            layer = attempt(function () { return layerOf(item.layer(j)); }, comp, 'layer ' + j);
            if (layer) comp.layers.push(layer);
        }
        result.comps.push(comp);
        comps[item.name] = item;
    }

    // ---- samples ----
    for (k = 0; k < TRIAL.samples.length; k++) {
        (function (s) {
            var rec = { comp: s.comp, layer: s.layer, path: s.path, time: s.time, mode: s.mode, value: null };
            rec.value = attempt(function () {
                var p = resolve(comps[s.comp].layer(s.layer), s.path);
                return plain(p.valueAtTime(s.time, s.mode === 'pre'));
            }, rec, 'value');
            result.samples.push(rec);
        })(TRIAL.samples[k]);
    }

    var text = json(result);
    if (TRIAL.output) {
        var f = new File(TRIAL.output);
        f.encoding = 'UTF-8';
        if (!f.open('w') || !f.write(text) || !f.close())
            throw new Error('could not write ' + TRIAL.output + ': ' + f.error);
    } else {
        writeLn('TRIALDUMP ' + text);
    }
})();
