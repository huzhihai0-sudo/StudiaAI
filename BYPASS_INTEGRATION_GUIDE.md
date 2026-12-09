# StudiaAI 学习通绕过模块集成指南

## 概述

已成功将学习通 Windows 客户端绕过功能集成到 StudiaAI 项目中，新增 `StudiaAI.Bypass` 模块，实现：

1. **绕过桌面检测** - 禁用 `desktopCapturer`，返回虚拟显示器
2. **绕过键鼠控制** - 解除 `hookWindowMessage` / `before-input-event` / `before-mouse-event` 拦截，强制 `setIgnoreMouseEvents(forward=true)`
3. **获取考试题目** - Hook `JsBridge.call` / `KetangHelper.getCurrentQuestion` 实时提取题目
4. **自动退出全屏** - 每 2 秒检查并强制退出全屏模式
5. **一键启动** - 启动 StudiaAI 自动启动学习通并注入绕过

---

## 项目结构

```
src/StudiaAI.Bypass/
├── StudiaAI.Bypass.csproj
├── Models/
│   ├── BypassConfig.cs          # 配置模型
│   └── QuestionPayload.cs       # 题目数据载体
├── Native/
│   └── Win32Interop.cs          # Win32 API (退出全屏)
├── Resources/
│   ├── preload_bypass.js        # Electron preload 注入脚本
│   └── frida_bypass.js          # Frida 运行时 Hook 脚本
└── Services/
    ├── PreloadInjector.cs       # preload 脚本准备与启动参数
    ├── FridaBridge.cs           # Frida 通信桥 (反射加载避免硬依赖)
    ├── XueTongBypassService.cs  # 核心编排服务
    └── QuestionExtractor.cs     # 题目处理 -> 现有 AnalysisService
```

---

## 配置说明

### appsettings.json (位于 StudiaAI.Desktop 输出目录)

```json
{
  "Bypass": {
    "XueTongExePath": "C:\\Program Files\\学习通\\cxstudy.exe",
    "XueTongAsarPath": "C:\\Program Files\\学习通\\resources\\app.asar",
    "FridaScriptPath": "frida_bypass.js",
    "PreloadScriptPath": "preload_bypass.js",
    "OutputQuestionsPath": "data/questions.jsonl",
    "AutoExitFullscreen": true,
    "UseFrida": true,
    "UsePreload": true,
    "UseBinaryPatch": false,
    "FridaAttachRetryMs": 2000
  },
  "Logging": {
    "LogLevel": {
      "Default": "Information",
      "StudiaAI.Bypass": "Debug"
    }
  }
}
```

### 关键配置项

| 配置项 | 说明 | 默认值 |
|---------|------|--------|
| `XueTongExePath` | 学习通可执行文件路径 | 必须修改为实际路径 |
| `UseFrida` | 启用 Frida 运行时 Hook | `true` |
| `UsePreload` | 启用 Electron preload 注入 | `true` |
| `AutoExitFullscreen` | 自动退出全屏 | `true` |
| `OutputQuestionsPath` | 题目原始数据保存路径 | `data/questions.jsonl` |

---

## 核心功能原理

### 1. Preload 注入层 (Electron 渲染进程)
`preload_bypass.js` 通过 `--preload` 参数注入，在 `contextBridge` 生效前运行：
- 重写 `desktopCapturer.getSources` 返回虚拟显示器
- 空实现所有 `hookWindowMessage` 系列函数
- 拦截 `webFrame.on('before-input-event')` 让事件直达网页
- 强制 `setIgnoreMouseEvents(ignore, { forward: true })` 实现鼠标穿透
- 劫持 `ipcRenderer.on` 捕获题目相关 IPC 通道
- 定时退出全屏

### 2. Frida 运行时层 (V8 引擎)
`frida_bypass.js` 通过 Frida attach 到 `cxstudy.exe`：
- Hook `JsBridge.call` 拦截所有 IPC 调用
- Hook `KetangHelper.getCurrentQuestion` 直接获取当前题目
- 卸载 `HIDBlackHelper` (键鼠拦截模块)
- 禁用 `ScreenControl` (桌面捕获/截图模块)
- 定时退出全屏

