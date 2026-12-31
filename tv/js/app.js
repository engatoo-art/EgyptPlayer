/*
 * Egypt.Player TV — video player for Samsung TVs (Tizen).
 * Plays videos and music from USB drives and from a PC running Egypt.Player ("Share with TV").
 * Plain ES5 (no arrow functions / let / classes) so it runs on every Samsung TV since 2017.
 */
(function () {
  'use strict';

  var VERSION = '1.0.0';
  var PORT = 52790;
  var Subs = window.EPSubs;

  // ================================================================== helpers

  function $(id) { return document.getElementById(id); }
  function h(tag, cls, text) {
    var e = document.createElement(tag);
    if (cls) e.className = cls;
    if (text !== undefined && text !== null) e.textContent = text;
    return e;
  }
  function clamp(v, a, b) { return v < a ? a : v > b ? b : v; }
  function pad2(n) { return (n < 10 ? '0' : '') + n; }
  function fmtTime(ms) {
    if (!(ms > 0)) ms = 0;
    var s = Math.floor(ms / 1000), hh = Math.floor(s / 3600), mm = Math.floor((s % 3600) / 60), ss = s % 60;
    return (hh > 0 ? hh + ':' + pad2(mm) : mm) + ':' + pad2(ss);
  }
  function fmtSize(b) {
    if (!(b > 0)) return '';
    var u = ['B', 'KB', 'MB', 'GB', 'TB'], i = 0;
    while (b >= 1024 && i < u.length - 1) { b /= 1024; i++; }
    // left-to-right marks keep "700 MB" in the right order inside Arabic text
    return '\u200E' + (i >= 2 ? b.toFixed(1) : Math.round(b)) + ' ' + u[i] + '\u200E';
  }
  function extOf(n) { var i = n.lastIndexOf('.'); return i < 0 ? '' : n.substring(i + 1).toLowerCase(); }
  function baseOf(n) { var i = n.lastIndexOf('.'); return i < 0 ? n : n.substring(0, i); }
  function now() { return new Date().getTime(); }
  function setOf(a) { var o = {}; for (var i = 0; i < a.length; i++) o[a[i]] = true; return o; }
  function joinPath(a, b) { return a ? a + '/' + b : b; }
  function enc(s) { return encodeURIComponent(s); }
  function encPath(p) {
    var parts = p.split('/'), out = [];
    for (var i = 0; i < parts.length; i++) out.push(encodeURIComponent(parts[i]));
    return out.join('/');
  }
  function load(key, def) {
    try { var v = window.localStorage.getItem(key); return v ? JSON.parse(v) : def; } catch (e) { return def; }
  }
  function save(key, val) {
    try { window.localStorage.setItem(key, JSON.stringify(val)); } catch (e) { /* storage full */ }
  }
  function each(obj, fn) { for (var k in obj) if (Object.prototype.hasOwnProperty.call(obj, k)) fn(k, obj[k]); }

  var VIDEO = setOf(['3g2', '3gp', '3gpp', 'asf', 'avi', 'divx', 'f4v', 'flv', 'h264', 'h265', 'hevc', 'm2t', 'm2ts', 'm2v', 'm4v',
    'mkv', 'mk3d', 'mov', 'mp4', 'mp4v', 'mpe', 'mpeg', 'mpg', 'mts', 'ogm', 'ogv', 'qt', 'rm', 'rmvb', 'tod', 'trp', 'ts', 'tts',
    'vob', 'vro', 'webm', 'wmv', 'wtv', 'xvid']);
  var AUDIO = setOf(['aac', 'ac3', 'adts', 'aif', 'aiff', 'alac', 'amr', 'ape', 'dts', 'eac3', 'flac', 'm4a', 'm4b', 'mka', 'mp2',
    'mp3', 'mpa', 'oga', 'ogg', 'opus', 'wav', 'wma', 'wv']);
  var SUBS = setOf(['srt', 'vtt', 'ass', 'ssa', 'smi', 'sami', 'sub', 'txt']);
  function kindOf(name) { var e = extOf(name); return VIDEO[e] ? 'v' : AUDIO[e] ? 'a' : SUBS[e] ? 's' : null; }

  /** "Episode 2" before "Episode 10". */
  function naturalCompare(a, b) {
    var ax = String(a).toLowerCase().match(/(\d+|\D+)/g) || [], bx = String(b).toLowerCase().match(/(\d+|\D+)/g) || [];
    for (var i = 0; i < ax.length && i < bx.length; i++) {
      var x = ax[i], y = bx[i];
      if (x === y) continue;
      var nx = /^\d/.test(x), ny = /^\d/.test(y);
      if (nx && ny) { var d = parseInt(x, 10) - parseInt(y, 10); if (d) return d; return x.length - y.length; }
      return x < y ? -1 : 1;
    }
    return ax.length - bx.length;
  }

  var LANGS = { ara: 'عربي', ar: 'عربي', eng: 'إنجليزي', en: 'إنجليزي', fre: 'فرنساوي', fra: 'فرنساوي', fr: 'فرنساوي',
    ger: 'ألماني', deu: 'ألماني', de: 'ألماني', spa: 'إسباني', es: 'إسباني', tur: 'تركي', tr: 'تركي', hin: 'هندي', hi: 'هندي',
    ita: 'إيطالي', it: 'إيطالي', jpn: 'ياباني', ja: 'ياباني', kor: 'كوري', ko: 'كوري', rus: 'روسي', ru: 'روسي', per: 'فارسي', fas: 'فارسي',
    urd: 'أوردو', und: '' };
  function langName(code) {
    if (!code) return '';
    var c = String(code).toLowerCase();
    return LANGS[c] !== undefined ? LANGS[c] : String(code).toUpperCase();
  }

  // ================================================================== settings & memory

  var S = load('ep.settings', {});
  function def(k, v) { if (S[k] === undefined) S[k] = v; }
  def('skip', 10); def('subSize', 100); def('subPos', 'bottom'); def('subBg', true); def('subBold', true);
  def('resume', true); def('autoNext', true); def('fit', 'letterbox');
  function saveSettings() { save('ep.settings', S); }

  /** Where each file was left (continue watching). key → {t, d, n, at, src, folder} */
  var Resume = {
    all: load('ep.resume', {}),
    get: function (k) { return this.all[k] || null; },
    set: function (k, rec) {
      rec.at = now();
      this.all[k] = rec;
      var keys = [], self = this;
      each(this.all, function (key) { keys.push(key); });
      if (keys.length > 300) {
        keys.sort(function (a, b) { return self.all[a].at - self.all[b].at; });
        for (var i = 0; i < keys.length - 300; i++) delete this.all[keys[i]];
      }
      save('ep.resume', this.all);
    },
    remove: function (k) { if (this.all[k]) { delete this.all[k]; save('ep.resume', this.all); } },
    recent: function (n) {
      var list = [];
      each(this.all, function (k, v) { list.push({ key: k, rec: v }); });
      list.sort(function (a, b) { return b.rec.at - a.rec.at; });
      return list.slice(0, n);
    },
    clear: function () { this.all = {}; save('ep.resume', this.all); }
  };

  /** Subtitle chosen per video: key → {f: fileName | 'off' | 'emb:N', d: delayMs} */
  var SubMem = {
    all: load('ep.subs', {}),
    get: function (k) { return this.all[k] || null; },
    set: function (k, v) {
      this.all[k] = v;
      var keys = [];
      each(this.all, function (key) { keys.push(key); });
      if (keys.length > 1000) delete this.all[keys[0]];
      save('ep.subs', this.all);
    }
  };

  /** PCs we know: [{name, ip, port, pin}] */
  var PCs = {
    list: load('ep.pcs', []),
    save: function () { save('ep.pcs', this.list); },
    byName: function (name) {
      for (var i = 0; i < this.list.length; i++) if (this.list[i].name === name) return this.list[i];
      return null;
    },
    upsert: function (pc) {
      var old = this.byName(pc.name);
      if (old) { old.ip = pc.ip; old.port = pc.port || PORT; if (pc.pin) old.pin = pc.pin; this.save(); return old; }
      var n = { name: pc.name, ip: pc.ip, port: pc.port || PORT, pin: pc.pin || '' };
      this.list.push(n);
      this.save();
      return n;
    },
    clear: function () { this.list = []; this.save(); }
  };

  // ================================================================== platform

  var av = (window.webapis && window.webapis.avplay) ? window.webapis.avplay : null;

  var KEY = {
    LEFT: 37, UP: 38, RIGHT: 39, DOWN: 40, ENTER: 13, BACK: 10009,
    PLAYPAUSE: 10252, PLAY: 415, PAUSE: 19, STOP: 413, FF: 417, RW: 412, CHUP: 427, CHDOWN: 428,
    RED: 403, GREEN: 404, YELLOW: 405, BLUE: 406, PREV: 10232, NEXT: 10233, INFO: 457
  };
  var KEY_NAMES = {
    PLAYPAUSE: 'MediaPlayPause', PLAY: 'MediaPlay', PAUSE: 'MediaPause', STOP: 'MediaStop', FF: 'MediaFastForward',
    RW: 'MediaRewind', CHUP: 'ChannelUp', CHDOWN: 'ChannelDown', RED: 'ColorF0Red', GREEN: 'ColorF1Green',
    YELLOW: 'ColorF2Yellow', BLUE: 'ColorF3Blue', PREV: 'MediaTrackPrevious', NEXT: 'MediaTrackNext', INFO: 'Info'
  };

  function registerKeys() {
    if (!window.tizen || !tizen.tvinputdevice) return;
    var names = [];
    each(KEY_NAMES, function (k, v) { names.push(v); });
    for (var d = 0; d <= 9; d++) names.push(String(d));
    for (var i = 0; i < names.length; i++) {
      try { tizen.tvinputdevice.registerKey(names[i]); } catch (e) { /* key not on this TV */ }
    }
    each(KEY_NAMES, function (k, v) {
      try { var info = tizen.tvinputdevice.getKey(v); if (info && info.code) KEY[k] = info.code; } catch (e) { /* ignore */ }
    });
  }

  function exitApp() {
    try { tizen.application.getCurrentApplication().exit(); } catch (e) { window.close(); }
  }

  function screenSaver(on) {
    try {
      var ac = window.webapis && webapis.appcommon;
      if (ac) ac.setScreenSaver(on ? ac.AppCommonScreenSaverState.SCREEN_SAVER_ON : ac.AppCommonScreenSaverState.SCREEN_SAVER_OFF);
    } catch (e) { /* not available */ }
  }

  // ================================================================== network

  function xhr(url, opts, cb) {
    var x = new XMLHttpRequest(), done = false;
    function finish(err, data, status) { if (done) return; done = true; cb(err, data, status); }
    try {
      x.open('GET', url, true);
      if (opts.binary) x.responseType = 'arraybuffer';
      x.timeout = opts.timeout || 10000;
    } catch (e) { finish('net', null, 0); return x; }
    x.onload = function () {
      if (x.status >= 200 && x.status < 300) {
        if (opts.binary) return finish(null, x.response, x.status);
        var d = x.responseText;
        if (opts.json) { try { d = JSON.parse(d); } catch (e) { return finish('bad', null, x.status); } }
        finish(null, d, x.status);
      } else {
        finish('http', null, x.status);
      }
    };
    x.onerror = function () { finish('net', null, 0); };
    x.ontimeout = function () { finish('timeout', null, 0); };
    x.onabort = function () { finish('abort', null, 0); };
    try { x.send(); } catch (e) { finish('net', null, 0); }
    return x;
  }

  function pcBase(pc) { return 'http://' + pc.ip + ':' + (pc.port || PORT); }

  function getTvIp(cb) {
    try {
      if (window.webapis && webapis.network && webapis.network.getIp) {
        var ip = webapis.network.getIp();
        if (ip && /^\d+\.\d+\.\d+\.\d+$/.test(ip) && ip !== '0.0.0.0') return cb(ip);
      }
    } catch (e) { /* no permission */ }
    if (window.tizen && tizen.systeminfo) {
      var tryProp = function (name, next) {
        try {
          tizen.systeminfo.getPropertyValue(name, function (p) {
            if (p && p.ipAddress && p.ipAddress !== '0.0.0.0') cb(p.ipAddress); else next();
          }, next);
        } catch (e) { next(); }
      };
      tryProp('WIFI_NETWORK', function () { tryProp('ETHERNET_NETWORK', function () { cb(null); }); });
      return;
    }
    cb(null);
  }

  /** Looks for PCs running Egypt.Player on the home network (every address of the TV's subnet). */
  var Scanner = {
    running: false,
    run: function (onFound, onProgress, onDone) {
      if (this.running) return;
      var self = this;
      self.running = true;
      getTvIp(function (ip) {
        if (!ip) { self.running = false; onDone(false); return; }
        var prefix = ip.substring(0, ip.lastIndexOf('.') + 1), queue = [], total, doneCount = 0, active = 0, finished = false;
        // known PCs first, then the whole subnet
        for (var k = 0; k < PCs.list.length; k++) queue.push(PCs.list[k].ip);
        for (var i = 1; i <= 254; i++) if (prefix + i !== ip && queue.indexOf(prefix + i) < 0) queue.push(prefix + i);
        total = queue.length;
        function next() {
          while (active < 24 && queue.length) {
            (function (addr) {
              active++;
              xhr('http://' + addr + ':' + PORT + '/ep/hello', { json: true, timeout: 1500 }, function (err, d) {
                active--; doneCount++;
                if (!err && d && d.app === 'EgyptPlayer') onFound({ ip: addr, name: String(d.name || addr), port: d.port || PORT });
                if (onProgress) onProgress(doneCount, total);
                next();
              });
            })(queue.shift());
          }
          if (!active && !queue.length && !finished) { finished = true; self.running = false; onDone(true); }
        }
        next();
      });
    }
  };

  // ================================================================== sources (USB / PC)

  function srcKey(src) { return src.type === 'usb' ? 'usb:' + src.label : 'pc:' + src.name; }
  function srcRef(src) { return src.type === 'usb' ? { type: 'usb', label: src.label } : { type: 'pc', name: src.name }; }
  function srcTitle(src) { return src.type === 'usb' ? src.title : src.name; }

  var Usb = {
    list: function (cb) {
      if (!window.tizen || !tizen.filesystem || !tizen.filesystem.listStorages) { cb([]); return; }
      try {
        tizen.filesystem.listStorages(function (storages) {
          var out = [];
          for (var i = 0; i < storages.length; i++) {
            var st = storages[i];
            if (st.type === 'EXTERNAL' && st.state === 'MOUNTED' && /^removable/i.test(st.label)) out.push(st.label);
          }
          out.sort();
          var res = [];
          for (var j = 0; j < out.length; j++) {
            var part = out[j].replace(/^removable_?/i, '');
            res.push({ type: 'usb', label: out[j], title: 'فلاشة / هارد' + (out.length > 1 ? ' ' + (j + 1) : '') + (part ? '  (' + part + ')' : '') });
          }
          cb(res);
        }, function () { cb([]); });
      } catch (e) { cb([]); }
    },

    resolve: function (path, cb) {
      try {
        tizen.filesystem.resolve(path, function (f) { cb(null, f); }, function (e) { cb(e || 'err'); }, 'r');
      } catch (e) { cb(e); }
    },

    listDir: function (src, rel, cb) {
      var path = rel ? src.label + '/' + rel : src.label;
      Usb.resolve(path, function (err, dir) {
        if (err) { cb(err); return; }
        try {
          dir.listFiles(function (files) {
            var folders = [], items = [];
            for (var i = 0; i < files.length; i++) {
              var f = files[i], n = f.name;
              if (!n || n.charAt(0) === '.' || n.charAt(0) === '$' || /^(System Volume Information|LOST\.DIR|RECYCLER)$/i.test(n)) continue;
              if (f.isDirectory) folders.push({ n: n, seg: n });
              else {
                var k = kindOf(n);
                if (k) items.push({ n: n, s: f.fileSize, t: k, file: f });
              }
            }
            cb(null, { folders: folders, files: items });
          }, function (e) { cb(e || 'err'); });
        } catch (e) { cb(e); }
      });
    },

    mediaUrl: function (item) {
      try { return item.file.toURI(); } catch (e) { return null; }
    },

    readFile: function (item, cb) {
      var f = item.file;
      if (!f) { cb('nofile'); return; }
      if (f.fileSize > 4 * 1024 * 1024) { cb('big'); return; }
      try {
        if (f.openStream) {
          f.openStream('r', function (st) {
            try {
              var bytes = st.readBytes(st.bytesAvailable);
              st.close();
              cb(null, Subs.decode(bytes));
            } catch (e) { Usb.readAsText(f, cb); }
          }, function () { Usb.readAsText(f, cb); });
          return;
        }
      } catch (e) { /* fall through */ }
      Usb.readAsText(f, cb);
    },

    readAsText: function (f, cb) {
      // newer TVs: FileHandle API
      try {
        if (tizen.filesystem.openFile) {
          var fh = tizen.filesystem.openFile(f.toURI ? decodeURIComponent(f.toURI().replace(/^file:\/\//, '')) : f.fullPath, 'r');
          var data = fh.readData();
          fh.close();
          cb(null, Subs.decode(data));
          return;
        }
      } catch (e) { /* fall through */ }
      try {
        // Latin-1 keeps every byte as one character, so the real encoding can still be found
        f.readAsText(function (str) { cb(null, Subs.decode(str)); }, function (e) { cb(e || 'err'); }, 'ISO-8859-1');
      } catch (e) { cb(e); }
    }
  };

  var Pc = {
    listDir: function (pc, rel, cb) {
      if (!rel) {
        xhr(pcBase(pc) + '/ep/roots?k=' + enc(pc.pin || ''), { json: true }, function (err, d, status) {
          if (err) { cb(err, null, status); return; }
          var folders = [];
          for (var i = 0; i < d.roots.length; i++) folders.push({ n: d.roots[i].n, seg: String(d.roots[i].i) });
          cb(null, { folders: folders, files: [] });
        });
        return;
      }
      var k = rel.indexOf('/'), r = k < 0 ? rel : rel.substring(0, k), p = k < 0 ? '' : rel.substring(k + 1);
      xhr(pcBase(pc) + '/ep/list?k=' + enc(pc.pin || '') + '&r=' + enc(r) + '&p=' + enc(p), { json: true }, function (err, d, status) {
        if (err) { cb(err, null, status); return; }
        var folders = [], files = [];
        for (var i = 0; i < d.folders.length; i++) folders.push({ n: d.folders[i].n, seg: d.folders[i].n });
        for (var j = 0; j < d.files.length; j++) files.push({ n: d.files[j].n, s: d.files[j].s, t: d.files[j].t });
        cb(null, { folders: folders, files: files });
      });
    },

    fileUrl: function (pc, folder, name) {
      // folder = "0/Movies/Action" (first part = shared folder number)
      return pcBase(pc) + '/ep/f/' + enc(pc.pin || '') + '/' + encPath(joinPath(folder, name));
    },

    readFile: function (pc, folder, item, cb) {
      xhr(Pc.fileUrl(pc, folder, item.n), { binary: true, timeout: 15000 }, function (err, buf) {
        if (err) { cb(err); return; }
        cb(null, Subs.decode(buf));
      });
    }
  };

  var Source = {
    listDir: function (src, rel, cb) {
      var done = function (err, data, status) {
        if (data) {
          data.folders.sort(function (a, b) { return naturalCompare(a.n, b.n); });
          data.files.sort(function (a, b) { return naturalCompare(a.n, b.n); });
        }
        cb(err, data, status);
      };
      if (src.type === 'usb') Usb.listDir(src, rel, done); else Pc.listDir(src, rel, done);
    },
    mediaUrl: function (src, folder, item) {
      return src.type === 'usb' ? Usb.mediaUrl(item) : Pc.fileUrl(src, folder, item.n);
    },
    readFile: function (src, folder, item, cb) {
      if (src.type === 'usb') Usb.readFile(item, cb); else Pc.readFile(src, folder, item, cb);
    }
  };

  // ================================================================== small UI parts

  var toastTimer = null;
  function toast(msg, ms) {
    var t = $('toast');
    t.textContent = msg;
    t.className = 'toast show';
    clearTimeout(toastTimer);
    toastTimer = setTimeout(function () { t.className = 'toast'; }, ms || 2200);
  }

  function updateClock() {
    var d = new Date(), txt = pad2(d.getHours()) + ':' + pad2(d.getMinutes());
    var c = document.querySelectorAll('.clock');
    for (var i = 0; i < c.length; i++) c[i].textContent = txt;
  }

  /** Vertical list moved with Up/Down. Items: {el, header?: true, ...}. */
  function ListView(box) {
    this.box = box;
    this.items = [];
    this.index = 0;
  }
  ListView.prototype.set = function (items, keepIndex) {
    this.box.innerHTML = '';
    this.items = items;
    for (var i = 0; i < items.length; i++) this.box.appendChild(items[i].el);
    var idx = keepIndex !== undefined ? keepIndex : 0;
    this.index = -1;
    this.focus(this.firstFrom(clamp(idx, 0, Math.max(0, items.length - 1)), 1));
  };
  ListView.prototype.firstFrom = function (i, dir) {
    var n = this.items.length;
    for (var k = 0; k < n; k++) {
      var j = i + k * dir;
      if (j < 0 || j >= n) break;
      if (!this.items[j].header) return j;
    }
    for (var m = 0; m < n; m++) if (!this.items[m].header) return m;
    return -1;
  };
  ListView.prototype.focus = function (i) {
    if (i < 0 || i >= this.items.length) return;
    if (this.index >= 0 && this.items[this.index]) this.items[this.index].el.classList.remove('focus');
    this.index = i;
    var el = this.items[i].el;
    el.classList.add('focus');
    var top = el.offsetTop, bottom = top + el.offsetHeight, st = this.box.scrollTop, bh = this.box.clientHeight;
    if (top - 40 < st) this.box.scrollTop = Math.max(0, top - 40);
    else if (bottom + 40 > st + bh) this.box.scrollTop = bottom + 40 - bh;
  };
  ListView.prototype.move = function (d) {
    var j = this.index + d, n = this.items.length;
    while (j >= 0 && j < n && this.items[j].header) j += d > 0 ? 1 : -1;
    if (j < 0 || j >= n) {
      // page jump past the end: stop on the last real item
      if (Math.abs(d) > 1) { j = this.firstFrom(d > 0 ? n - 1 : 0, d > 0 ? -1 : 1); } else return;
    }
    this.focus(j);
  };
  ListView.prototype.current = function () { return this.items[this.index] || null; };

  function row(icon, title, sub, extraCls) {
    var r = h('div', 'row' + (extraCls ? ' ' + extraCls : ''));
    r.appendChild(h('div', 'icon', icon));
    var txt = h('div', 'txt');
    txt.appendChild(h('div', 'title', title));
    if (sub) txt.appendChild(h('div', 'sub', sub));
    r.appendChild(txt);
    return r;
  }

  /** Value of a setting row; adjustable ones show ◀ value ▶ (always left-to-right: ◀ less, ▶ more). */
  function valueEl(def) {
    var v = h('div', 'value' + (def.adj ? ' adj' : ''));
    if (def.adj) {
      v.setAttribute('dir', 'ltr');
      v.appendChild(h('span', 'arrow', '◀'));
      var mid = h('span', 'val', def.value);
      mid.setAttribute('dir', 'auto');
      v.appendChild(mid);
      v.appendChild(h('span', 'arrow', '▶'));
    } else {
      v.textContent = def.value;
    }
    return v;
  }

  function progressBar(pct) {
    var b = h('div', 'mini-progress');
    var f = h('div', 'fill');
    f.style.width = clamp(Math.round(pct), 0, 100) + '%';
    b.appendChild(f);
    return b;
  }

  // ================================================================== screens

  var stack = [];
  var dialog = null;

  function topScreen() { return stack[stack.length - 1]; }
  function push(scr) {
    var t = topScreen();
    if (t) t.hide();
    stack.push(scr);
    scr.show(false);
  }
  function pop() {
    var s = stack.pop();
    if (s) { s.hide(); if (s.destroy) s.destroy(); }
    var t = topScreen();
    if (t) t.show(true);
  }
  function showOnly(id) {
    var ids = ['home', 'browser', 'settings', 'player'];
    for (var i = 0; i < ids.length; i++) $(ids[i]).style.display = ids[i] === id ? 'block' : 'none';
    // while a video plays the page is see-through: the TV draws the video behind it
    document.body.className = id === 'player' ? 'playing' : '';
    document.documentElement.className = id === 'player' ? 'playing' : '';
  }

  // ------------------------------------------------------------------ dialogs

  /** Number entry (code / address). Digits from the remote, or Up/Down to change and Left/Right to move. */
  function NumberDialog(opts) {
    this.opts = opts;
    this.len = opts.length;
    this.digits = [];
    for (var i = 0; i < this.len; i++) this.digits.push(opts.value && opts.value.charAt(i) ? opts.value.charAt(i) : '');
    this.pos = 0;
    this.el = $('dialog');
    this.render();
    this.el.style.display = 'block';
  }
  NumberDialog.prototype.render = function () {
    var box = h('div', 'dlg-box');
    box.appendChild(h('div', 'dlg-title', this.opts.title));
    if (this.opts.text) box.appendChild(h('div', 'dlg-text', this.opts.text));
    var line = h('div', 'digits');
    line.setAttribute('dir', 'ltr');
    if (this.opts.prefix) line.appendChild(h('span', 'prefix', this.opts.prefix));
    for (var i = 0; i < this.len; i++) {
      var d = h('span', 'digit' + (i === this.pos ? ' cur' : ''), this.digits[i] || '');
      line.appendChild(d);
    }
    box.appendChild(line);
    if (this.opts.error) box.appendChild(h('div', 'dlg-error', this.opts.error));
    box.appendChild(h('div', 'dlg-hint', 'اكتب بأزرار الأرقام في الريموت (أو ▲▼ لتغيير الرقم و◀▶ للتنقل) — OK للتأكيد، رجوع للإلغاء'));
    this.el.innerHTML = '';
    this.el.appendChild(box);
  };
  NumberDialog.prototype.value = function () { return this.digits.join(''); };
  NumberDialog.prototype.close = function () { this.el.style.display = 'none'; this.el.innerHTML = ''; dialog = null; };
  NumberDialog.prototype.onKey = function (k) {
    if (k >= 48 && k <= 57) {
      this.digits[this.pos] = String(k - 48);
      if (this.pos < this.len - 1) this.pos++;
      this.opts.error = '';
      this.render();
      return true;
    }
    if (k === KEY.UP || k === KEY.DOWN) {
      var cur = this.digits[this.pos] === '' ? (k === KEY.UP ? -1 : 10) : parseInt(this.digits[this.pos], 10);
      cur = (cur + (k === KEY.UP ? 1 : -1) + 10) % 10;
      this.digits[this.pos] = String(cur);
      this.render();
      return true;
    }
    // digits are shown left-to-right, so Left/Right move the cursor as they look
    if (k === KEY.LEFT) { if (this.pos > 0) this.pos--; this.render(); return true; }
    if (k === KEY.RIGHT) { if (this.pos < this.len - 1) this.pos++; this.render(); return true; }
    if (k === 8) { this.digits[this.pos] = ''; if (this.pos > 0) this.pos--; this.render(); return true; }
    if (k === KEY.ENTER) {
      var v = this.value();
      var min = this.opts.minLength || this.len;
      if (v.length < min) { this.opts.error = 'اكتب ' + min + ' أرقام'; this.render(); return true; }
      var cb = this.opts.onOk;
      this.close();
      cb(v);
      return true;
    }
    if (k === KEY.BACK) { this.close(); if (this.opts.onCancel) this.opts.onCancel(); return true; }
    return true;
  };

  function MessageDialog(title, text, onClose) {
    this.el = $('dialog');
    this.onClose = onClose;
    var box = h('div', 'dlg-box');
    box.appendChild(h('div', 'dlg-title', title));
    if (text) box.appendChild(h('div', 'dlg-text', text));
    box.appendChild(h('div', 'dlg-hint', 'OK أو رجوع للقفل'));
    this.el.innerHTML = '';
    this.el.appendChild(box);
    this.el.style.display = 'block';
  }
  MessageDialog.prototype.onKey = function (k) {
    if (k === KEY.ENTER || k === KEY.BACK) {
      this.el.style.display = 'none';
      this.el.innerHTML = '';
      dialog = null;
      if (this.onClose) this.onClose();
    }
    return true;
  };

  function askPin(pc, error, onOk, onCancel) {
    dialog = new NumberDialog({
      title: 'الرمز السري لـ ' + pc.name,
      text: 'على الكمبيوتر: افتح Egypt.Player ← الإعدادات ← الشاشة (التلفزيون)، هتلاقي الرمز (6 أرقام).',
      length: 6, error: error || '', onOk: onOk, onCancel: onCancel
    });
  }

  // ------------------------------------------------------------------ home

  var Home = {
    list: null,
    usbs: [],
    online: {},          // pc name → true when it answered
    scanning: false,
    scanText: '',
    init: function () {
      this.list = new ListView($('home-list'));
    },
    show: function () {
      showOnly('home');
      this.refresh();
    },
    hide: function () { },
    refresh: function (keepFocus) {
      var self = this;
      var keep = keepFocus ? this.list.index : undefined;
      Usb.list(function (usbs) {
        self.usbs = usbs;
        self.render(keep);
      });
    },
    render: function (keep) {
      var items = [], i;

      var recent = Resume.recent(6);
      if (recent.length) {
        items.push({ header: true, el: h('div', 'section', 'كمّل المشاهدة') });
        for (i = 0; i < recent.length; i++) {
          var rec = recent[i].rec, pct = rec.d ? (rec.t / rec.d) * 100 : 0;
          var where = rec.src.type === 'usb' ? 'الفلاشة' : rec.src.name;
          var r = row('▶', rec.n, where + '  ·  ' + fmtTime(rec.t) + (rec.d ? ' من ' + fmtTime(rec.d) : ''));
          r.querySelector('.txt').appendChild(progressBar(pct));
          items.push({ el: r, kind: 'resume', key: recent[i].key, rec: rec });
        }
      }

      items.push({ header: true, el: h('div', 'section', 'افتح من') });
      if (!this.usbs.length) items.push({ el: row('🔌', 'مفيش فلاشة متوصلة', 'وصّل فلاشة أو هارد في الشاشة', 'dim'), kind: 'nousb' });
      for (i = 0; i < this.usbs.length; i++) items.push({ el: row('💾', this.usbs[i].title, 'الملفات اللي على الفلاشة'), kind: 'usb', src: this.usbs[i] });

      for (i = 0; i < PCs.list.length; i++) {
        var pc = PCs.list[i], on = this.online[pc.name];
        items.push({
          el: row('💻', pc.name, (on ? 'متصل' : 'مش ظاهر دلوقتي — اتأكد إن Egypt.Player مفتوح عليه') + '  ·  ' + pc.ip, on ? '' : 'dim'),
          kind: 'pc', pc: pc
        });
      }
      items.push({ el: row('🔍', this.scanning ? 'بيدوّر على الكمبيوتر…' : 'دوّر على الكمبيوتر', this.scanText || 'لازم Egypt.Player يكون مفتوح على الكمبيوتر والمشاركة شغالة'), kind: 'scan' });
      items.push({ el: row('➕', 'إضافة كمبيوتر بالعنوان', 'لو التدوير مالقاهوش: اكتب عنوانه اللي في إعدادات Egypt.Player'), kind: 'addpc' });

      items.push({ header: true, el: h('div', 'section', 'البرنامج') });
      items.push({ el: row('⚙', 'الإعدادات', 'الترجمة، التقديم والترجيع، وحاجات تانية'), kind: 'settings' });

      this.list.set(items, keep);
    },
    onKey: function (k) {
      if (k === KEY.UP) { this.list.move(-1); return true; }
      if (k === KEY.DOWN) { this.list.move(1); return true; }
      if (k === KEY.LEFT) { this.list.move(-5); return true; }
      if (k === KEY.RIGHT) { this.list.move(5); return true; }
      if (k === KEY.BACK) { exitApp(); return true; }
      if (k === KEY.ENTER) { this.activate(this.list.current()); return true; }
      return false;
    },
    activate: function (it) {
      if (!it) return;
      var self = this;
      if (it.kind === 'usb') push(new Browser(it.src, '', []));
      else if (it.kind === 'pc') this.openPc(it.pc);
      else if (it.kind === 'scan') this.scan(true);
      else if (it.kind === 'addpc') this.addPc();
      else if (it.kind === 'settings') push(Settings);
      else if (it.kind === 'resume') this.resume(it);
      else if (it.kind === 'nousb') self.refresh(true);
    },

    scan: function (userAsked) {
      var self = this;
      if (Scanner.running) return;
      self.scanning = true;
      self.scanText = '';
      if (topScreen() === self) self.render(self.list.index);
      var found = 0, seen = {};
      Scanner.run(function (pc) {
        if (!seen[pc.name]) { seen[pc.name] = true; found++; }
        PCs.upsert(pc);
        self.online[pc.name] = true;
      }, function (done, total) {
        self.scanText = 'بيدوّر… ' + Math.round((done / total) * 100) + '%';
        if (topScreen() === self && done % 12 === 0) self.render(self.list.index);
      }, function (ok) {
        self.scanning = false;
        self.scanText = !ok ? 'مش عارف عنوان الشاشة على الشبكة — اتأكد إنها متوصلة بالواي فاي'
          : found ? 'لقيت ' + found + ' كمبيوتر' : 'مالقيتش كمبيوتر — افتح Egypt.Player على الكمبيوتر وشغّل «المشاركة مع الشاشة»';
        if (topScreen() === self) self.render(self.list.index);
        if (userAsked && ok && !found) toast('مالقيتش كمبيوتر على الشبكة', 3000);
      });
    },

    checkKnown: function () {
      var self = this, left = PCs.list.length, missing = 0;
      for (var i = 0; i < PCs.list.length; i++) {
        (function (pc) {
          xhr(pcBase(pc) + '/ep/hello', { json: true, timeout: 2500 }, function (err, d) {
            var on = !err && d && d.app === 'EgyptPlayer' && String(d.name) === pc.name;
            self.online[pc.name] = on;
            if (!on) missing++;
            if (topScreen() === self) self.render(self.list.index);
            // a saved PC didn't answer: it may have a new address now, so look for it
            if (--left === 0 && missing) self.scan(false);
          });
        })(PCs.list[i]);
      }
    },

    openPc: function (pc) {
      var self = this;
      var go = function () {
        Pc.listDir(pc, '', function (err, data, status) {
          if (status === 401) { pc.pin = ''; PCs.save(); askPin(pc, 'الرمز غلط، اكتبه تاني', function (v) { pc.pin = v; PCs.save(); go(); }); return; }
          if (status === 429) { dialog = new MessageDialog('استنى شوية', 'اتكتب رمز غلط كذا مرة. جرّب تاني بعد 10 دقايق.'); return; }
          if (err) {
            // maybe the PC got a new address: look for it again by name
            toast('الكمبيوتر مش بيرد… بدوّر عليه', 3000);
            self.scan(false);
            return;
          }
          self.online[pc.name] = true;
          var b = new Browser(pc, '', []);
          b.preloaded = data;
          push(b);
        });
      };
      pc.type = 'pc';
      if (!pc.pin) askPin(pc, '', function (v) { pc.pin = v; PCs.save(); go(); });
      else go();
    },

    addPc: function () {
      var self = this;
      getTvIp(function (ip) {
        var prefix = ip ? ip.substring(0, ip.lastIndexOf('.') + 1) : '';
        if (prefix) {
          dialog = new NumberDialog({
            title: 'عنوان الكمبيوتر', text: 'اكتب آخر رقم في عنوان الكمبيوتر (موجود في Egypt.Player ← الإعدادات ← الشاشة).',
            prefix: prefix, length: 3, minLength: 1,
            onOk: function (v) { self.tryAddress(prefix + parseInt(v, 10)); }
          });
        } else {
          dialog = new NumberDialog({
            title: 'عنوان الكمبيوتر', text: 'اكتب العنوان كله من غير نقط، كل جزء 3 أرقام (مثلًا 192168001005).',
            length: 12, onOk: function (v) {
              var parts = [parseInt(v.substr(0, 3), 10), parseInt(v.substr(3, 3), 10), parseInt(v.substr(6, 3), 10), parseInt(v.substr(9, 3), 10)];
              self.tryAddress(parts.join('.'));
            }
          });
        }
      });
    },

    tryAddress: function (ip) {
      var self = this;
      toast('بجرّب ' + ip + ' …');
      xhr('http://' + ip + ':' + PORT + '/ep/hello', { json: true, timeout: 4000 }, function (err, d) {
        if (err || !d || d.app !== 'EgyptPlayer') {
          dialog = new MessageDialog('مالقيتش Egypt.Player على ' + ip,
            'اتأكد إن البرنامج مفتوح على الكمبيوتر، وإن «المشاركة مع الشاشة» شغالة، وإن الكمبيوتر والشاشة على نفس الواي فاي. لو لسه، دوس في البرنامج على «اسمح لها في جدار حماية ويندوز».');
          return;
        }
        var pc = PCs.upsert({ name: String(d.name || ip), ip: ip, port: d.port || PORT });
        self.online[pc.name] = true;
        self.render();
        self.openPc(pc);
      });
    },

    resume: function (it) {
      var rec = it.rec, src = null, i;
      if (rec.src.type === 'usb') {
        for (i = 0; i < this.usbs.length; i++) if (this.usbs[i].label === rec.src.label) src = this.usbs[i];
        if (!src) { toast('وصّل نفس الفلاشة الأول', 3000); return; }
        Player.openFile(src, rec.folder, rec.file, null);
      } else {
        var pc = PCs.byName(rec.src.name);
        if (!pc) { toast('الكمبيوتر ده مش محفوظ', 3000); return; }
        pc.type = 'pc';
        Player.openFile(pc, rec.folder, rec.file, null);
      }
    }
  };

  // ------------------------------------------------------------------ browser

  function Browser(src, path, names) {
    this.src = src;
    this.path = path;
    this.names = names;
    this.data = null;
    this.list = new ListView($('browser-list'));
    this.lastIndex = 0;
    this.loadingToken = 0;
  }
  Browser.prototype.show = function (back) {
    showOnly('browser');
    var crumbs = [srcTitle(this.src)].concat(this.names);
    $('browser-path').textContent = crumbs.join('  ›  ');
    if (back && this.data) { this.render(this.lastIndex); return; }
    if (this.preloaded) { this.data = this.preloaded; this.preloaded = null; this.render(0); return; }
    this.load();
  };
  Browser.prototype.hide = function () { this.lastIndex = this.list.index; };
  Browser.prototype.load = function () {
    var self = this, token = ++this.loadingToken;
    $('browser-list').innerHTML = '';
    $('browser-list').appendChild(h('div', 'loading', 'جاري التحميل…'));
    Source.listDir(this.src, this.path, function (err, data, status) {
      if (token !== self.loadingToken) return;
      if (err) {
        $('browser-list').innerHTML = '';
        var msg = status === 401 ? 'الرمز السري اتغيّر — ارجع واكتبه تاني' : self.src.type === 'pc'
          ? 'الكمبيوتر مش بيرد. اتأكد إن Egypt.Player مفتوح عليه.' : 'مش قادر أفتح الفولدر ده.';
        if (status === 401) { self.src.pin = ''; PCs.save(); }
        $('browser-list').appendChild(h('div', 'loading', msg));
        self.data = null;
        return;
      }
      self.data = data;
      self.render(0);
    });
  };
  Browser.prototype.render = function (keep) {
    var items = [], d = this.data, i;
    for (i = 0; i < d.folders.length; i++) items.push({ el: row('📁', d.folders[i].n, ''), folder: d.folders[i] });
    var media = this.media();
    for (i = 0; i < media.length; i++) {
      var f = media[i], key = srcKey(this.src) + '|' + joinPath(this.path, f.n), rec = Resume.get(key);
      var sub = fmtSize(f.s);
      var r = row(f.t === 'v' ? '🎬' : '🎵', f.n, sub);
      if (rec && rec.d) {
        r.querySelector('.sub').textContent = (sub ? sub + '  ·  ' : '') + 'وقفت عند ' + fmtTime(rec.t);
        r.querySelector('.txt').appendChild(progressBar((rec.t / rec.d) * 100));
      }
      items.push({ el: r, file: f, mediaIndex: i });
    }
    if (!items.length) {
      $('browser-list').innerHTML = '';
      $('browser-list').appendChild(h('div', 'loading', this.src.type === 'pc' && !this.path
        ? 'مفيش فولدرات متشاركة — على الكمبيوتر: Egypt.Player ← الإعدادات ← الشاشة ← «إضافة فولدر»'
        : 'مفيش فيديوهات أو أغاني هنا'));
      this.list.items = [];
      return;
    }
    this.list.set(items, keep);
  };
  Browser.prototype.media = function () {
    var out = [], f = this.data ? this.data.files : [];
    for (var i = 0; i < f.length; i++) if (f[i].t === 'v' || f[i].t === 'a') out.push(f[i]);
    return out;
  };
  Browser.prototype.onKey = function (k) {
    if (k === KEY.UP) { this.list.move(-1); return true; }
    if (k === KEY.DOWN) { this.list.move(1); return true; }
    if (k === KEY.LEFT) { this.list.move(-8); return true; }
    if (k === KEY.RIGHT) { this.list.move(8); return true; }
    if (k === KEY.BACK) { pop(); return true; }
    if (k === KEY.ENTER) {
      var it = this.list.current();
      if (!it) { if (!this.data) this.load(); return true; }
      if (it.folder) push(new Browser(this.src, joinPath(this.path, it.folder.seg), this.names.concat([it.folder.n])));
      else if (it.file) Player.open(this.src, this.path, this.data.files, this.media(), it.mediaIndex, null, this);
      return true;
    }
    return false;
  };
  Browser.prototype.selectFile = function (name) {
    for (var i = 0; i < this.list.items.length; i++) {
      var it = this.list.items[i];
      if (it.file && it.file.n === name) { this.lastIndex = i; return; }
    }
  };

  // ------------------------------------------------------------------ settings

  var SKIPS = [5, 10, 15, 20, 30, 60];
  var POS = ['bottom', 'middle', 'top'];
  var POS_NAMES = { bottom: 'تحت', middle: 'في النص', top: 'فوق' };

  var Settings = {
    list: null,
    init: function () { this.list = new ListView($('settings-list')); },
    show: function () { showOnly('settings'); this.render(0); },
    hide: function () { },
    rows: function () {
      var yes = function (v) { return v ? 'أيوه' : 'لا'; };
      return [
        { label: 'التقديم والترجيع بالأسهم', value: S.skip + ' ثانية', adj: function (d) { var i = SKIPS.indexOf(S.skip); S.skip = SKIPS[clamp((i < 0 ? 1 : i) + d, 0, SKIPS.length - 1)]; } },
        { label: 'حجم الترجمة', value: S.subSize + '%', adj: function (d) { S.subSize = clamp(S.subSize + d * 10, 50, 250); } },
        { label: 'مكان الترجمة', value: POS_NAMES[S.subPos], adj: function (d) { S.subPos = POS[(POS.indexOf(S.subPos) + d + 3) % 3]; } },
        { label: 'خلفية سودا ورا الترجمة', value: yes(S.subBg), adj: function () { S.subBg = !S.subBg; } },
        { label: 'خط الترجمة عريض', value: yes(S.subBold), adj: function () { S.subBold = !S.subBold; } },
        { label: 'كمّل من آخر مكان وقفت عنده', value: yes(S.resume), adj: function () { S.resume = !S.resume; } },
        { label: 'شغّل الملف اللي بعده لوحده', value: yes(S.autoNext), adj: function () { S.autoNext = !S.autoNext; } },
        { label: 'شكل الصورة', value: S.fit === 'fill' ? 'ملء الشاشة' : 'الحجم الأصلي (بدون قص)', adj: function () { S.fit = S.fit === 'fill' ? 'letterbox' : 'fill'; } },
        { label: 'امسح سجل «كمّل المشاهدة»', value: '', act: function () { Resume.clear(); toast('اتمسح'); } },
        { label: 'انسَ الكمبيوترات المحفوظة', value: '', act: function () { PCs.clear(); Home.online = {}; toast('اتمسحت'); } },
        { label: 'عن البرنامج', value: 'الإصدار ' + VERSION, act: function () {
          dialog = new MessageDialog('Egypt.Player TV ' + VERSION,
            'مشغّل فيديو وأغاني للفلاشات وللكمبيوتر.\nتم البناء بمساعده م.أسامه الدسوقي المنصوره\nengatoo@gmail.com  ·  01018111057 (واتساب)');
        } }
      ];
    },
    render: function (keep) {
      var rows = this.rows(), items = [];
      for (var i = 0; i < rows.length; i++) {
        var r = h('div', 'row setting');
        r.appendChild(h('div', 'title', rows[i].label));
        r.appendChild(valueEl(rows[i]));
        items.push({ el: r, def: rows[i] });
      }
      this.list.set(items, keep);
    },
    onKey: function (k) {
      var it = this.list.current();
      if (k === KEY.UP) { this.list.move(-1); return true; }
      if (k === KEY.DOWN) { this.list.move(1); return true; }
      if (k === KEY.BACK) { pop(); return true; }
      if (!it) return true;
      if ((k === KEY.LEFT || k === KEY.RIGHT || k === KEY.ENTER) && it.def.adj) {
        it.def.adj(k === KEY.LEFT ? -1 : 1);       // ◀ less  ▶ more
        saveSettings();
        this.render(this.list.index);
        return true;
      }
      if (k === KEY.ENTER && it.def.act) { it.def.act(); this.render(this.list.index); return true; }
      return true;
    }
  };

  // ================================================================== player

  var Player = {
    src: null, folder: '', files: [], list: [], index: 0, item: null, key: '', backTo: null,
    token: 0, duration: 0, lastTime: 0, playing: false, opening: false, triedPath: false, url: '',
    seekTarget: -1, seekTimer: null, seekSum: 0,
    cues: null, subName: '', subDelay: 0, embActive: false, embTimer: null, lastSub: null,
    tracks: { audio: [], text: [] }, curAudio: -1, curText: -1,
    barTimer: null, tick: null, menu: null,

    init: function () {
      if (av) {
        var self = this;
        this.listener = {
          onbufferingstart: function () { self.spinner(true); },
          onbufferingprogress: function (p) { $('spinner-text').textContent = p ? p + '%' : ''; },
          onbufferingcomplete: function () { self.spinner(false); },
          oncurrentplaytime: function (ms) { self.lastTime = ms; },
          onstreamcompleted: function () { self.ended(); },
          onerror: function (e) { self.failed(e); },
          onevent: function () { },
          onsubtitlechange: function (duration, text) { self.embSub(duration, text); },
          ondrmevent: function () { }
        };
      }
    },

    /** From "continue watching": list the folder first (for next file + subtitles), then play. */
    openFile: function (src, folder, name, startMs) {
      var self = this;
      toast('جاري الفتح…');
      Source.listDir(src, folder, function (err, data, status) {
        if (err) {
          if (status === 401) toast('الرمز السري اتغيّر — افتح الكمبيوتر من القائمة واكتبه', 3500);
          else toast(src.type === 'pc' ? 'الكمبيوتر مش بيرد' : 'مش لاقي الفولدر', 3000);
          return;
        }
        var media = [];
        for (var i = 0; i < data.files.length; i++) if (data.files[i].t === 'v' || data.files[i].t === 'a') media.push(data.files[i]);
        var idx = -1;
        for (var j = 0; j < media.length; j++) if (media[j].n === name) idx = j;
        if (idx < 0) { toast('الملف مش موجود تاني', 3000); return; }
        self.open(src, folder, data.files, media, idx, startMs, null);
      });
    },

    open: function (src, folder, files, media, index, startMs, backTo) {
      this.src = src;
      this.folder = folder;
      this.files = files;
      this.list = media;
      this.backTo = backTo;
      if (topScreen() !== this) push(this);
      this.play(index, startMs);
    },

    show: function () {
      showOnly('player');
      var self = this;
      clearInterval(this.tick);
      this.tick = setInterval(function () { self.update(); }, 200);
      this.applySubStyle();
    },
    hide: function () {
      clearInterval(this.tick);
      this.tick = null;
      this.closeMenu();
    },
    destroy: function () {
      this.saveResume();
      this.stopAv();
      screenSaver(true);
      if (this.backTo && this.item) this.backTo.selectFile(this.item.n);
    },

    // ---------------------------------------------------------- playback

    stopAv: function () {
      this.token++;
      this.playing = false;
      this.opening = false;
      clearTimeout(this.seekTimer);
      this.seekTarget = -1;
      if (!av) return;
      try { av.stop(); } catch (e) { /* not playing */ }
      try { av.close(); } catch (e) { /* not open */ }
    },

    play: function (index, startMs) {
      this.saveResume();
      this.stopAv();
      this.index = index;
      this.item = this.list[index];
      this.key = srcKey(this.src) + '|' + joinPath(this.folder, this.item.n);
      this.duration = 0;
      this.lastTime = 0;
      this.triedPath = false;
      this.cues = null;
      this.subName = '';
      this.embActive = false;
      this.showSub('');
      this.tracks = { audio: [], text: [] };
      this.curAudio = -1;
      this.curText = -1;
      $('player-title').textContent = this.item.n;
      $('audio-art').style.display = this.item.t === 'a' ? 'block' : 'none';
      $('audio-name').textContent = this.item.n;

      if (startMs === null || startMs === undefined) {
        var rec = Resume.get(this.key);
        startMs = 0;
        if (S.resume && rec && rec.t > 10000 && (!rec.d || rec.t < rec.d - 20000)) startMs = rec.t;
      }
      this.url = Source.mediaUrl(this.src, this.folder, this.item);
      this.showBar(true);
      this.spinner(true);
      this.startAv(this.url, startMs);
    },

    startAv: function (url, startMs) {
      var self = this, token = ++this.token;
      this.opening = true;
      this.startMs = startMs;
      if (!av) { this.failed('NO_AVPLAY'); return; }
      try {
        av.open(url);
        av.setListener(this.listener);
        av.setDisplayRect(0, 0, 1920, 1080);
        av.setDisplayMethod(S.fit === 'fill' ? 'PLAYER_DISPLAY_MODE_FULL_SCREEN' : 'PLAYER_DISPLAY_MODE_LETTER_BOX');
      } catch (e) {
        this.failed(e && (e.name || e.message) || 'OPEN');
        return;
      }
      av.prepareAsync(function () {
        if (token !== self.token) return;
        try { self.duration = av.getDuration() || 0; } catch (e) { self.duration = 0; }
        self.readTracks();
        var go = function () {
          if (token !== self.token) return;
          try { av.play(); } catch (e) { /* ignore */ }
          self.opening = false;
          self.playing = true;
          self.spinner(false);
          screenSaver(false);
          self.showBar(false);
        };
        if (startMs > 0) {
          toast('كمّلنا من ' + fmtTime(startMs) + ' — «شغّل من الأول» في القائمة ▼', 3500);
          try { av.seekTo(startMs, go, go); } catch (e) { go(); }
        } else {
          go();
        }
        self.setupSubtitles();
      }, function (e) {
        if (token !== self.token) return;
        self.failed(e && (e.name || e.message || e) || 'PREPARE');
      });
    },

    failed: function (e) {
      var self = this;
      this.opening = false;
      this.playing = false;
      this.spinner(false);
      // USB: some TVs want a plain absolute path instead of file://
      if (!this.triedPath && this.url && this.url.indexOf('file://') === 0) {
        this.triedPath = true;
        var plain = decodeURIComponent(this.url.replace(/^file:\/\//, ''));
        this.stopAvOnly();
        this.url = plain;
        this.startAv(plain, this.startMs || 0);
        return;
      }
      var code = String(e || '');
      var msg = /NOT_SUPPORTED|UNSUPPORTED|FORMAT|CODEC/i.test(code) ? 'الشاشة مش بتدعم نوع الفيديو ده'
        : /CONNECTION|NETWORK|TIMEOUT|INVALID_URI/i.test(code) && this.src.type === 'pc' ? 'الاتصال بالكمبيوتر وقع' : 'مش قادر يشغّل الملف ده';
      toast(msg + (code ? '  (' + code.replace(/^PLAYER_ERROR_/, '') + ')' : ''), 4000);
      this.showBar(true);
      // skip to the next file after a moment (like a broken file in a playlist)
      var token = this.token;
      setTimeout(function () {
        if (token !== self.token || topScreen() !== self) return;
        if (S.autoNext && self.index + 1 < self.list.length) self.play(self.index + 1, 0);
      }, 4000);
    },

    stopAvOnly: function () {
      if (!av) return;
      try { av.stop(); } catch (e) { /* ignore */ }
      try { av.close(); } catch (e) { /* ignore */ }
    },

    ended: function () {
      Resume.remove(this.key);
      this.playing = false;
      if (S.autoNext && this.index + 1 < this.list.length) {
        toast('اللي بعده: ' + this.list[this.index + 1].n, 3000);
        this.play(this.index + 1, 0);
      } else {
        this.item = this.item || null;
        pop();
      }
    },

    curTime: function () {
      if (!av) return this.lastTime;
      try { var t = av.getCurrentTime(); if (t >= 0) this.lastTime = t; } catch (e) { /* ignore */ }
      return this.lastTime;
    },

    saveResume: function () {
      if (!this.item || !this.key) return;
      var t = this.curTime(), d = this.duration;
      if (d > 60000 && t > 10000 && t < d - 20000) {
        Resume.set(this.key, { t: t, d: d, n: this.item.n, src: srcRef(this.src), folder: this.folder, file: this.item.n });
      } else if (d > 0 && t >= d - 20000) {
        Resume.remove(this.key);
      }
    },

    togglePause: function () {
      if (!av || this.opening) return;
      try {
        var st = av.getState();
        if (st === 'PLAYING') { av.pause(); this.playing = false; this.osd('❚❚'); screenSaver(true); }
        else if (st === 'PAUSED' || st === 'READY') { av.play(); this.playing = true; this.osd('▶'); screenSaver(false); }
      } catch (e) { /* ignore */ }
      this.showBar(!this.playing);
    },

    seekBy: function (ms) {
      if (!av || this.opening || !this.duration) return;
      var base = this.seekTarget >= 0 ? this.seekTarget : this.curTime();
      this.seekTarget = clamp(base + ms, 0, Math.max(0, this.duration - 3000));
      this.seekSum += ms;
      this.osd((this.seekSum > 0 ? '+' : '−') + Math.round(Math.abs(this.seekSum) / 1000) + ' ث');
      this.showBar(true);
      this.update();
      var self = this;
      clearTimeout(this.seekTimer);
      this.seekTimer = setTimeout(function () { self.doSeek(); }, 650);   // presses close together add up
    },

    seekTo: function (ms) {
      if (!av || this.opening || !this.duration) return;
      this.seekTarget = clamp(ms, 0, Math.max(0, this.duration - 3000));
      this.seekSum = 0;
      this.showBar(true);
      this.doSeek();
    },

    doSeek: function () {
      var self = this, t = this.seekTarget, token = this.token;
      this.seekSum = 0;
      if (t < 0) return;
      var done = function () { if (token === self.token) { self.seekTarget = -1; self.lastTime = t; } };
      try { av.seekTo(t, done, done); } catch (e) { done(); }
    },

    next: function (d) {
      var j = this.index + d;
      if (j < 0 || j >= this.list.length) { toast(d > 0 ? 'ده آخر ملف' : 'ده أول ملف'); return; }
      this.play(j, null);
    },

    // ---------------------------------------------------------- screen parts

    spinner: function (on) {
      $('spinner').style.display = on ? 'block' : 'none';
      if (!on) $('spinner-text').textContent = '';
    },

    osd: function (text) {
      var o = $('osd');
      o.textContent = text;
      o.className = 'osd show';
      clearTimeout(this.osdTimer);
      this.osdTimer = setTimeout(function () { o.className = 'osd'; }, 900);
    },

    showBar: function (stay) {
      var bar = $('player-bar'), self = this;
      bar.className = 'bar show';
      $('subs').classList.add('raised');
      clearTimeout(this.barTimer);
      if (!stay) this.barTimer = setTimeout(function () { self.hideBar(); }, 4000);
    },

    hideBar: function () {
      if (!this.playing || this.menu) return;
      $('player-bar').className = 'bar';
      $('subs').classList.remove('raised');
    },

    update: function () {
      var t = this.seekTarget >= 0 ? this.seekTarget : this.curTime(), d = this.duration;
      $('player-time').textContent = fmtTime(t) + (d ? '  /  ' + fmtTime(d) : '');
      $('player-fill').style.width = (d ? clamp((t / d) * 100, 0, 100) : 0) + '%';
      if (this.cues) this.showSub(Subs.textAt(this.cues, this.curTime() - this.subDelay));
      var nx = this.list[this.index + 1];
      $('player-next').textContent = nx ? 'اللي بعده: ' + nx.n : '';
    },

    // ---------------------------------------------------------- subtitles

    applySubStyle: function () {
      var box = $('subs');
      box.style.fontSize = Math.round(46 * S.subSize / 100) + 'px';
      box.className = 'subs pos-' + S.subPos + (S.subBg ? ' bg' : '') + (S.subBold ? ' bold' : '') +
        ($('player-bar').className.indexOf('show') >= 0 ? ' raised' : '');
    },

    showSub: function (text) {
      if (text === this.lastSub) return;
      this.lastSub = text;
      var box = $('subs');
      box.innerHTML = '';
      if (!text) { box.style.display = 'none'; return; }
      var lines = text.split('\n');
      for (var i = 0; i < lines.length; i++) {
        box.appendChild(h('span', 'line', lines[i]));
        if (i < lines.length - 1) box.appendChild(document.createElement('br'));
      }
      box.style.display = 'block';
    },

    subFiles: function () {
      var out = [];
      for (var i = 0; i < this.files.length; i++) if (this.files[i].t === 's') out.push(this.files[i]);
      return out;
    },

    /** The subtitle file that belongs to this video: same name (film.srt, film.ar.srt…), Arabic first. */
    bestSub: function () {
      var subs = this.subFiles(), base = baseOf(this.item.n).toLowerCase(), cands = [];
      for (var i = 0; i < subs.length; i++) {
        var b = baseOf(subs[i].n).toLowerCase();
        if (b === base || b.indexOf(base + '.') === 0 || b.indexOf(base + '_') === 0 || b.indexOf(base + ' ') === 0 || b.indexOf(base + '-') === 0) cands.push(subs[i]);
      }
      var videos = 0;
      for (var j = 0; j < this.list.length; j++) if (this.list[j].t === 'v') videos++;
      if (!cands.length && subs.length === 1 && videos === 1) cands.push(subs[0]);
      if (!cands.length) return null;
      var score = function (n) {
        n = n.toLowerCase();
        var s = 0;
        if (/(^|[ ._\-\[(])(ar|ara|arabic|arab)([ ._\-\])]|$)/.test(n) || n.indexOf('عرب') >= 0) s += 10;
        if (extOf(n) === 'srt') s += 2;
        return s;
      };
      cands.sort(function (a, b) { return score(b.n) - score(a.n); });
      return cands[0];
    },

    setupSubtitles: function () {
      var mem = SubMem.get(this.key);
      this.subDelay = mem && mem.d ? mem.d : 0;
      if (mem && mem.f === 'off') { this.silentEmb(true); return; }
      if (mem && mem.f && mem.f.indexOf('emb:') === 0) { this.selectEmb(parseInt(mem.f.substring(4), 10), false); return; }
      var pick = null, subs = this.subFiles();
      if (mem && mem.f) for (var i = 0; i < subs.length; i++) if (subs[i].n === mem.f) pick = subs[i];
      if (!pick) pick = this.bestSub();
      if (pick) this.loadExternal(pick, false);
      else this.embActive = this.tracks.text.length > 0;     // the file's own subtitles, if it has any
    },

    loadExternal: function (sub, remember) {
      var self = this, token = this.token;
      Source.readFile(this.src, this.folder, sub, function (err, text) {
        if (token !== self.token) return;
        if (err) { toast(err === 'big' ? 'ملف الترجمة كبير زيادة' : 'مش قادر أقرا ملف الترجمة'); return; }
        var cues = Subs.parse(text, sub.n);
        if (!cues.length) { toast('ملف الترجمة فاضي أو نوعه مش مدعوم'); return; }
        self.cues = cues;
        self.subName = sub.n;
        self.embActive = false;
        self.silentEmb(true);
        self.lastSub = null;
        if (remember) SubMem.set(self.key, { f: sub.n, d: self.subDelay });
        if (remember) toast('الترجمة: ' + sub.n);
      });
    },

    silentEmb: function (on) {
      if (!av) return;
      try { if (av.setSilentSubtitle) av.setSilentSubtitle(on); } catch (e) { /* ignore */ }
    },

    selectEmb: function (idx, remember) {
      if (!av) return;
      try { av.setSelectTrack('TEXT', idx); } catch (e) { /* ignore */ }
      this.cues = null;
      this.subName = '';
      this.curText = idx;
      this.embActive = true;
      this.silentEmb(false);
      this.showSub('');
      if (remember) SubMem.set(this.key, { f: 'emb:' + idx, d: this.subDelay });
    },

    subsOff: function () {
      this.cues = null;
      this.subName = '';
      this.embActive = false;
      this.silentEmb(true);
      this.showSub('');
      SubMem.set(this.key, { f: 'off', d: this.subDelay });
    },

    embSub: function (duration, text) {
      if (!this.embActive) return;
      var t = String(text || '').replace(/\r/g, '').replace(/<br\s*\/?>/gi, '\n').replace(/<[^>]+>/g, '').replace(/\{\\[^}]*\}/g, '').replace(/\\N/g, '\n');
      this.showSub(t);
      var self = this;
      clearTimeout(this.embTimer);
      if (duration > 0) this.embTimer = setTimeout(function () { self.showSub(''); }, duration);
    },

    readTracks: function () {
      this.tracks = { audio: [], text: [] };
      if (!av) return;
      var info = [];
      try { info = av.getTotalTrackInfo() || []; } catch (e) { return; }
      for (var i = 0; i < info.length; i++) {
        var t = info[i], extra = {};
        try { extra = JSON.parse(t.extra_info || '{}'); } catch (e) { extra = {}; }
        if (t.type === 'AUDIO') {
          var ch = extra.channels ? (extra.channels >= 6 ? ' 5.1' : extra.channels == 2 ? ' ستيريو' : '') : '';
          this.tracks.audio.push({ index: t.index, label: (langName(extra.language) || 'صوت ' + (this.tracks.audio.length + 1)) + ch + (extra.fourCC ? '  (' + extra.fourCC + ')' : '') });
        } else if (t.type === 'TEXT') {
          this.tracks.text.push({ index: t.index, label: langName(extra.track_lang || extra.language) || 'ترجمة ' + (this.tracks.text.length + 1) });
        }
      }
      try {
        var cur = av.getCurrentStreamInfo() || [];
        for (var j = 0; j < cur.length; j++) if (cur[j].type === 'AUDIO') this.curAudio = cur[j].index;
      } catch (e) { /* ignore */ }
    },

    subLabel: function () {
      if (this.cues) return this.subName;
      if (this.embActive) {
        for (var i = 0; i < this.tracks.text.length; i++) if (this.tracks.text[i].index === this.curText) return 'من الفيلم: ' + this.tracks.text[i].label;
        return this.tracks.text.length ? 'من الفيلم' : 'مفيش';
      }
      return 'مقفولة';
    },

    // ---------------------------------------------------------- menu (▼)

    menuRows: function () {
      var self = this, rows = [];
      rows.push({ label: 'الترجمة', value: this.subLabel(), enter: function () { self.openChooser('sub'); } });
      rows.push({ label: 'حجم الترجمة', value: S.subSize + '%', adj: function (d) { S.subSize = clamp(S.subSize + d * 10, 50, 250); saveSettings(); self.applySubStyle(); } });
      rows.push({ label: 'مكان الترجمة', value: POS_NAMES[S.subPos], adj: function (d) { S.subPos = POS[(POS.indexOf(S.subPos) + d + 3) % 3]; saveSettings(); self.applySubStyle(); } });
      var dl = Math.abs(this.subDelay / 1000).toFixed(2).replace(/0$/, '');
      rows.push({ label: 'توقيت الترجمة', value: !this.subDelay ? 'مظبوط' : this.subDelay > 0 ? 'متأخرة ' + dl + ' ث' : 'بدري ' + dl + ' ث', adj: function (d) {
        self.subDelay = clamp(self.subDelay + d * 250, -60000, 60000);
        var m = SubMem.get(self.key) || {};
        m.d = self.subDelay;
        if (!m.f && self.subName) m.f = self.subName;
        SubMem.set(self.key, m);
        self.lastSub = null;
      } });
      rows.push({ label: 'خلفية سودا ورا الترجمة', value: S.subBg ? 'أيوه' : 'لا', adj: function () { S.subBg = !S.subBg; saveSettings(); self.applySubStyle(); } });
      if (this.tracks.audio.length > 1) {
        var al = '';
        for (var i = 0; i < this.tracks.audio.length; i++) if (this.tracks.audio[i].index === this.curAudio) al = this.tracks.audio[i].label;
        rows.push({ label: 'الصوت', value: al || this.tracks.audio[0].label, enter: function () { self.openChooser('audio'); } });
      }
      rows.push({ label: 'شكل الصورة', value: S.fit === 'fill' ? 'ملء الشاشة' : 'الحجم الأصلي', adj: function () {
        S.fit = S.fit === 'fill' ? 'letterbox' : 'fill';
        saveSettings();
        try { av.setDisplayMethod(S.fit === 'fill' ? 'PLAYER_DISPLAY_MODE_FULL_SCREEN' : 'PLAYER_DISPLAY_MODE_LETTER_BOX'); } catch (e) { /* ignore */ }
      } });
      rows.push({ label: 'شغّل من الأول', value: '', enter: function () { self.closeMenu(); self.seekTo(0); } });
      if (this.index + 1 < this.list.length) rows.push({ label: 'الملف اللي بعده', value: this.list[this.index + 1].n, enter: function () { self.closeMenu(); self.next(1); } });
      if (this.index > 0) rows.push({ label: 'الملف اللي قبله', value: this.list[this.index - 1].n, enter: function () { self.closeMenu(); self.next(-1); } });
      return rows;
    },

    openMenu: function () {
      this.menu = { mode: 'main' };
      $('menu').style.display = 'block';
      $('player').className = 'screen menu-open';
      this.showBar(true);
      this.renderMenu(0);
    },

    closeMenu: function () {
      this.menu = null;
      $('menu').style.display = 'none';
      $('player').className = 'screen';
      if (this.playing) this.showBar(false);
    },

    renderMenu: function (keep) {
      var box = $('menu-list'), items = [], i;
      if (!this.menuList) this.menuList = new ListView(box);
      if (this.menu.mode === 'main') {
        $('menu-title').textContent = 'القائمة';
        var rows = this.menuRows();
        for (i = 0; i < rows.length; i++) {
          var r = h('div', 'row setting');
          r.appendChild(h('div', 'title', rows[i].label));
          r.appendChild(valueEl(rows[i]));
          items.push({ el: r, def: rows[i] });
        }
      } else {
        $('menu-title').textContent = this.menu.mode === 'sub' ? 'اختار الترجمة' : 'اختار الصوت';
        var opts = this.menu.options;
        for (i = 0; i < opts.length; i++) {
          var o = h('div', 'row setting' + (opts[i].selected ? ' selected' : ''));
          o.appendChild(h('div', 'title', (opts[i].selected ? '✓  ' : '') + opts[i].label));
          items.push({ el: o, opt: opts[i] });
        }
      }
      this.menuList.set(items, keep);
    },

    openChooser: function (mode) {
      var self = this, opts = [], i;
      if (mode === 'sub') {
        opts.push({ label: 'من غير ترجمة', selected: !this.cues && !this.embActive, act: function () { self.subsOff(); } });
        var subs = this.subFiles();
        for (i = 0; i < subs.length; i++) {
          (function (s) {
            opts.push({ label: s.n, selected: self.subName === s.n, act: function () { self.loadExternal(s, true); } });
          })(subs[i]);
        }
        for (i = 0; i < this.tracks.text.length; i++) {
          (function (t) {
            opts.push({ label: 'من الفيلم: ' + t.label, selected: self.embActive && self.curText === t.index, act: function () { self.selectEmb(t.index, true); } });
          })(this.tracks.text[i]);
        }
      } else {
        for (i = 0; i < this.tracks.audio.length; i++) {
          (function (t) {
            opts.push({ label: t.label, selected: self.curAudio === t.index, act: function () {
              try { av.setSelectTrack('AUDIO', t.index); self.curAudio = t.index; } catch (e) { toast('مش قادر أغيّر الصوت'); }
            } });
          })(this.tracks.audio[i]);
        }
      }
      var sel = 0;
      for (i = 0; i < opts.length; i++) if (opts[i].selected) sel = i;
      this.menu = { mode: mode, options: opts, back: this.menuList ? this.menuList.index : 0 };
      this.renderMenu(sel);
    },

    menuKey: function (k) {
      var it = this.menuList.current();
      if (k === KEY.UP) { this.menuList.move(-1); return true; }
      if (k === KEY.DOWN) { this.menuList.move(1); return true; }
      if (k === KEY.BACK) {
        if (this.menu.mode !== 'main') { var b = this.menu.back; this.menu = { mode: 'main' }; this.renderMenu(b); }
        else this.closeMenu();
        return true;
      }
      if (!it) return true;
      if (this.menu.mode === 'main') {
        if ((k === KEY.LEFT || k === KEY.RIGHT || k === KEY.ENTER) && it.def.adj) {
          it.def.adj(k === KEY.LEFT ? -1 : 1);
          this.renderMenu(this.menuList.index);
          return true;
        }
        if (k === KEY.ENTER && it.def.enter) { it.def.enter(); return true; }
        return true;
      }
      if (k === KEY.ENTER) {
        it.opt.act();
        var b2 = this.menu.back;
        this.menu = { mode: 'main' };
        this.renderMenu(b2);
      }
      return true;
    },

    // ---------------------------------------------------------- keys

    onKey: function (k) {
      if (this.menu) return this.menuKey(k);
      var skip = (S.skip || 10) * 1000;
      if (k === KEY.ENTER || k === KEY.PLAYPAUSE) { this.togglePause(); return true; }
      if (k === KEY.PLAY) { if (!this.playing) this.togglePause(); return true; }
      if (k === KEY.PAUSE) { if (this.playing) this.togglePause(); return true; }
      if (k === KEY.LEFT) { this.seekBy(-skip); return true; }
      if (k === KEY.RIGHT) { this.seekBy(skip); return true; }
      if (k === KEY.RW) { this.seekBy(-60000); return true; }
      if (k === KEY.FF) { this.seekBy(60000); return true; }
      if (k === KEY.UP || k === KEY.INFO) { this.showBar(false); return true; }
      if (k === KEY.DOWN) { this.openMenu(); return true; }
      if (k === KEY.CHUP || k === KEY.NEXT) { this.next(1); return true; }
      if (k === KEY.CHDOWN || k === KEY.PREV) { this.next(-1); return true; }
      if (k === KEY.RED) { this.openMenu(); this.openChooser('sub'); return true; }
      if (k === KEY.GREEN) { if (this.tracks.audio.length > 1) { this.openMenu(); this.openChooser('audio'); } else toast('الملف ده فيه صوت واحد بس'); return true; }
      if (k === KEY.YELLOW) { S.subSize = S.subSize >= 200 ? 70 : S.subSize + 10; saveSettings(); this.applySubStyle(); toast('حجم الترجمة ' + S.subSize + '%'); return true; }
      if (k === KEY.BLUE) { S.subPos = POS[(POS.indexOf(S.subPos) + 1) % 3]; saveSettings(); this.applySubStyle(); toast('الترجمة ' + POS_NAMES[S.subPos]); return true; }
      if (k >= 48 && k <= 57 && this.duration) { this.seekTo(this.duration * (k - 48) / 10); this.osd((k - 48) * 10 + '%'); return true; }
      if (k === KEY.STOP || k === KEY.BACK) { pop(); return true; }
      return false;
    }
  };

  // ================================================================== start

  function onKeyDown(e) {
    var k = e.keyCode;
    if (k === 27 || k === 8 && !dialog) k = KEY.BACK;      // Esc / Backspace on a PC keyboard (testing)
    if (k === 32) k = KEY.PLAYPAUSE;
    var handled = dialog ? dialog.onKey(k) : (topScreen() ? topScreen().onKey(k) : false);
    if (handled) e.preventDefault();
  }

  function start() {
    registerKeys();
    Home.init();
    Settings.init();
    Player.init();
    document.addEventListener('keydown', onKeyDown);
    document.addEventListener('visibilitychange', function () {
      if (topScreen() !== Player || !av) return;
      if (document.hidden) { Player.saveResume(); try { av.suspend(); } catch (e) { /* ignore */ } }
      else { try { av.restore(); } catch (e) { /* ignore */ } }
    });
    window.addEventListener('pagehide', function () { if (topScreen() === Player) Player.saveResume(); });
    try {
      if (window.tizen && tizen.filesystem && tizen.filesystem.addStorageStateChangeListener) {
        tizen.filesystem.addStorageStateChangeListener(function () { if (topScreen() === Home) Home.refresh(true); });
      }
    } catch (e) { /* ignore */ }
    updateClock();
    setInterval(updateClock, 15000);
    $('version').textContent = 'TV ' + VERSION;
    push(Home);
    Home.checkKnown();
    if (!PCs.list.length) Home.scan(false);    // first start: look for PCs in the background
  }

  // exposed for the tests only
  window.EPApp = { Home: Home, Player: Player, Settings: Settings, KEY: KEY, Resume: Resume, SubMem: SubMem, PCs: PCs, stack: stack, naturalCompare: naturalCompare };

  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', start); else start();
})();
