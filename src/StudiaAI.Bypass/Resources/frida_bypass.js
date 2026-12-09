// ==================== Frida 实时题目提取 ====================
setTimeout(() => {
  try {
    // Hook JsBridge.call
    const JsBridge = require('@cx/cxcore/dist/renderer/JsBridge');
    if (JsBridge?.default?.call) {
      const orig = JsBridge.default.call;
      JsBridge.default.call = async function(method, params) {
        const result = await orig.apply(this, [method, params]);
        if (method && (method.includes('question') || method.includes('exam') || method.includes('ketang') || method.includes('paper'))) {
          send({ type: 'ipc_call', method, params, result });
        }
        return result;
      };
    }
  } catch(e) {}
}, 1000);

setTimeout(() => {
  try {
    // Hook KetangHelper.getCurrentQuestion
    const KetangHelper = require('@cx/cxcore/dist/renderer/ketang/KetangHelper');
    if (KetangHelper?.default?.getCurrentQuestion) {
      const orig = KetangHelper.default.getCurrentQuestion;
      KetangHelper.default.getCurrentQuestion = async function() {
        const q = await orig.apply(this, arguments);
        send({ type: 'current_question', question: q });
        return q;
      };
    }
  } catch(e) {}
}, 1500);

setTimeout(() => {
  try {
    // 禁用 HIDBlackHelper
    const HIDBlack = require('@cx/cxcore/dist/renderer/HIDBlackHelper');
    if (HIDBlack?.default?.uninstall) HIDBlack.default.uninstall();
    if (HIDBlack?.default?.install) HIDBlack.default.install = () => {};
  } catch(e) {}
}, 2000);

setTimeout(() => {
  try {
    // 禁用 ScreenControl
    const ScreenControl = require('@cx/cxcore/dist/renderer/ScreenControl');
    if (ScreenControl?.default) {
      if (ScreenControl.default.setIgnoreMouseEvents) ScreenControl.default.setIgnoreMouseEvents(false);
      if (ScreenControl.default.startCapture) ScreenControl.default.startCapture = () => Promise.resolve();
    }
  } catch(e) {}
}, 2000);

setTimeout(() => {
  try {
    const { remote } = require('electron');
    const win = remote?.getCurrentWindow();
    if (win && win.isFullScreen()) win.setFullScreen(false);
  } catch(e) {}
}, 500);

send({ type: 'ready', msg: 'Frida hooks installed' });