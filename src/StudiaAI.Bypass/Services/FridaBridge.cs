namespace StudiaAI.Bypass.Services;

using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StudiaAI.Bypass.Models;

// Frida.NET types (using dynamic to avoid hard dependency)
using FridaSession = System.Object;
using FridaScript = System.Object;
using FridaDevice = System.Object;
using FridaDeviceManager = System.Object;

public sealed class FridaBridge : BackgroundService
{
    private readonly BypassConfig _config;
    private readonly ILogger<FridaBridge> _logger;
    private readonly ConcurrentQueue<QuestionPayload> _questionQueue = new();
    private FridaSession? _session;
    private FridaScript? _script;
    private FridaDevice? _device;
    private CancellationTokenSource? _cts;
    private Type? _fridaSessionType;
    private Type? _fridaScriptType;
    private Type? _fridaDeviceType;
    private Type? _fridaDeviceManagerType;
    private Type? _fridaMessageEventArgsType;
    private bool _examMode = false;

    public event EventHandler<QuestionPayload>? QuestionReceived;

    public FridaBridge(IOptions<BypassConfig> config, ILogger<FridaBridge> logger)
    {
        _config = config.Value;
        _logger = logger;
        LoadFridaTypes();
    }

    private void LoadFridaTypes()
    {
        try
        {
            var fridaAssembly = Assembly.Load("Frida.NET");
            _fridaSessionType = fridaAssembly.GetType("Frida.Session");
            _fridaScriptType = fridaAssembly.GetType("Frida.Script");
            _fridaDeviceType = fridaAssembly.GetType("Frida.Device");
            _fridaDeviceManagerType = fridaAssembly.GetType("Frida.DeviceManager");
            _fridaMessageEventArgsType = fridaAssembly.GetType("Frida.MessageEventArgs");
            _logger.LogDebug("Frida.NET types loaded successfully");
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Frida.NET not available: {Error}", ex.Message);
        }
    }

    public bool IsAttached => _session != null;

    public void EnableExamMode(bool enable = true)
    {
        _examMode = enable;
        _logger.LogInformation("Exam mode {State}", enable ? "ENABLED" : "DISABLED");
    }

    public IReadOnlyCollection<QuestionPayload> GetPendingQuestions()
    {
        var list = new System.Collections.Generic.List<QuestionPayload>();
        while (_questionQueue.TryDequeue(out var q)) list.Add(q);
        return list;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_fridaSessionType == null)
        {
            _logger.LogWarning("Frida.NET not loaded, FridaBridge will not attach");
            await Task.Delay(Timeout.Infinite, stoppingToken);
            return;
        }