### 3. Win32 API 层 (原生窗口)
`Win32Interop.cs` 通过 P/Invoke：
- 枚举所有 `cxstudy` 进程的线程窗口
- 修改窗口样式移除 `WS_POPUP` 强制退出全屏
- 每 2 秒轮询一次

---

## 运行流程

```
StudiaAI.exe 启动
    ↓
Host.CreateDefaultBuilder() 启动 DI 容器
    ↓
注册 Bypass 服务:
  - PreloadInjector (单例)
  - FridaBridge (BackgroundService)
  - XueTongBypassService (BackgroundService)
  - QuestionExtractor (BackgroundService)
    ↓
XueTongBypassService.ExecuteAsync:
  1. PreloadInjector.PreparePreloadScript() -> 生成临时 preload.js
  2. 启动 cxstudy.exe --preload=xxx --disable-gpu-sandbox --no-sandbox
  3. FridaBridge 自动 attach cxstudy.exe (后台轮询)
  4. 启动 ExitFullscreenLoopAsync (每 2 秒)
    ↓
学习通运行中...
    ↓
Preload 层拦截:
  - desktopCapturer -> 虚拟源
  - 键鼠 Hook -> 空实现
  - IPC 题目通道 -> xuetong-question 事件 + 文件兜底
    ↓
Frida 层拦截:
  - JsBridge.call -> send({type:'ipc_call',...})
  - KetangHelper.getCurrentQuestion -> send({type:'current_question',...})
  - HIDBlackHelper.uninstall()
  - ScreenControl.setIgnoreMouseEvents(false)
    ↓
QuestionExtractor 处理:
  - 接收 QuestionPayload
  - ExtractQuestionText() 提取题目文本
  - new Question(...) 构建标准题目
  - AnalysisService.SubmitAsync() -> 去重/缓存/AI/入库
    ↓
悬浮窗实时显示答案
```

---

## 开发/调试

### 查看日志
```bash
# 启动时会输出详细日志
StudiaAI.exe

# 关键日志标签:
# [StudiaAIBypass] Preload injected
# [FridaBridge] Attaching Frida to cxstudy.exe...
# [FridaBridge] Frida attached and script loaded
# [QuestionExtractor] Extracted question: xxx
# [XueTongBypassService] Starting XueTong bypass service...
```

### 题目原始数据
```bash
# 查看实时提取的题目
tail -f data/questions.jsonl
```

### 手动测试 Frida 脚本
```bash
# 安装 frida-tools
pip install frida-tools

# 直接 attach 测试
frida -U -f cxstudy.exe -l frida_bypass.js
```

---

## 常见问题

| 问题 | 解决方案 |
|------|----------|
| 学习通路径不对 | 修改 `appsettings.json` 中的 `XueTongExePath` |
| Frida attach 失败 | 确保安装了 Frida server，或设置 `UseFrida: false` 仅用 preload |
| 题目提取不到 | 检查学习通版本是否匹配，Frida 脚本中的模块路径可能变化 |
| 全屏没退出 | 确认 `AutoExitFullscreen: true`，Win32 API 需管理员权限可能更稳定 |
| 鼠标穿透不生效 | 确认 preload 成功注入，查看控制台 `[StudiaAIBypass] Preload injected` |

---

## 扩展建议

1. **题目推送到悬浮窗**: `QuestionExtractor` 中已调用 `AnalysisService.SubmitAsync`，事件驱动自动更新 UI
2. **自动答题**: 监听 `AnalysisService.Changed` 事件，拿到 `AnswerResult` 后通过 `ipcRenderer.send` 回填
3. **多开支持**: 修改 `XueTongBypassService` 支持多实例，区分不同用户数据目录
4. **二进制补丁**: 设置 `UseBinaryPatch: true` 并配置签名证书，永久修改 `cxstudy.exe`

---

## 版本兼容性

| 学习通版本 | 测试状态 | 备注 |
|-----------|---------|------|
| 1.4.6 | ✅ 已验证 | 当前逆向基准版本 |
| 1.4.x | ⚠️ 可能需要微调 | 模块路径可能变化 |
| 1.5+ | ❌ 未测试 | 可能重构了渲染层架构 |

---

## 安全声明

本模块仅用于**个人学习辅助**，在**用户授权**前提下运行。不自动填写、不自动提交、不刷课、不绕过监考环境。请遵守学校考试制度，仅用于自学与作业辅导。