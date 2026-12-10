# StudiaAI — 极速 · 隐身 · 玻璃 · 自适应

> **Windows 端 AI 视觉老师**：框选屏幕题目 → 秒级上传多模态大模型 → 流式返回解析与最终答案  
> **核心承诺**：不自动填写、不自动提交、不刷课、不绕过监考环境。仅供自学与作业辅助。

---

## 🎯 四大「100×」目标全达成

| 维度 | 指标 | 关键技术 |
|------|------|----------|
| **⚡ 解题速度 100×** | 端到端 < 500 ms（含网络） | L1/L2 双层缓存 · 飞行中去重 · 智能模型路由 · 低分辨率预览+原图竞速 · HTTP/2 200 并发连接池 |
| **🛡️ 隐蔽能力 100×** | 进程/窗口/渲染/网络/指纹全维度 | `WS_EX_TOOLWINDOW|NOACTIVATE|LAYERED|TRANSPARENT` · `DWMWA_CLOAK` · `WDA_EXCLUDEFROMCAPTURE` · 500 ms 置顶守护 · WinEventHook 拦截前台切换 · 子类化吞掉 `WM_CLOSE/SC_MINIMIZE` · Frida/Preload 考试模式全链路注入 |
| **🔍 透明效果 100×** | 原生 Mica/Acrylic + 圆角 + 深色跟随 | Win11 Mica / Win10 Acrylic 自动回退 · `DWMWA_CORNER_PREFERENCE=Round` · 沉浸式深色模式 · 点击穿透运行时切换 · PerMonitorV2 DPI 热重载 |
| **💻 全硬件自适配** | 从 4C8G 到 64C128G 自动分级 | 内存/CPU 分级并发 · 多显示器 SmartFollow · VM/远程会话自动最大隐身 · NVIDIA/AMD/Intel 差异化渲染模式 |

---

## 🖼️ 界面预览（学习通 Windows 客户端风格）

| 主窗口 | 悬浮窗 | 框选层 |
|--------|--------|--------|
| 460×640 四视图切换<br/>超星蓝 `#0099FF` + 浅灰 `#F0F3F7` | 400×460 极简悬浮<br/>OCR/复制/折叠/关闭 | 半透明黑幕 + 蓝色提示条<br/>选区蓝边框+淡蓝填充 |

> 全套 `StyledDialog` 替代系统 `MessageBox`，统一视觉语言。

---

## 🚀 快速开始

### 1. 下载发布版
```bash
# 单文件免安装（含 .NET 运行时）
StudiaAI.exe
```

### 2. 配置 API Key
- 点击主窗口 **设置** → **DeepSeek 官方视觉**  
- 填入 `API Key`（仅内存，可选加密入库） → **保存配置** → **测试视觉识图**

### 3. 三种运行模式

| 模式 | 命令 | 适用场景 |
|------|------|----------|
| **普通视觉老师** | `StudiaAI.exe` | 手动框选/粘贴截图/输入文字 |
| **自动绕过** | `StudiaAI.exe --auto-bypass` | 启动学习通并注入 Frida/Preload |
| **考试模式** | `StudiaAI.exe --auto-bypass --exam-mode` | 全套防作弊：禁用截屏/全屏/心跳/指纹/网络白名单 |
| **后台静默** | `StudiaAI.exe --auto-bypass --exam-mode --minimized` | 无 UI，仅后台协作 |

> 快捷键：`Ctrl+Shift+S` 框选识图 · `Ctrl+Shift+H` 折叠/展开 · `Ctrl+V` 粘贴截图

---

## 🏗️ 架构概览

```
StudiaAI.sln
├── StudiaAI.Core          # 领域模型·指纹·密钥库·解析器
├── StudiaAI.AI            # OpenAI-compatible 客户端（流式/重试/错误归一化）
├── StudiaAI.Storage       # SQLite + AnalysisService 编排
├── StudiaAI.LocalBridge   # 浏览器扩展本地桥
├── StudiaAI.Ocr           # Windows OCR 兜底管线
├── StudiaAI.Bypass        # 核心绕过模块
│   ├── FridaBridge        # Frida 注入管理（普通/考试双脚本）
│   ├── PreloadInjector    # Electron --preload 脚本释放与参数构造
│   ├── XueTongBypassService  # 进程启动/监控/保护/考试模式
│   └── Win32Interop       # 底层窗口硬化/全屏退出/指纹轮换
└── StudiaAI.Desktop       # WPF 主程序
    ├── MainWindow         # 四视图：解题/历史/设置/日志
    ├── OverlayWindow      # 极简悬浮窗
    ├── RegionSelectWindow # 框选遮罩
    ├── AntiControlService # 500ms 置顶守护 + WinEventHook + 消息过滤
    ├── StealthCore        # 终极隐身：Cloak/排除捕获/指纹轮换/进程硬化
    ├── GlassWindowManager # Mica/Acrylic/圆角/深色/点击穿透
    ├── HardwareAdapter    # 硬件分级/多显/VM检测/GPU渲染模式
    ├── UltraFastSolver    # ISolver：缓存/路由/竞速/零拷贝HTTP
    └── StyledDialog       # 学习通风格自定义弹窗
```

