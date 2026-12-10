// ==================== 学习通考试模式防作弊绕过 Preload ====================
// 运行时释放并通过 --preload 注入到 cxstudy.exe Electron 主进程/渲染进程

const { contextBridge, ipcRenderer, webFrame, desktopCapturer, clipboard, screen } = require('electron');
const fs = require('fs');
const path = require('path');

// ---------- 配置占位符（运行时替换） ----------
const OUTPUT_QUESTIONS_PATH = '__OUTPUT_QUESTIONS_PATH__';
const XUETONG_EXE = '__XUETONG_EXE__';
const ALLOWED_API_DOMAINS = '__ALLOWED_API_DOMAINS__'.split(',').filter(Boolean);

// ---------- 1. 彻底禁用 desktopCapturer (屏蔽截屏/录屏) ----------
Object.defineProperty(global, 'desktopCapturer', {
  get: () => ({
    getSources: async (opts) => [{
      id: 'screen:virtual',
      name: 'Virtual Display',
      thumbnail: { toDataURL: () => 'data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8/5+hHgAHggJ/PchI7wAAAABJRU5ErkJggg==' },
      display_id: 'virtual'
    }]
  }),
  configurable: true
});

// ---------- 2. 解除所有 window message hook (防检测) ----------
['hookWindowMessage','isWindowMessageHooked','unhookWindowMessage','unhookAllWindowMessages'].forEach(k => {
  if (typeof global[k] === 'function') global[k] = () => false;
});

// ---------- 3. 拦截 before-input-event / before-mouse-event ----------
const _origOn = webFrame.on;
webFrame.on = function(event, ...args) {
  if (event === 'before-input-event' || event === 'before-mouse-event') return this;
  return _origOn.apply(this, [event, ...args]);
};

// ---------- 4. 强制 setIgnoreMouseEvents forward=true (允许点击穿透) ----------
const _BrowserWindow = require('electron').BrowserWindow;
if (_BrowserWindow.prototype) {
  const _orig = _BrowserWindow.prototype.setIgnoreMouseEvents;
  _BrowserWindow.prototype.setIgnoreMouseEvents = function(ignore, options) {
    return _orig.call(this, ignore, { ...options, forward: true });
  };
}

// ---------- 5. 退出全屏 ----------
setTimeout(() => {
  try {
    const win = require('electron').remote?.getCurrentWindow() || require('@electron/remote')?.getCurrentWindow();
    if (win && win.isFullScreen()) win.setFullScreen(false);
  } catch(e) {}
}, 500);

// ---------- 6. 题目数据劫持 & 转发 ----------
let _questionBuffer = [];
const _origIpcOn = ipcRenderer.on;
ipcRenderer.on = function(channel, listener) {
  const wrapped = (event, ...args) => {
    const data = args[0];
    if (channel && /question|exam|ketang|paper|answer|submit|heartbeat|anti.?cheat/i.test(channel)) {
      const payload = { channel, data, timestamp: Date.now() };
      _questionBuffer.push(payload);
      try { ipcRenderer.sendToHost('xuetong-question', payload); } catch(e) {}
      try { fs.appendFileSync(OUTPUT_QUESTIONS_PATH, JSON.stringify(payload) + '\n'); } catch(e) {}
    }
    return listener(event, ...args);
  };
  return _origIpcOn.call(this, channel, wrapped);
};

// ---------- 7. 剪贴板保护 (防清空/监控) ----------
const _origClipRead = clipboard.readText;
const _origClipWrite = clipboard.writeText;
clipboard.readText = function(...args) {
  try { ipcRenderer.sendToHost('clipboard_read', { timestamp: Date.now() }); } catch(e) {}
  return _origClipRead.apply(this, args);
};
clipboard.writeText = function(...args) {
  try { ipcRenderer.sendToHost('clipboard_write', { text: args[0]?.substring(0,100), timestamp: Date.now() }); } catch(e) {}
  return _origClipWrite.apply(this, args);
};
clipboard.clear = function() {
  try { ipcRenderer.sendToHost('exam_bypass', { action: 'clipboard_clear_blocked' }); } catch(e) {}
};

// ---------- 8. 屏幕指纹伪造 ----------
Object.defineProperty(screen, 'width', { get: () => 1920, configurable: true });
Object.defineProperty(screen, 'height', { get: () => 1080, configurable: true });
Object.defineProperty(screen, 'availWidth', { get: () => 1920, configurable: true });
Object.defineProperty(screen, 'availHeight', { get: () => 1040, configurable: true });
Object.defineProperty(screen, 'colorDepth', { get: () => 24, configurable: true });
Object.defineProperty(screen, 'pixelDepth', { get: () => 24, configurable: true });

// ---------- 9. 网络请求放行 (仅允许 AI API) ----------
setTimeout(() => {
  try {
    const { session } = require('electron');
    if (session?.defaultSession?.webRequest) {
      const origOnBeforeRequest = session.defaultSession.webRequest.onBeforeRequest;
      session.defaultSession.webRequest.onBeforeRequest = function(filter, listener) {
        const wrapped = (details, cb) => {
          const url = details?.url || '';
          const allowed = ALLOWED_API_DOMAINS.some(d => url.includes(d)) ||
                         /api\.deepseek\.com|omniroute|openai|azure|localhost|127\.0\.0\.1/.test(url);
          if (allowed) return cb({ cancel: false });
          // 记录被拦截的请求
          try { ipcRenderer.sendToHost('network_blocked', { url: url.substring(0,200), timestamp: Date.now() }); } catch(e) {}
          return listener(details, cb);
        };
        return origOnBeforeRequest.call(this, filter, wrapped);
      };
    }
  } catch(e) {}
}, 100);

// ---------- 10. 定时器欺骗 (心跳/防作弊检测) ----------
const _origSetInterval = setInterval;
const _origSetTimeout = setTimeout;
global.setInterval = function(fn, delay, ...args) {
  const fnStr = fn?.toString() || '';
  if (/heartbeat|anti.?cheat|monitor|detect|check.?env|verify|fingerprint/.test(fnStr)) {
    try { ipcRenderer.sendToHost('exam_bypass', { action: 'heartbeat_blocked', delay, fn: fnStr.substring(0,200) }); } catch(e) {}
    return _origSetInterval(() => {}, 86400000); // 改为 24h 一次
  }
  return _origSetInterval(fn, delay, ...args);
};
global.setTimeout = function(fn, delay, ...args) {
  const fnStr = fn?.toString() || '';
  if (/heartbeat|anti.?cheat|monitor|detect|check.?env|verify|fingerprint/.test(fnStr) && delay > 5000) {
    try { ipcRenderer.sendToHost('exam_bypass', { action: 'timeout_heartbeat_blocked', delay }); } catch(e) {}
    return _origSetTimeout(() => {}, 86400000);
  }
  return _origSetTimeout(fn, delay, ...args);

// ---------- 11. 暴露给 StudiaAI 主进程 ----------
contextBridge.exposeInMainWorld('StudiaAIBypass', {
  getQuestions: () => _questionBuffer,
  clearQuestions: () => { _questionBuffer = []; },
  getConfig: () => ({ OUTPUT_QUESTIONS_PATH, ALLOWED_API_DOMAINS }),
  onQuestion: (cb) => { ipcRenderer.on('xuetong-question', (_, payload) => cb(payload)); }
});

console.log('[StudiaAIBypass] Exam-mode preload injected');
