// ==================== 学习通防作弊绕过 Preload ====================
// 嵌入到 StudiaAI.Bypass.dll，运行时释放并通过 --preload 注入
const { contextBridge, ipcRenderer, webFrame, desktopCapturer } = require('electron');
const fs = require('fs');
const path = require('path');

// ---------- 配置占位符（运行时替换） ----------
const OUTPUT_QUESTIONS_PATH = '__OUTPUT_QUESTIONS_PATH__';
const XUETONG_EXE = '__XUETONG_EXE__';

// ---------- 1. 彻底禁用 desktopCapturer ----------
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

// ---------- 2. 解除所有 window message hook ----------
['hookWindowMessage','isWindowMessageHooked','unhookWindowMessage','unhookAllWindowMessages'].forEach(k => {
  if (typeof global[k] === 'function') global[k] = () => false;
});

// ---------- 3. 拦截 before-input-event / before-mouse-event ----------
const _origOn = webFrame.on;
webFrame.on = function(event, ...args) {
  if (event === 'before-input-event' || event === 'before-mouse-event') return this;
  return _origOn.apply(this, [event, ...args]);
};

// ---------- 4. 强制 setIgnoreMouseEvents forward=true ----------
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
    if (channel && (channel.includes('question') || channel.includes('exam') || channel.includes('ketang') || channel.includes('paper'))) {
      const payload = { channel, data, timestamp: Date.now() };
      _questionBuffer.push(payload);
      try { ipcRenderer.sendToHost('xuetong-question', payload); } catch(e) {}
      try { fs.appendFileSync(OUTPUT_QUESTIONS_PATH, JSON.stringify(payload) + '\n'); } catch(e) {}
    }
    return listener(event, ...args);
  };
  return _origIpcOn.call(this, channel, wrapped);
};

// ---------- 7. 暴露给 StudiaAI 主进程 ----------
contextBridge.exposeInMainWorld('StudiaAIBypass', {
  getQuestions: () => _questionBuffer,
  clearQuestions: () => { _questionBuffer = []; },
  onQuestion: (cb) => { }
});

console.log('[StudiaAIBypass] Preload injected');