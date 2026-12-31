/*
 * Egypt.Player TV — subtitles: reading the bytes of a subtitle file (UTF-8, UTF-16 or Arabic Windows-1256)
 * and turning SRT / WebVTT / ASS / SSA / SAMI (.smi) / MicroDVD (.sub) into timed cues.
 * Plain ES5 so it runs on every Samsung TV since 2017. No DOM use: also loaded by the tests.
 */
(function (root) {
  'use strict';

  // Windows-1256 (Arabic) bytes 0x80..0xFF, for TVs whose browser has no TextDecoder for it
  var CP1256 = '\u20ac\u067e\u201a\u0192\u201e\u2026\u2020\u2021\u02c6\u2030\u0679\u2039\u0152\u0686\u0698\u0688\u06af\u2018\u2019\u201c\u201d\u2022\u2013\u2014\u06a9\u2122\u0691\u203a\u0153\u200c\u200d\u06ba\u00a0\u060c\u00a2\u00a3\u00a4\u00a5\u00a6\u00a7\u00a8\u00a9\u06be\u00ab\u00ac\u00ad\u00ae\u00af\u00b0\u00b1\u00b2\u00b3\u00b4\u00b5\u00b6\u00b7\u00b8\u00b9\u061b\u00bb\u00bc\u00bd\u00be\u061f\u06c1\u0621\u0622\u0623\u0624\u0625\u0626\u0627\u0628\u0629\u062a\u062b\u062c\u062d\u062e\u062f\u0630\u0631\u0632\u0633\u0634\u0635\u0636\u00d7\u0637\u0638\u0639\u063a\u0640\u0641\u0642\u0643\u00e0\u0644\u00e2\u0645\u0646\u0647\u0648\u00e7\u00e8\u00e9\u00ea\u00eb\u0649\u064a\u00ee\u00ef\u064b\u064c\u064d\u064e\u00f4\u064f\u0650\u00f7\u0651\u00f9\u0652\u00fb\u00fc\u200e\u200f\u06d2';

  function toBytes(data) {
    if (!data) return new Uint8Array(0);
    if (data instanceof Uint8Array) return data;
    if (typeof ArrayBuffer !== 'undefined' && data instanceof ArrayBuffer) return new Uint8Array(data);
    if (typeof data === 'string') {
      var s = new Uint8Array(data.length);
      for (var i = 0; i < data.length; i++) s[i] = data.charCodeAt(i) & 0xFF;
      return s;
    }
    var a = new Uint8Array(data.length);   // plain array of numbers (Tizen FileStream.readBytes)
    for (var j = 0; j < data.length; j++) a[j] = data[j] & 0xFF;
    return a;
  }

  /** Strict UTF-8 decoder: returns null if the bytes are not valid UTF-8. */
  function utf8(b, start) {
    var out = [], i = start || 0, n = b.length, c, c2, c3, c4, cp;
    while (i < n) {
      c = b[i++];
      if (c < 0x80) { out.push(c); continue; }
      if (c >= 0xC2 && c <= 0xDF) {
        if (i >= n) return null;
        c2 = b[i++]; if ((c2 & 0xC0) !== 0x80) return null;
        out.push(((c & 0x1F) << 6) | (c2 & 0x3F));
      } else if (c >= 0xE0 && c <= 0xEF) {
        if (i + 1 >= n) return null;
        c2 = b[i++]; c3 = b[i++];
        if ((c2 & 0xC0) !== 0x80 || (c3 & 0xC0) !== 0x80) return null;
        cp = ((c & 0x0F) << 12) | ((c2 & 0x3F) << 6) | (c3 & 0x3F);
        if (cp < 0x800 || (cp >= 0xD800 && cp <= 0xDFFF)) return null;
        out.push(cp);
      } else if (c >= 0xF0 && c <= 0xF4) {
        if (i + 2 >= n) return null;
        c2 = b[i++]; c3 = b[i++]; c4 = b[i++];
        if ((c2 & 0xC0) !== 0x80 || (c3 & 0xC0) !== 0x80 || (c4 & 0xC0) !== 0x80) return null;
        cp = ((c & 0x07) << 18) | ((c2 & 0x3F) << 12) | ((c3 & 0x3F) << 6) | (c4 & 0x3F);
        if (cp < 0x10000 || cp > 0x10FFFF) return null;
        cp -= 0x10000;
        out.push(0xD800 + (cp >> 10), 0xDC00 + (cp & 0x3FF));
      } else {
        return null;
      }
    }
    return codes(out);
  }

  function codes(arr) {
    var s = '', CH = 8192;
    for (var i = 0; i < arr.length; i += CH) s += String.fromCharCode.apply(null, arr.slice(i, i + CH));
    return s;
  }

  function utf16(b, le, start) {
    var out = [];
    for (var i = start; i + 1 < b.length; i += 2) out.push(le ? (b[i] | (b[i + 1] << 8)) : ((b[i] << 8) | b[i + 1]));
    return codes(out);
  }

  function cp1256(b) {
    var out = [];
    for (var i = 0; i < b.length; i++) out.push(b[i] < 0x80 ? b[i] : CP1256.charCodeAt(b[i] - 0x80));
    return codes(out);
  }

  /** Bytes of a subtitle file → text. Arabic files are usually UTF-8 or Windows-1256. */
  function decode(data) {
    var b = toBytes(data);
    if (b.length >= 3 && b[0] === 0xEF && b[1] === 0xBB && b[2] === 0xBF) return utf8(b, 3) || cp1256(b.subarray(3));
    if (b.length >= 2 && b[0] === 0xFF && b[1] === 0xFE) return utf16(b, true, 2);
    if (b.length >= 2 && b[0] === 0xFE && b[1] === 0xFF) return utf16(b, false, 2);
    // UTF-16 without BOM: lots of zero bytes
    var zeros = 0, sample = Math.min(b.length, 400);
    for (var i = 0; i < sample; i++) if (b[i] === 0) zeros++;
    if (sample > 10 && zeros > sample / 4) return utf16(b, b[1] === 0, 0);
    var u = utf8(b, 0);
    if (u !== null) return u;
    if (typeof TextDecoder !== 'undefined') {
      try { return new TextDecoder('windows-1256').decode(b); } catch (e) { /* fall through */ }
    }
    return cp1256(b);
  }

  // ------------------------------------------------------------------ parsing

  function clean(t) {
    return t
      .replace(/\{\\[^}]*\}/g, '')            // ASS override tags {\an8}
      .replace(/<br\s*\/?>/gi, '\n')
      .replace(/<[^>]+>/g, '')                  // <i>, <b>, <font ...>
      .replace(/&nbsp;/gi, ' ').replace(/&amp;/gi, '&').replace(/&lt;/gi, '<').replace(/&gt;/gi, '>').replace(/&quot;/gi, '"')
      .replace(/[ \t]+\n/g, '\n').replace(/\n[ \t]+/g, '\n')
      .replace(/\n{2,}/g, '\n')
      .replace(/^\s+|\s+$/g, '');
  }

  // 00:01:02,345  /  01:02.345  /  0:01:02.34 (ASS)
  function ts(str) {
    var m = /(?:(\d+):)?(\d{1,2}):(\d{1,2})(?:[.,:](\d{1,3}))?/.exec(str);
    if (!m) return -1;
    var frac = m[4] ? parseInt((m[4] + '00').substring(0, 3), 10) : 0;
    return ((parseInt(m[1] || '0', 10) * 60 + parseInt(m[2], 10)) * 60 + parseInt(m[3], 10)) * 1000 + frac;
  }

  function parseSrtLike(text) {
    var cues = [], lines = text.split('\n'), i = 0, n = lines.length;
    var arrow = /^\s*((?:\d+:)?\d{1,2}:\d{1,2}(?:[.,]\d{1,3})?)\s*-->\s*((?:\d+:)?\d{1,2}:\d{1,2}(?:[.,]\d{1,3})?)/;
    while (i < n) {
      var m = arrow.exec(lines[i]);
      if (!m) { i++; continue; }
      var s = ts(m[1]), e = ts(m[2]), body = [];
      i++;
      while (i < n && lines[i].replace(/\s+/g, '') !== '' && !arrow.exec(lines[i])) {
        body.push(lines[i]);
        i++;
      }
      // a lone number before the next arrow line is the next cue's index, not text
      if (body.length > 1 && /^\d+$/.test(body[body.length - 1]) && i < n && arrow.exec(lines[i])) body.pop();
      var t = clean(body.join('\n'));
      if (t && e > s) cues.push({ s: s, e: e, t: t });
    }
    return cues;
  }

  function parseAss(text) {
    var cues = [], lines = text.split('\n'), fmt = null, inEvents = false;
    for (var i = 0; i < lines.length; i++) {
      var line = lines[i].replace(/^\s+/, '');
      if (/^\[events\]/i.test(line)) { inEvents = true; continue; }
      if (/^\[/.test(line)) { inEvents = false; continue; }
      if (!inEvents) continue;
      if (/^format\s*:/i.test(line)) {
        fmt = line.replace(/^format\s*:/i, '').split(',');
        for (var f = 0; f < fmt.length; f++) fmt[f] = fmt[f].replace(/\s+/g, '').toLowerCase();
        continue;
      }
      if (!/^dialogue\s*:/i.test(line)) continue;
      var cols = fmt || ['layer', 'start', 'end', 'style', 'name', 'marginl', 'marginr', 'marginv', 'effect', 'text'];
      var rest = line.replace(/^dialogue\s*:/i, ''), parts = [];
      for (var c = 0; c < cols.length - 1; c++) {
        var k = rest.indexOf(',');
        if (k < 0) break;
        parts.push(rest.substring(0, k));
        rest = rest.substring(k + 1);
      }
      parts.push(rest);
      var si = cols.indexOf('start'), ei = cols.indexOf('end'), ti = cols.indexOf('text');
      if (si < 0 || ei < 0 || ti < 0 || parts.length <= ti) continue;
      var t = parts[ti].replace(/\\[Nn]/g, '\n').replace(/\\h/g, ' ');
      t = clean(t);
      var s = ts(parts[si]), e = ts(parts[ei]);
      if (t && e > s) cues.push({ s: s, e: e, t: t });
    }
    return cues;
  }

  function parseSami(text) {
    var cues = [], re = /<sync[^>]*start\s*=\s*["']?(\d+)[^>]*>/gi, m, marks = [];
    while ((m = re.exec(text))) marks.push({ at: parseInt(m[1], 10), from: re.lastIndex, tag: m.index });
    for (var i = 0; i < marks.length; i++) {
      var end = i + 1 < marks.length ? marks[i + 1].tag : text.length;
      var chunk = text.substring(marks[i].from, end);
      // several languages in one file: keep the first <p class=...>
      var p = /<p[^>]*>([\s\S]*?)(?=<p[^>]*>|$)/i.exec(chunk);
      var t = clean((p ? p[1] : chunk).replace(/\r?\n/g, ' '));
      var e = i + 1 < marks.length ? marks[i + 1].at : marks[i].at + 4000;
      if (t && e > marks[i].at) cues.push({ s: marks[i].at, e: e, t: t });
    }
    return cues;
  }

  function parseMicroDvd(text, fps) {
    var cues = [], lines = text.split('\n'), re = /^\{(\d+)\}\{(\d*)\}(.*)$/;
    fps = fps || 23.976;
    for (var i = 0; i < lines.length; i++) {
      var m = re.exec(lines[i].replace(/^\s+|\s+$/g, ''));
      if (!m) continue;
      var a = parseInt(m[1], 10), b = m[2] ? parseInt(m[2], 10) : a + Math.round(fps * 3);
      if (a === 1 && b === 1) { var f = parseFloat(m[3]); if (f > 10 && f < 100) fps = f; continue; }   // {1}{1}25.000 = frame rate
      var t = clean(m[3].replace(/\|/g, '\n').replace(/\{[^}]*\}/g, ''));
      if (t) cues.push({ s: Math.round(a * 1000 / fps), e: Math.round(b * 1000 / fps), t: t });
    }
    return cues;
  }

  /** Text of a subtitle file → [{s: startMs, e: endMs, t: text}] sorted by start. */
  function parse(text, name) {
    if (!text) return [];
    text = String(text).replace(/\r\n?/g, '\n').replace(/^\ufeff/, '');
    var ext = (name || '').toLowerCase().replace(/^.*\./, '');
    var cues;
    if (ext === 'ass' || ext === 'ssa' || /^\s*\[script info\]/i.test(text)) cues = parseAss(text);
    else if (ext === 'smi' || ext === 'sami' || /<sami/i.test(text)) cues = parseSami(text);
    else if (/^\s*\{\d+\}\{\d*\}/m.test(text) && !/-->/.test(text)) cues = parseMicroDvd(text);
    else cues = parseSrtLike(text);             // .srt, .vtt, .txt with SRT inside
    cues.sort(function (a, b) { return a.s - b.s || a.e - b.e; });
    return cues;
  }

  /** Text to show at time t (ms): all cues that cover t, joined (handles overlapping lines). */
  function textAt(cues, t) {
    if (!cues || !cues.length) return '';
    var lo = 0, hi = cues.length - 1, pos = -1;
    while (lo <= hi) {                                // last cue that starts at or before t
      var mid = (lo + hi) >> 1;
      if (cues[mid].s <= t) { pos = mid; lo = mid + 1; } else hi = mid - 1;
    }
    var out = [];
    for (var i = pos; i >= 0 && i > pos - 8; i--) {
      if (cues[i].s <= t && t < cues[i].e) out.unshift(cues[i].t);
    }
    return out.join('\n');
  }

  var api = { decode: decode, parse: parse, textAt: textAt, ts: ts };
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
  root.EPSubs = api;
})(typeof window !== 'undefined' ? window : this);
