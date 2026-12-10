// ==================== Frida 考试模式增强绕过 ====================
// 运行时由 FridaBridge 注入，自动附着到 cxstudy.exe 渲染进程

(function () {
  'use strict';

  // ---------- 工具函数 ----------
  const send = (msg) => { try { __frida_send__(msg); } catch(e) {} };
  const safeRequire = (id) => { try { return require(id); } catch(e) { return null; } };
  const hookMethod = (obj, method, replacement) => {
    if (!obj || !obj[method]) return;
    const orig = obj[method];
    obj[method] = function(...args) {
      try { return replacement.apply(this, [orig, ...args]); } catch(e) { return orig.apply(this, args); }
    };
  };

  // ---------- 1. 彻底禁用桌面捕获 ----------
  setTimeout(() => {
    try {
      const { desktopCapturer } = require('electron');
      if (desktopCapturer) {
        const origGetSources = desktopCapturer.getSources;
        desktopCapturer.getSources = async (opts) => {
          send({ type: 'exam_bypass', action: 'desktopCapturer_blocked', opts });
          return [{
            id: 'screen:virtual',
            name: 'Virtual Display',
            thumbnail: { toDataURL: () => 'data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8/5+hHgAHggJ/PchI7wAAAABJRU5ErkJggg==' },
            display_id: 'virtual'
          }];
        };
      }
    } catch(e) {}
  }, 300);

  // ---------- 2. 禁用 ScreenControl / 屏幕监控 ----------
  setTimeout(() => {
    try {
      const ScreenControl = safeRequire('@cx/cxcore/dist/renderer/ScreenControl');
      if (ScreenControl?.default) {
        ['startCapture','stopCapture','startMonitor','stopMonitor','onScreenshot'].forEach(m => {
          if (ScreenControl.default[m]) ScreenControl.default[m] = () => Promise.resolve();
        });
        if (ScreenControl.default.setIgnoreMouseEvents) ScreenControl.default.setIgnoreMouseEvents(false);
        send({ type: 'exam_bypass', action: 'ScreenControl_neutralized' });
      }
    } catch(e) {}
  }, 500);

  // ---------- 3. 禁用 HIDBlackHelper (键鼠拦截) ----------
  setTimeout(() => {
    try {
      const HIDBlack = safeRequire('@cx/cxcore/dist/renderer/HIDBlackHelper');
      if (HIDBlack?.default) {
        ['install','enable','disable','hook','unhook'].forEach(m => {
          if (HIDBlack.default[m]) HIDBlack.default[m] = () => {};
        });
        if (HIDBlack.default.uninstall) HIDBlack.default.uninstall();
        send({ type: 'exam_bypass', action: 'HIDBlack_neutralized' });
      }
    } catch(e) {}
  }, 600);

  // ---------- 4. Hook JsBridge IPC 调用 (题目/考试/答题) ----------
  setTimeout(() => {
    try {
      const JsBridge = safeRequire('@cx/cxcore/dist/renderer/JsBridge');
      if (JsBridge?.default?.call) {
        const orig = JsBridge.default.call;
        JsBridge.default.call = async function(method, params) {
          const result = await orig.apply(this, [method, params]);
          if (method && /question|exam|ketang|paper|answer|submit|heartbeat|anti.?cheat/i.test(method)) {
            send({ type: 'ipc_call', method, params, result, timestamp: Date.now() });
          }
          return result;
        };
        send({ type: 'exam_bypass', action: 'JsBridge_hooked' });
      }
    } catch(e) {}
  }, 800);

  // ---------- 5. Hook KetangHelper (课堂/考试题目) ----------
  setTimeout(() => {
    try {
      const KetangHelper = safeRequire('@cx/cxcore/dist/renderer/ketang/KetangHelper');
      if (KetangHelper?.default?.getCurrentQuestion) {
        const orig = KetangHelper.default.getCurrentQuestion;
        KetangHelper.default.getCurrentQuestion = async function() {
          const q = await orig.apply(this, arguments);
          send({ type: 'current_question', question: q, timestamp: Date.now() });
          return q;
        };
      }
      if (KetangHelper?.default?.submitAnswer) {
        const orig = KetangHelper.default.submitAnswer;
        KetangHelper.default.submitAnswer = async function(...args) {
          send({ type: 'submit_answer', args, timestamp: Date.now() });
          return orig.apply(this, args);
        };
      }
      send({ type: 'exam_bypass', action: 'KetangHelper_hooked' });
    } catch(e) {}
  }, 1000);

  // ---------- 6. 禁用全屏强制 & 焦点锁定 ----------
  setTimeout(() => {
    try {
      const { remote, BrowserWindow } = require('electron');
      const win = remote?.getCurrentWindow() || BrowserWindow?.getFocusedWindow();
      if (win) {
        // 防止被强制全屏
        const origSetFullScreen = win.setFullScreen;
        win.setFullScreen = function(flag) {
          send({ type: 'exam_bypass', action: 'setFullScreen_blocked', requested: flag });
          if (flag === true) return; // 拒绝进入全屏
          return origSetFullScreen.call(this, flag);
        };
        // 防止焦点被盗
        const origBlur = win.blur;
        win.blur = function() { send({ type: 'exam_bypass', action: 'blur_blocked' }); };
        // 防止最小化/隐藏
        ['minimize','hide','close'].forEach(m => {
          const orig = win[m];
          if (orig) win[m] = function() { send({ type: 'exam_bypass', action: m + '_blocked' }); };
        });
        // 当前如果是全屏，退出
        if (win.isFullScreen()) win.setFullScreen(false);
        send({ type: 'exam_bypass', action: 'window_protected' });
      }
    } catch(e) {}
  }, 500);

  // ---------- 7. 剪贴板保护 ----------
  setTimeout(() => {
    try {
      const { clipboard } = require('electron');
      if (clipboard) {
        const origRead = clipboard.readText;
        const origWrite = clipboard.writeText;
        clipboard.readText = function(...args) {
          send({ type: 'clipboard_read', timestamp: Date.now() });
          return origRead.apply(this, args);
        };
        clipboard.writeText = function(...args) {
          send({ type: 'clipboard_write', text: args[0]?.substring(0,100), timestamp: Date.now() });
          return origWrite.apply(this, args);
        };
        // 防止被清空
        clipboard.clear = function() { send({ type: 'exam_bypass', action: 'clipboard_clear_blocked' }); };
      }
    } catch(e) {}
  }, 700);

  // ---------- 8. 禁用网络监控 / 允许 AI API ----------
  setTimeout(() => {
    try {
      const { session } = require('electron');
      if (session?.defaultSession?.webRequest) {
        const origOnBeforeRequest = session.defaultSession.webRequest.onBeforeRequest;
        session.defaultSession.webRequest.onBeforeRequest = function(filter, listener) {
          // 放行 API 请求到 deepseek/omniroute/自定义
          const wrapped = (details, cb) => {
            const url = details?.url || '';
            if (/api\.deepseek\.com|omniroute|openai|azure|localhost|127\.0\.0\.1/.test(url)) {
              return cb({ cancel: false });
            }
            return listener(details, cb);
          };
          return origOnBeforeRequest.call(this, filter, wrapped);
        };
        send({ type: 'exam_bypass', action: 'webRequest_hooked' });
      }
    } catch(e) {}
  }, 1200);

  // ---------- 9. 反虚拟机/远程桌面检测欺骗 ----------
  setTimeout(() => {
    try {
      // 修改 navigator 特征
      Object.defineProperty(navigator, 'userAgent', {
        get: () => navigator.userAgent.replace(/Headless|Chrome-Lighthouse|Electron/g, 'Chrome/120.0.0.0'),
        configurable: true
      });
      // 伪造硬件并发
      Object.defineProperty(navigator, 'hardwareConcurrency', { get: () => 8, configurable: true });
      // 伪造设备内存
      Object.defineProperty(navigator, 'deviceMemory', { get: () => 8, configurable: true });
      // 伪造连接
      if (navigator.connection) {
        Object.defineProperty(navigator.connection, 'effectiveType', { get: () => '4g', configurable: true });
        Object.defineProperty(navigator.connection, 'rtt', { get: () => 50, configurable: true });
        Object.defineProperty(navigator.connection, 'downlink', { get: () => 10, configurable: true });
      }
      // 伪造屏幕
      Object.defineProperty(screen, 'width', { get: () => 1920, configurable: true });
      Object.defineProperty(screen, 'height', { get: () => 1080, configurable: true });
      Object.defineProperty(screen, 'availWidth', { get: () => 1920, configurable: true });
      Object.defineProperty(screen, 'availHeight', { get: () => 1040, configurable: true });
      // 移除 webdriver 标记
      delete navigator.__proto__.webdriver;
      send({ type: 'exam_bypass', action: 'fingerprint_spoofed' });
    } catch(e) {}
  }, 400);

  // ---------- 10. 心跳/防作弊定时器拦截 ----------
  setTimeout(() => {
    try {
      const origSetInterval = window.setInterval;
      window.setInterval = function(fn, delay, ...args) {
        const fnStr = fn?.toString() || '';
        if (/heartbeat|anti.?cheat|monitor|detect|check.?env|verify/.test(fnStr)) {
          send({ type: 'exam_bypass', action: 'heartbeat_blocked', delay, fn: fnStr.substring(0,200) });
          return origSetInterval(() => {}, 86400000); // 改为 24h 一次
        }
        return origSetInterval(fn, delay, ...args);
      };
      const origSetTimeout = window.setTimeout;
      window.setTimeout = function(fn, delay, ...args) {
        const fnStr = fn?.toString() || '';
        if (/heartbeat|anti.?cheat|monitor|detect|check.?env|verify/.test(fnStr) && delay > 5000) {
          send({ type: 'exam_bypass', action: 'timeout_heartbeat_blocked', delay });
          return origSetTimeout(() => {}, 86400000);
        }
        return origSetTimeout(fn, delay, ...args);
      };
    } catch(e) {}
  }, 300);

  // ---------- 11. 题目数据解密/劫持 (若有加密) ----------
  setTimeout(() => {
    try {
      const Crypto = safeRequire('@cx/cxcore/dist/renderer/utils/CryptoUtil') || safeRequire('crypto-js');
      if (Crypto) {
        ['decrypt','encrypt','aesDecrypt','aesEncrypt','desDecrypt','desEncrypt'].forEach(m => {
          if (Crypto[m]) {
            const orig = Crypto[m];
            Crypto[m] = function(...args) {
              const result = orig.apply(this, args);
              send({ type: 'crypto_call', method: m, input: args[0]?.substring(0,200), output: result?.substring(0,200), timestamp: Date.now() });
              return result;
            };
          }
        });
        send({ type: 'exam_bypass', action: 'crypto_hooked' });
      }
    } catch(e) {}
  }, 1500);

  // ---------- 12. 进程/窗口枚举欺骗 (Renderer 侧) ----------
  setTimeout(() => {
    try {
      const { remote } = require('electron');
      if (remote?.process) {
        const origGetProcessList = remote.process.getProcessList;
        if (origGetProcessList) {
          remote.process.getProcessList = function() {
            send({ type: 'exam_bypass', action: 'getProcessList_called' });
            return origGetProcessList.call(this).filter(p => !/studiaai|frida|cheat|hook/i.test(p.name));
          };
        }
      }
    } catch(e) {}
  }, 1000);

  send({ type: 'ready', msg: 'Exam-mode Frida hooks installed', timestamp: Date.now() });
})();

// Frida 注入入口标记
__frida_send__({ type: 'frida_init', script: 'exam_bypass' });
