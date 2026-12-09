using System.Diagnostics;
using System.IO;
using System.Windows;
using StudiaAI.AI;
using StudiaAI.Core;
using StudiaAI.LocalBridge;
using StudiaAI.Ocr;
using StudiaAI.Storage;

namespace StudiaAI.Desktop;

public partial class MainWindow : Window
{
    readonly string _dataDir = Path.Combine(AppContext.BaseDirectory, "data");
    readonly Database _db; readonly PasswordSecretStore _secrets; readonly AnalysisService _svc; readonly OverlayWindow _overlay = new();
    readonly BridgeServer _bridge; readonly OcrQuestionPipeline _ocrPipeline; ProviderConfig _prov = new();
    Question? _last; CancellationTokenSource? _cts;

    public MainWindow()
    {
        InitializeComponent();
        Directory.CreateDirectory(_dataDir); Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "logs"));
        _db = new Database(Path.Combine(_dataDir, "studia.db")); _db.Migrate();
        _secrets = new PasswordSecretStore(Path.Combine(_dataDir, "secrets.bin"));
        _ocrPipeline = new OcrQuestionPipeline(new SingleScreenCapture(), new WindowsOcrProvider(), Path.Combine(_dataDir, "tmp"));
        LoadProvider();
        _svc = new AnalysisService(_db, () => new OpenAiCompatibleProvider(_prov), _prov.ModelId);
        _svc.Changed += e => Dispatcher.Invoke(() => OnEvent(e));
        // 本地桥:仅回环 + 随机令牌。扩展收到题目后走同一条分析管线。
        _bridge = new BridgeServer(new BridgeOptions(), q => { Dispatcher.Invoke(() => { _last = q; _ = RunAsync(q, false); }); return Task.CompletedTask; });
        try { _bridge.Start(); BridgeInfo.Text = $"浏览器扩展本地桥:端口 {_bridge.Port}  令牌 {_bridge.Token}(每次启动都会变化,请粘贴到扩展弹窗)"; }
        catch (Exception ex) { BridgeInfo.Text = "本地桥启动失败:" + ex.Message; _db.Log("error", "bridge: " + ex.Message); }
        AboutText.Text = $"StudiaAI {typeof(MainWindow).Assembly.GetName().Version}\n数据目录:{_dataDir}\n仅供自学与作业辅导;不得用于有监考的考试。答案可能出错,请自行核对。";
        Closed += (_, _) => { _bridge.Dispose(); _overlay.Close(); _db.Dispose(); };
        RefreshHistory_Click(null!, null!); RefreshLogs_Click(null!, null!);
    }

    void LoadProvider()
    {
        var p = _db.Providers().FirstOrDefault(x => x.IsDefault) ?? _db.Providers().FirstOrDefault();
        if (p != null) _prov = p;
        PName.Text = _prov.Name; PUrl.Text = _prov.BaseUrl; PModel.Text = _prov.ModelId; PTimeout.Text = _prov.TimeoutSeconds.ToString(); PStream.IsChecked = _prov.SupportsStreaming;
    }
    void ReadProviderFromUi()
    {
        _prov.Name = PName.Text.Trim(); _prov.BaseUrl = PUrl.Text.Trim(); _prov.ModelId = PModel.Text.Trim();
        _prov.TimeoutSeconds = int.TryParse(PTimeout.Text, out var t) && t > 0 ? t : 60; _prov.SupportsStreaming = PStream.IsChecked == true; _prov.IsDefault = true;
        if (!string.IsNullOrEmpty(PKey.Password)) _prov.ApiKey = PKey.Password;
        else if (_secrets.IsUnlocked && _prov.ApiKey == null) _prov.ApiKey = _secrets.Get("provider:" + _prov.Id);
    }
    void SaveProvider_Click(object s, RoutedEventArgs e)
    {
        ReadProviderFromUi(); _db.SaveProvider(_prov);
        if (_secrets.IsUnlocked && !string.IsNullOrEmpty(_prov.ApiKey)) { _secrets.Set("provider:" + _prov.Id, _prov.ApiKey); StatusText.Text = "已保存(Key 已加密)"; }
        else StatusText.Text = "已保存配置;Key 仅保存在内存(未解锁密钥库)";
    }
    void Unlock_Click(object s, RoutedEventArgs e)
    {
        try
        {
            _secrets.Unlock(MasterPw.Password); LockState.Text = "已解锁"; MasterPw.Clear();
            var k = _secrets.Get("provider:" + _prov.Id); if (k != null) _prov.ApiKey = k;
        }
        catch (UnauthorizedAccessException) { LockState.Text = "主密码错误"; }
        catch (Exception ex) { LockState.Text = "失败:" + ex.Message; }
    }
    async void Test_Click(object s, RoutedEventArgs e)
    {
        ReadProviderFromUi(); StatusText.Text = "测试中…";
        try { var r = await new OpenAiCompatibleProvider(_prov).TestConnectionAsync(default); StatusText.Text = "连接成功:" + (r.Length > 40 ? r[..40] : r); }
        catch (AiException ex) { StatusText.Text = $"连接失败[{ex.Kind}]:{ex.Message}"; _db.Log("warn", "test: " + ex.Message); }
    }

    void Analyze_Click(object s, RoutedEventArgs e) => Start(false);
    void Reanalyze_Click(object s, RoutedEventArgs e) => Start(true);
    void Start(bool force)
    {
        var q = QuestionParser.Parse(InputBox.Text) ?? (string.IsNullOrWhiteSpace(InputBox.Text) ? null : new Question(InputBox.Text.Trim(), Array.Empty<QuestionOption>(), QuestionType.ShortAnswer, null, "manual", 0.5));
        if (q == null) { StatusText.Text = "请先输入题目"; return; }
        _last = q; _ = RunAsync(q, force);
    }
    async Task RunAsync(Question q, bool force)
    {
        ReadProviderFromUi(); _cts?.Cancel(); _cts = new CancellationTokenSource();
        AnalyzeBtn.IsEnabled = false; CancelBtn.IsEnabled = true;
        try { await _svc.SubmitAsync(q, force, _cts.Token); } finally { AnalyzeBtn.IsEnabled = true; CancelBtn.IsEnabled = false; }
    }
    void Cancel_Click(object s, RoutedEventArgs e) { _svc.Cancel(); _cts?.Cancel(); }

    async void OcrCapture_Click(object s, RoutedEventArgs e)
    {
        OcrBtn.IsEnabled = false;
        var overlayWasVisible = _overlay.IsVisible;
        try
        {
            // 隐藏自身窗口，避免遮挡目标区域（单显示器）
            Hide();
            if (overlayWasVisible) _overlay.Hide();
            await Task.Delay(200);

            StatusText.Text = "请在屏幕上框选题目区域…";
            var res = await _ocrPipeline.CaptureAndRecognizeAsync();

            Show();
            if (overlayWasVisible) _overlay.Show();

            InputBox.Text = res.RawText;
            StatusText.Text = res.DiagnosticNote;
            if (res.Question == null)
            {
                _overlay.ShowText(res.DiagnosticNote);
                return;
            }
            if (res.NeedsUserReview)
            {
                _overlay.ShowText($"{res.DiagnosticNote}\n\n识别文本已填入主窗口输入框，核对后可点击“分析”。");
                return;
            }
            _last = res.Question;
            await RunAsync(res.Question, false);
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "已取消框选";
        }
        catch (CaptureDeniedException ex)
        {
            StatusText.Text = ex.Message;
            _overlay.ShowText(ex.Message);
            _db.Log("warn", "ocr-capture-denied: " + ex.Message);
            RefreshLogs_Click(null!, null!);
        }
        catch (Exception ex)
        {
            StatusText.Text = "OCR 失败:" + ex.Message;
            _overlay.ShowText("OCR 失败:" + ex.Message);
            _db.Log("error", "ocr: " + ex.Message);
            RefreshLogs_Click(null!, null!);
        }
        finally
        {
            if (!IsVisible) Show();
            if (overlayWasVisible && !_overlay.IsVisible) _overlay.Show();
            OcrBtn.IsEnabled = true;
        }
    }

    void OnEvent(AnalysisEvent ev)
    {
        switch (ev.Status)
        {
            case AnalysisStatus.Started: _overlay.ShowText("思考中…"); StatusText.Text = "分析中…"; break;
            case AnalysisStatus.Streaming: _overlay.ShowText(ev.PartialText ?? ""); break;
            case AnalysisStatus.Completed: _overlay.ShowText(Format(ev.Answer!)); StatusText.Text = "完成"; RefreshHistory_Click(null!, null!); break;
            case AnalysisStatus.Cached: _overlay.ShowText("[缓存] " + Format(ev.Answer!)); StatusText.Text = "命中缓存,未重复请求"; break;
            case AnalysisStatus.Duplicate: StatusText.Text = "重复题目,已忽略(可点“重新分析”)"; break;
            case AnalysisStatus.Failed: _overlay.ShowText("出错:" + ev.Error); StatusText.Text = "失败:" + ev.Error; RefreshLogs_Click(null!, null!); break;
            case AnalysisStatus.Cancelled: StatusText.Text = "已取消"; break;
        }
    }
    static string Format(AnswerResult a) =>
        $"答案:{a.Answer}\n\n解析:{a.Explanation}\n\n知识点:{string.Join("、", a.KnowledgePoints)}\n\n可信度提示:{a.ConfidenceNote}" +
        (a.Usage?.TotalTokens is int t ? $"\n(Token 用量:{t})" : "");

    void ShowOverlay_Click(object s, RoutedEventArgs e) { _overlay.Show(); _overlay.Activate(); }
    void Dark_Click(object s, RoutedEventArgs e) => App.SetTheme(DarkChk.IsChecked == true);

    record Row(string Time, string Stem, string Answer, long Latency);
    void RefreshHistory_Click(object s, RoutedEventArgs e) =>
        HistoryList.ItemsSource = _db.History().Select(h => new Row(h.CreatedAt.LocalDateTime.ToString("MM-dd HH:mm:ss"), h.Stem.Length > 40 ? h.Stem[..40] + "…" : h.Stem, h.Answer, h.LatencyMs)).ToList();
    void RefreshLogs_Click(object s, RoutedEventArgs e) => LogBox.Text = string.Join("\n", _db.RecentLogs());
    void Export_Click(object s, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { FileName = "studia-history.json", Filter = "JSON|*.json" };
        if (dlg.ShowDialog() == true) { File.WriteAllText(dlg.FileName, _db.ExportJson()); StatusText.Text = "已导出"; }
    }
    void DeleteAll_Click(object s, RoutedEventArgs e)
    {
        if (MessageBox.Show("确定删除全部历史与日志?此操作不可恢复。", "确认", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        _db.DeleteAllHistory(); RefreshHistory_Click(null!, null!); RefreshLogs_Click(null!, null!); StatusText.Text = "已删除(重启后内存去重集合也会清空)";
    }
    void OpenData_Click(object s, RoutedEventArgs e) => Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_dataDir}\"") { UseShellExecute = true });
}