        _cts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await AttachAndRunAsync(_cts.Token);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Frida bridge error, retrying in {Ms}ms", _config.FridaAttachRetryMs);
                await Task.Delay(_config.FridaAttachRetryMs, stoppingToken);
            }
        }
    }

    private async Task AttachAndRunAsync(CancellationToken token)
    {
        // 等待 cxstudy.exe 进程
        while (!token.IsCancellationRequested)
        {
            var procs = Process.GetProcessesByName("cxstudy");
            if (procs.Length > 0) break;
            await Task.Delay(1000, token);
        }

        if (token.IsCancellationRequested) return;

        // Attach Frida using reflection
        _logger.LogInformation("Attaching Frida to cxstudy.exe (examMode={ExamMode})...", _examMode);
        try
        {
            var deviceManagerProp = _fridaDeviceManagerType?.GetProperty("Local", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public);
            var deviceManager = deviceManagerProp?.GetValue(null);
            var attachMethod = _fridaDeviceType?.GetMethod("Attach", new[] { typeof(string) });
            _device = attachMethod?.Invoke(null, new object[] { "cxstudy.exe" });

            if (_device == null)
            {
                _logger.LogError("Failed to attach Frida to cxstudy.exe");
                return;
            }

            var createScriptMethod = _fridaSessionType?.GetMethod("CreateScript", new[] { typeof(string) });
            _session = _device;
            var scriptContent = _examMode ? GetExamFridaScript() : GetFridaScript();
            _script = createScriptMethod?.Invoke(_session, new object[] { scriptContent });

            // Subscribe to messages
            var messageEvent = _fridaScriptType?.GetEvent("Message");
            var handler = new Action<object, object>((s, e) => OnFridaMessageDynamic(e));
            messageEvent?.AddEventHandler(_script, handler);

            var loadMethod = _fridaScriptType?.GetMethod("Load");
            loadMethod?.Invoke(_script, null);

            _logger.LogInformation("Frida attached and script loaded (examMode={ExamMode})", _examMode);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to attach Frida");
            return;
        }

        // 保持连接
        while (!token.IsCancellationRequested && _session != null)
        {
            await Task.Delay(5000, token);
            if (Process.GetProcessesByName("cxstudy").Length == 0)
            {
                _logger.LogWarning("cxstudy.exe exited, detaching");
                break;
            }
        }
    }

    private void OnFridaMessageDynamic(object e)
    {
        try
        {
            var messageProp = _fridaMessageEventArgsType?.GetProperty("Message");
            var message = messageProp?.GetValue(e);
            if (message == null) return;

            var typeProp = message.GetType().GetProperty("Type");
            var type = typeProp?.GetValue(message)?.ToString();
            if (type != "send") return;

            var payloadProp = message.GetType().GetProperty("Payload");
            var payloadObj = payloadProp?.GetValue(message);
            var rawTextMethod = payloadObj?.GetType().GetMethod("GetRawText");
            var rawText = rawTextMethod?.Invoke(payloadObj, null)?.ToString();

            if (string.IsNullOrEmpty(rawText)) return;

            var payload = JsonSerializer.Deserialize<QuestionPayload>(rawText);
            if (payload != null)
            {
                _questionQueue.Enqueue(payload);
                QuestionReceived?.Invoke(this, payload);
                Task.Run(() => WriteQuestionToFile(payload));
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to parse Frida message");
        }
    }

    private void WriteQuestionToFile(QuestionPayload payload)
    {
        try
        {
            var dir = Path.GetDirectoryName(_config.OutputQuestionsPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = false });
            File.AppendAllText(_config.OutputQuestionsPath, json + '\n');
        }
        catch { }
    }

    private string GetFridaScript()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var resourceName = "StudiaAI.Bypass.Resources.frida_bypass.js";

        using var stream = assembly.GetManifestResourceStream(resourceName);
        if (stream != null)
        {
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }

        if (File.Exists(_config.FridaScriptPath))
            return File.ReadAllText(_config.FridaScriptPath);

        return EmbeddedFridaScript();
    }

    private string GetExamFridaScript()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var resourceName = "StudiaAI.Bypass.Resources.frida_bypass_exam.js";

        using var stream = assembly.GetManifestResourceStream(resourceName);
        if (stream != null)
        {
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }

        if (File.Exists(_config.FridaExamScriptPath))
            return File.ReadAllText(_config.FridaExamScriptPath);

        return EmbeddedExamFridaScript();
    }

    private string EmbeddedFridaScript() => @"
// ==================== Frida 实时题目提取 ====================
setTimeout(() => {
  try {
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
    const HIDBlack = require('@cx/cxcore/dist/renderer/HIDBlackHelper');
    if (HIDBlack?.default?.uninstall) HIDBlack.default.uninstall();
    if (HIDBlack?.default?.install) HIDBlack.default.install = () => {};
  } catch(e) {}
}, 2000);

