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

    public IReadOnlyCollection<QuestionPayload> GetPendingQuestions()
    {
        var list = new List<QuestionPayload>();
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
        _logger.LogInformation("Attaching Frida to cxstudy.exe...");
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
            var scriptContent = GetFridaScript();
            _script = createScriptMethod?.Invoke(_session, new object[] { scriptContent });

            // Subscribe to messages
            var messageEvent = _fridaScriptType?.GetEvent("Message");
            var handler = new Action<object, object>((s, e) => OnFridaMessageDynamic(e));
            messageEvent?.AddEventHandler(_script, handler);

            var loadMethod = _fridaScriptType?.GetMethod("Load");
            loadMethod?.Invoke(_script, null);

            _logger.LogInformation("Frida attached and script loaded");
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