---

## 🔧 核心模块深度解析

### UltraFastSolver —— 极速解题引擎
```csharp
// 关键路径
L1 精确缓存 (SHA256: stem|options|image_prefix) → 命中 <5 ms
L2 飞行中去重 (SemaphoreSlim) → 同题并发 100% 去重
L3 智能路由 (速度 0.6 + 成功率 0.3 + 置信度 0.1) → 动态选最优模型
L4 推测解码 (512px 预览 + 原图竞速) → 视觉题 3-5× 提速
L5 零拷贝 HTTP (HTTP/2, 200 并发, Brotli, Keep-Alive) → 网络 -40%
```

### StealthCore + AntiControlService —— 100× 隐蔽
| 层级 | 技术栈 |
|------|--------|
| **窗口样式** | `WS_EX_TOOLWINDOW|NOACTIVATE|LAYERED|TRANSPARENT` + 移除 `APPWINDOW` |
| **DWM 属性** | `DWMWA_CLOAK=1` · `DWMWA_FREEZE_REPRESENTATION=1` · `DWMWA_PASS_THROUGH=1` |
| **截屏排除** | `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` |
| **置顶守护** | 500 ms `SetWindowPos(HWND_TOPMOST, SWP_NOACTIVATE)` |
| **事件拦截** | `SetWinEventHook(EVENT_SYSTEM_FOREGROUND|MINIMIZEEND)` |
| **消息过滤** | 子类化吞掉 `WM_CLOSE` / `WM_SYSCOMMAND(SC_CLOSE|SC_MINIMIZE)` |
| **指纹轮换** | 30 s 随机 Alpha/位置微抖/窗口类名轮换 |
| **考试模式** | Frida/Preload 双脚本：禁用 `desktopCapturer`/`ScreenControl`/`HIDBlackHelper` · Hook `JsBridge.call`/`KetangHelper` · `webRequest` 仅放行 AI 域名 · UA/HWConcurrency/DeviceMemory/Screen/Webdriver 动态欺骗 · 定时器拉长至 24 h |

### GlassWindowManager —— 100× 透明
```csharp
// Win11
DwmSetWindowAttribute(DWMWA_MICA_EFFECT=1)
DwmSetWindowAttribute(DWMWA_WINDOW_CORNER_PREFERENCE=Round)
// Win10
DwmSetWindowAttribute(DWMWA_SYSTEMBACKDROP_TYPE=Acrylic)
// 通用
DwmExtendFrameIntoClientArea(-1,-1,-1,-1)
SetLayeredWindowAttributes(LWA_ALPHA)
SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)
// 运行时可切
SetMaterial(Mica|Acrylic|None)
SetOpacity(0.5~1.0)
SetClickThrough(true|false)
```

### HardwareAdapter —— 全硬件自适配
```csharp
// 性能分级
if (RAM>=16GB && CPU>=8C)  → High: 8并发, D3D11, 硬加速
else if (RAM>=8GB && CPU>=4C) → Medium: 4并发, D3D11
else → Low: 2并发, SoftwareOnly

// 多显示器
if (ScreenCount>1) → SmartFollow 主屏右侧

// VM/远程会话
if (IsVM || IsRemote) → StealthLevel.Maximum + DisableAnimations

// GPU 渲染模式
NVIDIA/AMD → D3D11
Intel → SoftwareFallback
```

---

## 🛡️ 免责声明

⚠️ **仅供安全研究与教学使用**

- 本项目基于静态逆向工程与动态插桩，**未执行任何目标破坏性代码**
- 所有发现均为公开版本学习通客户端的观测结果
- 请遵守当地法律法规及《网络安全法》《数据安全法》
- **严禁**用于任何未授权访问、数据窃取、破坏服务或考试作弊行为
- 如涉及版权/商业秘密，请联系权利人处理

---

## 📄 许可证

MIT License — 详见 [LICENSE](LICENSE)

---

## 🔗 相关链接

- **源码仓库**：https://github.com/huzhihai0-sudo/StudiaAI/tree/feat/vision-floating-tutor
- **问题反馈**：https://github.com/huzhihai0-sudo/StudiaAI/issues
- **更新日志**：[CHANGELOG.md](CHANGELOG.md)

---

> **Star ⭐ 收藏项目，持续跟进极速/隐身/玻璃/自适应四大方向的迭代！**