setTimeout(() => {
  try {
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
";

    private string EmbeddedExamFridaScript() => @"
// ==================== Frida 考试模式增强绕过 ====================
(function () {
  'use strict';
  const send = (msg) => { try { __frida_send__(msg); } catch(e) {} };
  const safeRequire = (id) => { try { return require(id); } catch(e) { return null; } };

  setTimeout(() => {
    try {
      const { desktopCapturer } = require('electron');
      if (desktopCapturer) {
        const origGetSources = desktopCapturer.getSources;
        desktopCapturer.getSources = async (opts) => {
          send({ type: 'exam_bypass', action: 'desktopCapturer_blocked', opts });
          return [{ id: 'screen:virtual', name: 'Virtual Display', thumbnail: { toDataURL: () => 'data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8/5+hHgAHggJ/PchI7wAAAABJRU5ErkJggg==' }, display_id: 'virtual' }];
        };
      }
    } catch(e) {}
  }, 300);

  setTimeout(() => {
    try {
      const ScreenControl = safeRequire('@cx/cxcore/dist/renderer/ScreenControl');
      if (ScreenControl?.default) {
        ['startCapture','stopCapture','startMonitor','stopMonitor','onScreenshot'].forEach(m => { if (ScreenControl.default[m]) ScreenControl.default[m] = () => Promise.resolve(); });
        if (ScreenControl.default.setIgnoreMouseEvents) ScreenControl.default.setIgnoreMouseEvents(false);
        send({ type: 'exam_bypass', action: 'ScreenControl_neutralized' });
      }
    } catch(e) {}
  }, 500);

  setTimeout(() => {
    try {
      const HIDBlack = safeRequire('@cx/cxcore/dist/renderer/HIDBlackHelper');
      if (HIDBlack?.default) { ['install','enable','disable','hook','unhook'].forEach(m => { if (HIDBlack.default[m]) HIDBlack.default[m] = () => {}; }); if (HIDBlack.default.uninstall) HIDBlack.default.uninstall(); send({ type: 'exam_bypass', action: 'HIDBlack_neutralized' }); }
    } catch(e) {}
  }, 600);

  setTimeout(() => {
    try {
      const JsBridge = safeRequire('@cx/cxcore/dist/renderer/JsBridge');
      if (JsBridge?.default?.call) {
        const orig = JsBridge.default.call;
        JsBridge.default.call = async function(method, params) { const result = await orig.apply(this, [method, params]); if (method && /question|exam|ketang|paper|answer|submit|heartbeat|anti.?cheat/i.test(method)) { send({ type: 'ipc_call', method, params, result, timestamp: Date.now() }); } return result; };
        send({ type: 'exam_bypass', action: 'JsBridge_hooked' });
      }
    } catch(e) {}
  }, 800);

  setTimeout(() => {
    try {
      const KetangHelper = safeRequire('@cx/cxcore/dist/renderer/ketang/KetangHelper');
      if (KetangHelper?.default?.getCurrentQuestion) { const orig = KetangHelper.default.getCurrentQuestion; KetangHelper.default.getCurrentQuestion = async function() { const q = await orig.apply(this, arguments); send({ type: 'current_question', question: q, timestamp: Date.now() }); return q; }; }
      if (KetangHelper?.default?.submitAnswer) { const orig = KetangHelper.default.submitAnswer; KetangHelper.default.submitAnswer = async function(...args) { send({ type: 'submit_answer', args, timestamp: Date.now() }); return orig.apply(this, args); }; }
      send({ type: 'exam_bypass', action: 'KetangHelper_hooked' });
    } catch(e) {}
  }, 1000);

  setTimeout(() => {
    try {
      const { remote, BrowserWindow } = require('electron');
      const win = remote?.getCurrentWindow() || BrowserWindow?.getFocusedWindow();
      if (win) { const origSetFullScreen = win.setFullScreen; win.setFullScreen = function(flag) { send({ type: 'exam_bypass', action: 'setFullScreen_blocked', requested: flag }); if (flag === true) return; return origSetFullScreen.call(this, flag); }; const origBlur = win.blur; win.blur = function() { send({ type: 'exam_bypass', action: 'blur_blocked' }); }; ['minimize','hide','close'].forEach(m => { const orig = win[m]; if (orig) win[m] = function() { send({ type: 'exam_bypass', action: m + '_blocked' }); }; }); if (win.isFullScreen()) win.setFullScreen(false); send({ type: 'exam_bypass', action: 'window_protected' }); }
    } catch(e) {}
  }, 500);

  setTimeout(() => {
    try {
      const { clipboard } = require('electron');
      if (clipboard) { const origRead = clipboard.readText; const origWrite = clipboard.writeText; clipboard.readText = function(...args) { send({ type: 'clipboard_read', timestamp: Date.now() }); return origRead.apply(this, args); }; clipboard.writeText = function(...args) { send({ type: 'clipboard_write', text: args[0]?.substring(0,100), timestamp: Date.now() }); return origWrite.apply(this, args); }; clipboard.clear = function() { send({ type: 'exam_bypass', action: 'clipboard_clear_blocked' }); }; }
    } catch(e) {}
  }, 700);

  setTimeout(() => {
    try {
      const { session } = require('electron');
      if (session?.defaultSession?.webRequest) {
        const origOnBeforeRequest = session.defaultSession.webRequest.onBeforeRequest;
        session.defaultSession.webRequest.onBeforeRequest = function(filter, listener) {
          const wrapped = (details, cb) => { const url = details?.url || ''; if (/api\.deepseek\.com|omniroute|openai|azure|localhost|127\.0\.0\.1/.test(url)) return cb({ cancel: false }); return listener(details, cb); };
          return origOnBeforeRequest.call(this, filter, wrapped);
        };
        send({ type: 'exam_bypass', action: 'webRequest_hooked' });
      }
    } catch(e) {}
  }, 1200);

  setTimeout(() => {
    try {
      Object.defineProperty(navigator, 'userAgent', { get: () => navigator.userAgent.replace(/Headless|Chrome-Lighthouse|Electron/g, 'Chrome/120.0.0.0'), configurable: true });
      Object.defineProperty(navigator, 'hardwareConcurrency', { get: () => 8, configurable: true });
      Object.defineProperty(navigator, 'deviceMemory', { get: () => 8, configurable: true });
      if (navigator.connection) { Object.defineProperty(navigator.connection, 'effectiveType', { get: () => '4g', configurable: true }); Object.defineProperty(navigator.connection, 'rtt', { get: () => 50, configurable: true }); Object.defineProperty(navigator.connection, 'downlink', { get: () => 10, configurable: true }); }
      Object.defineProperty(screen, 'width', { get: () => 1920, configurable: true });
      Object.defineProperty(screen, 'height', { get: () => 1080, configurable: true });
      Object.defineProperty(screen, 'availWidth', { get: () => 1920, configurable: true });
      Object.defineProperty(screen, 'availHeight', { get: () => 1040, configurable: true });
      delete navigator.__proto__.webdriver;
      send({ type: 'exam_bypass', action: 'fingerprint_spoofed' });
    } catch(e) {}
  }, 400);

  setTimeout(() => {
    try {
      const origSetInterval = window.setInterval;
      window.setInterval = function(fn, delay, ...args) { const fnStr = fn?.toString() || ''; if (/heartbeat|anti.?cheat|monitor|detect|check.?env|verify/.test(fnStr)) { send({ type: 'exam_bypass', action: 'heartbeat_blocked', delay, fn: fnStr.substring(0,200) }); return origSetInterval(() => {}, 86400000); } return origSetInterval(fn, delay, ...args); };
      const origSetTimeout = window.setTimeout;
      window.setTimeout = function(fn, delay, ...args) { const fnStr = fn?.toString() || ''; if (/heartbeat|anti.?cheat|monitor|detect|check.?env|verify/.test(fnStr) && delay > 5000) { send({ type: 'exam_bypass', action: 'timeout_heartbeat_blocked', delay }); return origSetTimeout(() => {}, 86400000); } return origSetTimeout(fn, delay, ...args); };
    } catch(e) {}
  }, 300);

  setTimeout(() => {
    try {
      const Crypto = safeRequire('@cx/cxcore/dist/renderer/utils/CryptoUtil') || safeRequire('crypto-js');
      if (Crypto) { ['decrypt','encrypt','aesDecrypt','aesEncrypt','desDecrypt','desEncrypt'].forEach(m => { if (Crypto[m]) { const orig = Crypto[m]; Crypto[m] = function(...args) { const result = orig.apply(this, args); send({ type: 'crypto_call', method: m, input: args[0]?.substring(0,200), output: result?.substring(0,200), timestamp: Date.now() }); return result; }; } }); send({ type: 'exam_bypass', action: 'crypto_hooked' }); }
    } catch(e) {}
  }, 1500);

  setTimeout(() => {
    try {
      const { remote } = require('electron');
      if (remote?.process) { const origGetProcessList = remote.process.getProcessList; if (origGetProcessList) { remote.process.getProcessList = function() { send({ type: 'exam_bypass', action: 'getProcessList_called' }); return origGetProcessList.call(this).filter(p => !/studiaai|frida|cheat|hook/i.test(p.name)); }; } }
    } catch(e) {}
  }, 1000);

  send({ type: 'ready', msg: 'Exam-mode Frida hooks installed', timestamp: Date.now() });
})();

__frida_send__({ type: 'frida_init', script: 'exam_bypass' });
";

    public override void Dispose()
    {
        try
        {
            if (_script != null)
            {
                var unloadMethod = _fridaScriptType?.GetMethod("Unload");
                unloadMethod?.Invoke(_script, null);
            }
        }
        catch { }

        try
        {
            if (_session != null)
            {
                var detachMethod = _fridaSessionType?.GetMethod("Detach");
                detachMethod?.Invoke(_session, null);
            }
        }
        catch { }

        base.Dispose();
    }
}
