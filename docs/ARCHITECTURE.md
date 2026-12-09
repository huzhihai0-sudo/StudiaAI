# 架构

```mermaid
flowchart LR
  EXT["浏览器扩展 (MV3)"] -- "POST /v1/question\nOrigin+Token+限流" --> BR["LocalBridge 127.0.0.1"]
  MAN["手动粘贴"] --> SVC
  BR --> SVC["AnalysisService\n规范化→SHA-256→缓存/去重"]
  SVC --> AI["OpenAiCompatibleProvider\n流式/重试/超时/取消"]
  SVC --> DB[("SQLite data/studia.db")]
  AI --> GW["OmniRoute 或其他 OpenAI 兼容服务"]
  SVC -- 事件 --> UI["WPF 主窗口 + OverlayWindow"]
  SEC[("data/secrets.bin\nPBKDF2→AES-256-GCM")] -.-> AI
```

| 项目 | 职责 | 平台 |
|---|---|---|
| Core | 模型、`QuestionNormalizer`(指纹)、`QuestionGate`、`Debouncer`、`AnswerParser`、`PasswordSecretStore`、`LogSanitizer`、OCR/捕获抽象接口 | net10.0 |
| AI | `OpenAiCompatibleProvider`、`MockProvider` | net10.0 |
| Storage | `Database`(迁移/仓库)、`AnalysisService`(编排) | net10.0 |
| LocalBridge | `BridgeServer`(HttpListener,仅回环) | net10.0 |
| Desktop | WPF 主窗口/悬浮窗/主题 | net10.0-windows |

数据流:DOM 变化 → 扩展防抖提取 → 本地桥鉴权校验 → 去重 → AI → 流式事件 → 悬浮窗 → SQLite。
变化检测为事件驱动(MutationObserver + 防抖),不做定时全屏截图。
